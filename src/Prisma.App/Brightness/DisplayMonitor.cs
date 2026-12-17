using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Prisma.App.Brightness;

public enum BrightnessBackend { None, Ddc, Wmi }

public sealed class DisplayMonitor : INotifyPropertyChanged
{
    private int _brightness;
    internal Action<DisplayMonitor, int>? OnUserChange;

    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string GdiName { get; init; }
    public BrightnessBackend Backend { get; init; }
    public bool IsInternal { get; init; }

    internal IntPtr PhysicalHandle { get; init; }
    internal uint MaxValue { get; init; } = 100;

    public bool IsSupported => Backend != BrightnessBackend.None;
    public string BackendLabel => Backend switch
    {
        BrightnessBackend.Ddc => "DDC/CI",
        BrightnessBackend.Wmi => L.T("Integrada"),
        _ => L.T("No compatible"),
    };

    /// <summary>0-100. Cambiarlo desde la UI manda el valor al monitor.</summary>
    public int Brightness
    {
        get => _brightness;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (_brightness == value) return;
            _brightness = value;
            Raise();
            OnUserChange?.Invoke(this, value);
        }
    }

    /// <summary>Actualiza el valor leído del hardware sin volver a escribirlo.</summary>
    internal void SetFromHardware(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (_brightness == value) return;
        _brightness = value;
        Raise(nameof(Brightness));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
