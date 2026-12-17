using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Input;
using Prisma.App.Capture;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Prisma.App.Tools;

/// <summary>Reemplazo de Text Extractor de PowerToys: selección en pantalla + Windows.Media.Ocr.</summary>
public sealed class TextExtractorService
{
    private readonly TextExtractorSettings _settings;

    public event Action<string>? TextExtracted;
    public event Action<string>? Failed;

    public TextExtractorService(TextExtractorSettings settings) => _settings = settings;

    public static IReadOnlyList<Language> AvailableLanguages =>
        OcrEngine.AvailableRecognizerLanguages.ToList();

    public async Task<string?> ExtractAsync()
    {
        var result = await OverlaySession.RunAsync(OverlayMode.Text);
        if (result is null) return null;

        try
        {
            var singleLine = result.Modifiers.HasFlag(ModifierKeys.Shift);
            var pixels = result.Capture.CopyRegion(result.Region, out var w, out var h);
            var text = await RecognizeAsync(pixels, w, h, singleLine);

            if (string.IsNullOrWhiteSpace(text))
            {
                Failed?.Invoke(L.T("No se encontró texto en la selección."));
                return null;
            }

            var copied = ClipboardHelper.SetText(text);
            Log.Info($"OCR: {text.Length} caracteres");
            if (copied) TextExtracted?.Invoke(text);
            else Failed?.Invoke(ClipboardHelper.FailedMessage);
            return text;
        }
        catch (Exception ex)
        {
            Log.Error("OCR", ex);
            Failed?.Invoke(L.F("Error de OCR: {0}", ex.Message));
            return null;
        }
    }

    private OcrEngine CreateEngine()
    {
        OcrEngine? engine = null;
        if (!string.IsNullOrWhiteSpace(_settings.Language))
        {
            try { engine = OcrEngine.TryCreateFromLanguage(new Language(_settings.Language)); }
            catch (ArgumentException) { }
        }
        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        engine ??= AvailableLanguages.Count > 0 ? OcrEngine.TryCreateFromLanguage(AvailableLanguages[0]) : null;
        return engine ?? throw new InvalidOperationException(
            L.T("No hay ningún paquete de OCR instalado. Configuración → Hora e idioma → Idioma → agregar un idioma con «Reconocimiento óptico de caracteres»."));
    }

    private async Task<string> RecognizeAsync(byte[] bgra, int width, int height, bool singleLine)
    {
        // El OCR de Windows rinde mejor con texto grande: escalar selecciones chicas.
        var scale = height < 120 || width < 120 ? 3 : height < 300 ? 2 : 1;
        var max = (int)OcrEngine.MaxImageDimension;
        while (scale > 1 && (width * scale > max || height * scale > max)) scale--;
        if (scale > 1) (bgra, width, height) = Upscale(bgra, width, height, scale);
        if (width > max || height > max) throw new InvalidOperationException($"La selección es demasiado grande (máx. {max}px).");

        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        var engine = CreateEngine();
        var result = await engine.RecognizeAsync(bitmap);

        var lines = result.Lines.Select(l => l.Text.Trim()).Where(l => l.Length > 0);
        return singleLine ? string.Join(" ", lines) : string.Join(Environment.NewLine, lines);
    }

    private static (byte[], int, int) Upscale(byte[] src, int w, int h, int s)
    {
        int nw = w * s, nh = h * s;
        var dst = new byte[nw * nh * 4];
        for (var y = 0; y < nh; y++)
        {
            var sy = y / s;
            for (var x = 0; x < nw; x++)
                Buffer.BlockCopy(src, (sy * w + x / s) * 4, dst, (y * nw + x) * 4, 4);
        }
        return (dst, nw, nh);
    }
}
