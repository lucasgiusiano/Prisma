using System.Collections.ObjectModel;
using Prisma.App.Capture;
using Prisma.Core.Colors;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;

namespace Prisma.App.Tools;

/// <summary>Reemplazo del Color Picker de PowerToys: lupa sobre la pantalla congelada + historial.</summary>
public sealed class ColorPickerService
{
    private readonly ColorPickerSettings _settings;

    public ObservableCollection<string> History { get; }

    /// <summary>(color, texto, si se pudo copiar; null = no se pidió copiar)</summary>
    public event Action<Rgb, string, bool?>? ColorPicked;

    public ColorPickerService(ColorPickerSettings settings)
    {
        _settings = settings;
        History = new ObservableCollection<string>(settings.History);
    }

    public async Task<Rgb?> PickAsync(bool copy = true)
    {
        var result = await OverlaySession.RunAsync(OverlayMode.Color);
        if (result is null) return null;

        var (r, g, b) = result.Capture.PixelAt(result.PixelX, result.PixelY);
        var color = new Rgb(r, g, b);
        AddToHistory(color);

        var text = ColorFormats.Get(_settings.DefaultFormat).Format(color);
        bool? copied = copy ? ClipboardHelper.SetText(text) : null;
        Log.Info($"Color elegido: {color.Hex}");
        ColorPicked?.Invoke(color, text, copied);
        return color;
    }

    public void AddToHistory(Rgb color)
    {
        var hex = color.Hex;
        History.Remove(hex);
        History.Insert(0, hex);
        while (History.Count > Math.Max(1, _settings.HistorySize)) History.RemoveAt(History.Count - 1);
        _settings.History = History.ToList();
    }

    public void ClearHistory()
    {
        History.Clear();
        _settings.History.Clear();
    }

    public string Format(string hex, string? format = null) =>
        Rgb.TryParseHex(hex, out var c) ? ColorFormats.Get(format ?? _settings.DefaultFormat).Format(c) : hex;

    public bool Copy(string hex, string? format = null) => ClipboardHelper.SetText(Format(hex, format));
}
