using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Prisma.App.Interop;
using Prisma.Core.Audio;
using Prisma.Core.Diagnostics;
using static Prisma.App.Audio.CoreAudio;

namespace Prisma.App.Audio;

/// <summary>Ícono de cada dispositivo: glifo Segoe Fluent según el tipo, o el ícono real de Windows.</summary>
public static class AudioIcons
{
    public const string MuteGlyph = "";
    public const string MicOffGlyph = "";

    public static string Glyph(AudioDevice? device, AudioFlow flow)
    {
        if (device is null) return flow == AudioFlow.Playback ? MuteGlyph : MicOffGlyph;
        return device.FormFactor switch
        {
            FormFactor.Speakers => "",
            FormFactor.Headphones => "",
            FormFactor.Headset => "",
            FormFactor.Handset => "",
            FormFactor.Microphone => "",
            FormFactor.DigitalAudioDisplayDevice => "",
            FormFactor.RemoteNetworkDevice => "",
            FormFactor.Spdif or FormFactor.UnknownDigitalPassthrough or FormFactor.LineLevel => "",
            _ => flow == AudioFlow.Playback ? "" : "",
        };
    }

    public static string Kind(AudioDevice device) => device.FormFactor switch
    {
        FormFactor.Speakers => L.T("Altavoces"),
        FormFactor.Headphones => L.T("Auriculares"),
        FormFactor.Headset => L.T("Auriculares con micrófono"),
        FormFactor.Handset => L.T("Teléfono"),
        FormFactor.Microphone => L.T("Micrófono"),
        FormFactor.DigitalAudioDisplayDevice => L.T("Monitor / TV"),
        FormFactor.Spdif => L.T("Salida digital (S/PDIF)"),
        FormFactor.LineLevel => L.T("Línea"),
        FormFactor.RemoteNetworkDevice => L.T("Dispositivo en red"),
        _ => device.Flow == AudioFlow.Playback ? L.T("Salida") : L.T("Entrada"),
    };

    // ------------------------------------------------------------------ ícono de Windows

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHDefExtractIconW")]
    private static extern int SHDefExtractIcon(string iconFile, int index, uint flags, out IntPtr large, IntPtr small, uint iconSize);

    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ícono del panel de sonido (PKEY_DeviceClass_IconPath), o null si no se puede extraer.</summary>
    public static ImageSource? SystemIcon(AudioDevice? device, int size = 64) => FromIconPath(device?.IconPath, size);

    /// <summary>Ícono desde "ruta,índice" (índice negativo = id de recurso). Null si no se puede extraer.</summary>
    public static ImageSource? FromIconPath(string? iconPath, int size = 32)
    {
        if (iconPath is not { Length: > 0 } raw) return null;
        var key = $"{raw}|{size}";
        if (Cache.TryGetValue(key, out var cached)) return cached;

        ImageSource? image = null;
        try
        {
            var path = Environment.ExpandEnvironmentVariables(raw);
            var index = 0;
            var comma = path.LastIndexOf(',');
            if (comma > 0 && int.TryParse(path[(comma + 1)..], out var i)) { index = i; path = path[..comma]; }
            path = path.Trim().Trim('"', '@');

            // Índice negativo = id de recurso (así vienen los de mmres.dll); SHDefExtractIcon lo soporta.
            if (SHDefExtractIcon(path, index, 0, out var hicon, IntPtr.Zero, (uint)size) == 0 && hicon != IntPtr.Zero)
            {
                try
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(hicon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();
                    image = bmp;
                }
                finally { Native.DestroyIcon(hicon); }
            }
        }
        catch (Exception ex) { Log.Debug($"Ícono de audio {raw}: {ex.Message}"); }

        Cache[key] = image;
        return image;
    }
}
