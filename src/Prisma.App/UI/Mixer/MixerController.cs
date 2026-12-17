using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Prisma.App.Audio;
using Prisma.Core.Audio;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;

namespace Prisma.App.UI.Mixer;

/// <summary>
/// Estado del mezclador para el panel: refresca las apps cada poco mientras el panel está abierto y anima los
/// medidores de pico. Las filas se reutilizan entre refrescos para que un arrastre de slider no se corte.
/// </summary>
public sealed class MixerController : INotifyPropertyChanged
{
    private readonly MixerService _mixer;
    private readonly AudioService _audio;
    private readonly AudioSettings _settings;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly DispatcherTimer _peaks = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private readonly Dictionary<string, MixerAppRow> _appRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MixerDeviceRow> _deviceRows = new(StringComparer.OrdinalIgnoreCase);
    private MixerSnapshot? _snapshot;
    private MixerDeviceRow? _output;
    private MixerDeviceRow? _input;
    private string _othersHeader = "";
    private string _devicesHeader = "";

    public MixerController(MixerService mixer, AudioService audio, AudioSettings settings)
    {
        _mixer = mixer;
        _audio = audio;
        _settings = settings;
        _refresh.Tick += (_, _) => Refresh();
        _peaks.Tick += (_, _) => UpdatePeaks();
    }

    public MixerService Service => _mixer;
    public MixerDeviceRow? Output { get => _output; private set { _output = value; Raise(); Raise(nameof(HasOutput)); } }
    public MixerDeviceRow? Input { get => _input; private set { _input = value; Raise(); Raise(nameof(HasInput)); } }
    public bool HasOutput => _output is not null;
    public bool HasInput => _input is not null;
    public ObservableCollection<MixerAppRow> MainApps { get; } = new();
    public ObservableCollection<MixerAppRow> OtherApps { get; } = new();
    public ObservableCollection<MixerDeviceRow> OtherDevices { get; } = new();
    public string OthersHeader { get => _othersHeader; private set { if (_othersHeader == value) return; _othersHeader = value; Raise(); } }
    public string DevicesHeader { get => _devicesHeader; private set { if (_devicesHeader == value) return; _devicesHeader = value; Raise(); } }
    public bool HasOtherApps => OtherApps.Count > 0;
    public bool HasOtherDevices => OtherDevices.Count > 0;

    public void Start()
    {
        Refresh();
        _refresh.Start();
        if (_settings.ShowPeakMeters) _peaks.Start();
    }

    public void Stop()
    {
        _refresh.Stop();
        _peaks.Stop();
        _snapshot?.Dispose();
        _snapshot = null;
        foreach (var row in _appRows.Values) row.Peak = 0;
        foreach (var row in _deviceRows.Values) row.Peak = 0;
    }

