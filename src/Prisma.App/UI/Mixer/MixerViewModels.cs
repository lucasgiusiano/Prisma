using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Prisma.App.Audio;

namespace Prisma.App.UI.Mixer;

public abstract class MixerRowBase : INotifyPropertyChanged
{
    private int _volume;
    private bool _muted;
    private double _peak;
    private bool _showPeak;
    // Mientras se vuelca lo leído de Windows, no se escribe de vuelta.
    protected bool Updating;

    public int Volume
    {
        get => _volume;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (_volume == value) return;
            _volume = value;
            Raise();
            if (!Updating) ApplyVolume(value / 100f);
        }
    }

    public bool IsMuted
    {
        get => _muted;
        set
        {
            if (_muted == value) return;
            _muted = value;
            Raise();
            Raise(nameof(MuteGlyph));
            if (!Updating) ApplyMute(value);
        }
    }

    public double Peak { get => _peak; set { if (Math.Abs(_peak - value) < 0.004) return; _peak = value; Raise(); } }
    public bool ShowPeak { get => _showPeak; set { if (_showPeak == value) return; _showPeak = value; Raise(); } }
    public abstract string MuteGlyph { get; }

    protected abstract void ApplyVolume(float level);
    protected abstract void ApplyMute(bool mute);

    protected void SetFromSystem(float level, bool muted)
    {
        Updating = true;
        try
        {
            Volume = (int)Math.Round(level * 100);
            IsMuted = muted;
        }
        finally { Updating = false; }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>Fila de una app en el panel (puede no tener sesión: elegida que no está sonando).</summary>
public sealed class MixerAppRow : MixerRowBase
{
    private MixerApp? _app;
    private string _name = "";
    private ImageSource? _icon;
    private string _status = "";

    public MixerAppRow(string key) => Key = key;

    public string Key { get; }
    public MixerApp? App => _app;
    public bool IsPlaying => _app is not null;
    public double RowOpacity => IsPlaying ? 1 : 0.45;
    public string Name { get => _name; private set { if (_name == value) return; _name = value; Raise(); } }
    public ImageSource? Icon { get => _icon; private set { if (Equals(_icon, value)) return; _icon = value; Raise(); Raise(nameof(HasIcon)); } }
    public bool HasIcon => _icon is not null;
    /// <summary>Texto en lugar del slider cuando no está sonando.</summary>
    public string Status { get => _status; private set { if (_status == value) return; _status = value; Raise(); } }
    public override string MuteGlyph => IsMuted ? "" : "";

    public void Bind(MixerApp app)
    {
        var changed = _app is null;
        _app = app;
        Name = app.Name;
        Icon ??= AudioIcons.FromIconPath(app.IconPath, 32);
        SetFromSystem(app.Volume, app.Muted);
        if (changed) { Raise(nameof(App)); Raise(nameof(IsPlaying)); Raise(nameof(RowOpacity)); }
    }

    /// <summary>Elegida sin audio ahora: se muestra atenuada, sin slider.</summary>
    public void BindSilent(string name, string? path, string status)
    {
        var changed = _app is not null;
        _app = null;
        Name = name;
        Icon ??= AudioIcons.FromIconPath(path is null ? null : path + ",0", 32);
        Status = status;
        Peak = 0;
        if (changed) { Raise(nameof(App)); Raise(nameof(IsPlaying)); Raise(nameof(RowOpacity)); }
    }

    public void UpdatePeak() => Peak = _app?.Peak() ?? 0;

    protected override void ApplyVolume(float level)
    {
        _app?.SetVolume(level);
        if (level > 0 && IsMuted) IsMuted = false; // como en Windows: subir el volumen quita el silencio
    }

    protected override void ApplyMute(bool mute) => _app?.SetMute(mute);
}

/// <summary>Volumen general de un dispositivo (y, para "Otros dispositivos", sus apps).</summary>
public sealed class MixerDeviceRow : MixerRowBase
{
    private MixerEndpoint? _endpoint;
    private string _name = "";
    private string _glyph = "";

    public MixerDeviceRow(string id) => Id = id;

    public string Id { get; }
    public MixerEndpoint? Endpoint => _endpoint;
    public string Name { get => _name; private set { if (_name == value) return; _name = value; Raise(); } }
    public string Glyph { get => _glyph; private set { if (_glyph == value) return; _glyph = value; Raise(); } }
    public bool IsInput { get; private set; }
    public override string MuteGlyph => IsMuted ? (IsInput ? "" : "") : (IsInput ? "" : "");
    public ObservableCollection<MixerAppRow> Apps { get; } = new();

    public void Bind(MixerEndpoint endpoint, string name)
    {
        _endpoint = endpoint;
        Name = name;
        IsInput = endpoint.Device.Flow == Prisma.Core.Audio.AudioFlow.Recording;
        Glyph = AudioIcons.Glyph(endpoint.Device, endpoint.Device.Flow);
        SetFromSystem(endpoint.Level, endpoint.Muted);
        Raise(nameof(MuteGlyph));
    }

    public void UpdatePeak() => Peak = _endpoint?.Peak() ?? 0;

    protected override void ApplyVolume(float level)
    {
        _endpoint?.SetLevel(level);
        if (level > 0 && IsMuted) IsMuted = false;
    }

    protected override void ApplyMute(bool mute) => _endpoint?.SetMute(mute);
}

internal static class CollectionSync
{
    /// <summary>Deja <paramref name="target"/> igual a <paramref name="desired"/> tocando lo mínimo (no corta un arrastre de slider).</summary>
    public static void Sync<T>(ObservableCollection<T> target, IReadOnlyList<T> desired) where T : class
    {
        for (var i = target.Count - 1; i >= 0; i--)
            if (!desired.Contains(target[i])) target.RemoveAt(i);
        for (var i = 0; i < desired.Count; i++)
        {
            var current = target.IndexOf(desired[i]);
            if (current == i) continue;
            if (current >= 0) target.Move(current, i);
            else target.Insert(i, desired[i]);
        }
    }
}