    /// <summary>Refresca un rato después (tras mover una app, Windows tarda en mover la sesión).</summary>
    public void RefreshSoon()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        t.Tick += (_, _) => { t.Stop(); Refresh(); };
        t.Start();
    }

    public void Refresh()
    {
        MixerSnapshot snap;
        try { snap = _mixer.Capture(); }
        catch (Exception ex)
        {
            Log.Warn("Mezclador: " + ex.Message);
            return;
        }
        var old = _snapshot;
        _snapshot = snap;

        var showPeak = _settings.ShowPeakMeters;
        Output = snap.Output is { } o ? DeviceRow(o, showPeak) : null;
        Input = snap.Input is { } i ? DeviceRow(i, showPeak) : null;

        // Apps del predeterminado: todas, o las elegidas + "Otras apps".
        var mainApps = snap.Output?.Apps ?? new List<MixerApp>();
        var (slots, others) = MixerArrangement.Arrange(mainApps, a => a.Key, _settings.MixerApps, _settings.PinnedApps);
        var elsewhere = snap.OtherOutputs.SelectMany(e => e.Apps).Select(a => a.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var main = new List<MixerAppRow>();
        foreach (var slot in slots)
        {
            var row = AppRow("main|" + slot.Key, showPeak);
            if (slot.App is { } app) row.Bind(app);
            else
            {
                var known = _settings.FindApp(slot.Key);
                row.BindSilent(known?.Name ?? slot.Key, known?.Path, elsewhere.Contains(slot.Key) ? L.T("Suena en otro dispositivo") : L.T("No está sonando"));
            }
            main.Add(row);
        }
        CollectionSync.Sync(MainApps, main);
        CollectionSync.Sync(OtherApps, others.Select(a => { var r = AppRow("other|" + a.Key, showPeak); r.Bind(a); return r; }).ToList());
        OthersHeader = L.F("Otras apps ({0})", OtherApps.Count);

        var devices = new List<MixerDeviceRow>();
        foreach (var ep in snap.OtherOutputs)
        {
            var row = DeviceRow(ep, showPeak);
            CollectionSync.Sync(row.Apps, ep.Apps.Select(a => { var r = AppRow($"{ep.Device.Id}|{a.Key}", showPeak); r.Bind(a); return r; }).ToList());
            devices.Add(row);
        }
        CollectionSync.Sync(OtherDevices, devices);
        var appCount = devices.Sum(d => d.Apps.Count);
        DevicesHeader = (appCount == 1 ? L.F("Otros dispositivos ({0} · 1 app)", devices.Count) : L.F("Otros dispositivos ({0} · {1} apps)", devices.Count, appCount));

        Raise(nameof(HasOtherApps));
        Raise(nameof(HasOtherDevices));
        old?.Dispose(); // después de enlazar las filas a la foto nueva

        // Filas que ya no se usan: se olvidan (si vuelven, se crean de nuevo).
        var alive = MainApps.Concat(OtherApps).Concat(OtherDevices.SelectMany(d => d.Apps)).ToHashSet();
        foreach (var k in _appRows.Where(kv => !alive.Contains(kv.Value)).Select(kv => kv.Key).ToList()) _appRows.Remove(k);
    }

    private MixerAppRow AppRow(string id, bool showPeak)
    {
        if (!_appRows.TryGetValue(id, out var row))
        {
            row = new MixerAppRow(id[(id.IndexOf('|') + 1)..]);
            _appRows[id] = row;
        }
        row.ShowPeak = showPeak;
        return row;
    }

    private MixerDeviceRow DeviceRow(MixerEndpoint ep, bool showPeak)
    {
        if (!_deviceRows.TryGetValue(ep.Device.Id, out var row))
        {
            row = new MixerDeviceRow(ep.Device.Id);
            _deviceRows[ep.Device.Id] = row;
        }
        row.Bind(ep, _audio.DisplayName(ep.Device));
        row.ShowPeak = showPeak;
        return row;
    }

    private void UpdatePeaks()
    {
        try
        {
            _output?.UpdatePeak();
            _input?.UpdatePeak();
            foreach (var r in MainApps) r.UpdatePeak();
            foreach (var r in OtherApps) r.UpdatePeak();
            foreach (var d in OtherDevices)
            {
                d.UpdatePeak();
                foreach (var r in d.Apps) r.UpdatePeak();
            }
        }
        catch (Exception ex)
        {
            // Una sesión que se cerró entre refrescos: se corrige en el próximo.
            Log.Debug("Medidor: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------ acciones del menú ⋯

    public bool IsPinned(string key) => MixerArrangement.IsPinned(_settings.PinnedApps, key);

    /// <summary>Fija o quita una app del panel. False si ya hay 5 elegidas.</summary>
    public bool TogglePin(string key)
    {
        if (IsPinned(key)) MixerArrangement.Unpin(_settings.PinnedApps, key);
        else if (!MixerArrangement.TryPin(_settings.PinnedApps, key)) return false;
        Refresh();
        return true;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
