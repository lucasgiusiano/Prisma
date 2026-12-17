using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Prisma.App.Interop;
using Prisma.App.Services;
using Prisma.Core.Brightness;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;

namespace Prisma.App.Brightness;

/// <summary>
/// Reemplazo de Twinkle Tray: brillo por DDC/CI (monitores externos) y WMI (pantalla de notebook),
/// presets con atajos y programación horaria.
/// </summary>
public sealed class BrightnessService : IDisposable
{
    // ------------------------------------------------------------------ dxva2 (DDC/CI)
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte code, out uint type, out uint current, out uint max);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool SetVCPFeature(IntPtr hMonitor, byte code, uint value);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool DestroyPhysicalMonitor(IntPtr hMonitor);

    private const byte VCP_BRIGHTNESS = 0x10;

    private readonly BrightnessSettings _settings;
    private readonly ConcurrentDictionary<string, Writer> _writers = new();
    private readonly DispatcherTimer _scheduleTimer;
    private readonly DispatcherTimer _refreshDebounce;
    private string? _lastScheduleKey;
    private string? _lastPreset;
    // Último horario que recibió cada monitor (por Id): al reaparecer uno se sabe si se perdió el cambio.
    private readonly ConcurrentDictionary<string, string> _scheduleByMonitor = new();
    private int _refreshing;
    // Transición gradual de un horario: por monitor, desde dónde, hasta dónde y el último valor que puso Prisma.
    private readonly DispatcherTimer _transitionTimer = new();
    private Dictionary<DisplayMonitor, (int From, int To, int LastSet)>? _transition;
    private DateTime _transitionStart;
    private TimeSpan _transitionLength;

    public ObservableCollection<DisplayMonitor> Monitors { get; } = new();

    public event Action? MonitorsChanged;
    /// <summary>Cambió el brillo de algún monitor, o se aplicó un nivel o un horario.</summary>
    public event Action? StateChanged;
    /// <summary>Se dispara con (promedio, nombre) cuando un atajo cambia el brillo (para el OSD).</summary>
    public event Action<int, string>? HotkeyChanged;

    public BrightnessService(BrightnessSettings settings, HostWindow host)
    {
        _settings = settings;
        _scheduleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _scheduleTimer.Tick += (_, _) => ApplySchedule(animate: true);
        _transitionTimer.Tick += (_, _) => TransitionStep();
        _refreshDebounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _refreshDebounce.Tick += async (_, _) => { _refreshDebounce.Stop(); await RefreshAsync(); };

        host.DisplayChanged += ScheduleRefresh;
        host.PowerChanged += ScheduleRefresh;
    }

    public async Task StartAsync()
    {
        await RefreshAsync();
        _scheduleTimer.Start();
        ApplySchedule();
    }

    public void ScheduleRefresh()
    {
        _refreshDebounce.Stop();
        _refreshDebounce.Start();
    }

    // ------------------------------------------------------------------ detección

    public async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            ScheduleRefresh(); // ya hay una en curso y puede no haber visto el último cambio
            return;
        }
        try
        {
            var found = await Task.Run(Detect);
            // Los escritores en curso pasan al monitor nuevo: el handle del anterior se libera acá abajo.
            foreach (var m in found)
                if (_writers.TryGetValue(m.Id, out var w)) w.Monitor = m;
            foreach (var old in Monitors) Release(old);
            Monitors.Clear();
            foreach (var m in found)
            {
                m.OnUserChange = Request;
                m.PropertyChanged += (_, _) => StateChanged?.Invoke();
                Monitors.Add(m);
            }
            Log.Info($"Brillo: {found.Count} monitor(es): " + string.Join(", ", found.Select(m => $"{m.Name} [{m.BackendLabel}]")));
            CatchUpSchedule();
            MonitorsChanged?.Invoke();
            StateChanged?.Invoke();
        }
        catch (Exception ex) { Log.Error("Detección de monitores", ex); }
        finally { _refreshing = 0; }
    }

    private static List<DisplayMonitor> Detect()
    {
        var list = new List<DisplayMonitor>();
        var names = DisplayConfig.Query();
        var wmiAvailable = WmiGet() is not null;
        var wmiAssigned = false;
        var index = 0;

        foreach (var hmon in Native.GetMonitors())
        {
            index++;
            var info = Native.GetMonitorInfo(hmon);
            names.TryGetValue(info.szDevice, out var target);

            PHYSICAL_MONITOR[] physical = [];
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hmon, out var count) && count > 0)
            {
                physical = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hmon, count, physical)) physical = [];
            }

            var handled = false;
            foreach (var pm in physical)
            {
                if (!handled && GetVCPFeatureAndVCPFeatureReply(pm.hPhysicalMonitor, VCP_BRIGHTNESS, out _, out var cur, out var max) && max > 0)
                {
                    var m = new DisplayMonitor
                    {
                        Id = target?.DevicePath is { Length: > 0 } p ? p : info.szDevice,
                        Name = Friendly(target, pm.szPhysicalMonitorDescription, index),
                        GdiName = info.szDevice,
                        Backend = BrightnessBackend.Ddc,
                        IsInternal = target?.IsInternal ?? false,
                        PhysicalHandle = pm.hPhysicalMonitor,
                        MaxValue = max,
                    };
                    m.SetFromHardware((int)Math.Round(cur * 100.0 / max));
                    list.Add(m);
                    handled = true;
                }
                else
                {
                    DestroyPhysicalMonitor(pm.hPhysicalMonitor);
                }
            }

            if (handled) continue;

            var useWmi = wmiAvailable && !wmiAssigned && (target?.IsInternal ?? true);
            var mon = new DisplayMonitor
            {
                Id = target?.DevicePath is { Length: > 0 } dp ? dp : info.szDevice,
                Name = Friendly(target, null, index),
                GdiName = info.szDevice,
                Backend = useWmi ? BrightnessBackend.Wmi : BrightnessBackend.None,
                IsInternal = target?.IsInternal ?? false,
            };
            if (useWmi)
            {
                wmiAssigned = true;
                mon.SetFromHardware(WmiGet() ?? 50);
            }
            list.Add(mon);
        }
        return list;
    }

    private static string Friendly(DisplayConfig.Target? target, string? physicalDescription, int index)
    {
        if (!string.IsNullOrWhiteSpace(target?.FriendlyName)) return target!.FriendlyName;
        if (target?.IsInternal == true) return L.T("Pantalla integrada");
        if (!string.IsNullOrWhiteSpace(physicalDescription) && !physicalDescription.Contains("Generic", StringComparison.OrdinalIgnoreCase))
            return physicalDescription;
        return L.F("Pantalla {0}", index);
    }

    private static void Release(DisplayMonitor m)
    {
        m.OnUserChange = null;
        if (m.PhysicalHandle != IntPtr.Zero) DestroyPhysicalMonitor(m.PhysicalHandle);
    }

    /// <summary>Relee los valores actuales (por si se cambiaron desde el OSD del monitor).</summary>
    public Task ReadAllAsync() => Task.Run(() =>
    {
        foreach (var m in Monitors.ToList())
        {
            int? value = m.Backend switch
            {
                BrightnessBackend.Ddc when GetVCPFeatureAndVCPFeatureReply(m.PhysicalHandle, VCP_BRIGHTNESS, out _, out var cur, out var max) && max > 0
                    => (int)Math.Round(cur * 100.0 / max),
                BrightnessBackend.Wmi => WmiGet(),
                _ => null,
            };
            if (value is { } v && !_writers.ContainsKey(m.Id))
                Application.Current.Dispatcher.BeginInvoke(() => m.SetFromHardware(v));
        }
    });

    // ------------------------------------------------------------------ escritura (última gana, sin bloquear la UI)

    private sealed class Writer(DisplayMonitor monitor)
    {
        /// <summary>Destino actual: cambia cuando se vuelven a detectar los monitores.</summary>
        public volatile DisplayMonitor Monitor = monitor;
        public int Pending = -1;
        public readonly SemaphoreSlim Signal = new(0, 1);
    }

    private void Request(DisplayMonitor monitor, int value)
    {
        if (!monitor.IsSupported) return;
        var writer = _writers.GetOrAdd(monitor.Id, key =>
        {
            var w = new Writer(monitor);
            _ = Task.Run(() => WriterLoop(key, w));
            return w;
        });
        writer.Monitor = monitor;
        Interlocked.Exchange(ref writer.Pending, value);
        if (writer.Signal.CurrentCount == 0)
        {
            try { writer.Signal.Release(); } catch (SemaphoreFullException) { }
        }
    }

    private async Task WriterLoop(string id, Writer writer)
    {
        while (true)
        {
            if (!await writer.Signal.WaitAsync(TimeSpan.FromSeconds(10)))
            {
                // Inactivo: se descarta el writer (si llegan más pedidos se crea otro).
                _writers.TryRemove(id, out _);
                if (Volatile.Read(ref writer.Pending) < 0) return;
            }
            var v = Interlocked.Exchange(ref writer.Pending, -1);
            if (v < 0) continue;
            var monitor = writer.Monitor;
            var ok = Write(monitor, v);
            // Si justo se volvieron a detectar los monitores, el handle ya no valía: probar con el nuevo.
            if (!ok && writer.Monitor != monitor) ok = Write(writer.Monitor, v);
            // No le llegó: si era un horario, se vuelve a intentar en la próxima detección.
            if (!ok) _scheduleByMonitor.TryRemove(id, out _);
            await Task.Delay(40);
        }
    }

    private static bool Write(DisplayMonitor monitor, int value)
    {
        try
        {
            switch (monitor.Backend)
            {
                case BrightnessBackend.Ddc:
                    if (SetVCPFeature(monitor.PhysicalHandle, VCP_BRIGHTNESS, (uint)Math.Round(value * monitor.MaxValue / 100.0))) return true;
                    Log.Warn($"SetVCPFeature falló en {monitor.Name} (error {Marshal.GetLastWin32Error()})");
                    return false;
                case BrightnessBackend.Wmi:
                    WmiSet(value);
                    return true;
                default:
                    return false;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Brillo {monitor.Name}", ex);
            return false;
        }
    }

    // ------------------------------------------------------------------ WMI

    private static int? WmiGet()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementObject mo in searcher.Get())
                using (mo) return Convert.ToInt32(mo["CurrentBrightness"]);
        }
        catch { }
        return null;
    }

    private static void WmiSet(int value)
    {
        using var cls = new ManagementClass(@"root\WMI", "WmiMonitorBrightnessMethods", null);
        foreach (ManagementObject mo in cls.GetInstances())
            using (mo) mo.InvokeMethod("WmiSetBrightness", [(uint)1, (byte)value]);
    }

    // ------------------------------------------------------------------ acciones

    public void Step(int direction)
    {
        CancelTransition();
        var supported = Monitors.Where(m => m.IsSupported).ToList();
        if (supported.Count == 0) return;
        foreach (var m in supported) m.Brightness += direction * Math.Max(1, _settings.Step);
        HotkeyChanged?.Invoke((int)supported.Average(m => m.Brightness), L.T("Brillo"));
    }

    public void ApplyPreset(BrightnessPreset preset, bool fromHotkey = false)
    {
        CancelTransition();
        _lastPreset = preset.Name; // antes de aplicar: cada monitor que cambia avisa
        ApplyValues(preset);
        StateChanged?.Invoke();
        Log.Info($"Preset de brillo: {preset.Name}");
        if (fromHotkey && Monitors.Any(m => m.IsSupported))
            HotkeyChanged?.Invoke((int)Monitors.Where(m => m.IsSupported).Average(m => m.Brightness), preset.Name);
    }

    /// <summary>Aplica un brillo (global o por monitor). Los monitores sin valor no se tocan.</summary>
    public void ApplyValues(IBrightnessValues values)
    {
        CancelTransition();
        foreach (var m in Monitors.Where(m => m.IsSupported))
            if (values.ValueFor(m.Id) is { } v) m.Brightness = v;
    }

    /// <summary>Aplica lo que indica un horario (su nivel o su brillo propio).</summary>
    public void ApplyScheduleEntry(BrightnessScheduleEntry entry)
    {
        if (entry.Target == ScheduleTarget.Custom)
        {
            ApplyValues(entry);
            Log.Info($"Horario de brillo {BrightnessSchedule.TimeLabel(entry)}: brillo propio");
        }
        else if (FindPreset(entry.Preset) is { } preset)
        {
            ApplyPreset(preset);
        }
        else
        {
            Log.Warn($"Horario de brillo {BrightnessSchedule.TimeLabel(entry)}: no existe el nivel «{entry.Preset}»");
        }
    }

    public void SaveCurrentInto(IBrightnessValues target)
    {
        target.Global = null;
        target.PerMonitor = Monitors.Where(m => m.IsSupported).ToDictionary(m => m.Id, m => m.Brightness);
    }

    public BrightnessPreset? FindPreset(string name) =>
        _settings.Presets.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Horario vigente, o null si la programación está apagada.</summary>
    public ScheduleOccurrence? ActiveSchedule(DateTime now) =>
        _settings.ScheduleEnabled ? BrightnessSchedule.ActiveAt(_settings.Schedule, now, _settings.GetLocation()) : null;

    /// <summary>Nivel que coincide con el brillo real de los monitores (null si se ajustó a mano).</summary>
    public BrightnessPreset? CurrentPreset()
    {
        var scheduled = ActiveSchedule(DateTime.Now)?.Entry is { Target: ScheduleTarget.Preset } e ? e.Preset : null;
        var values = new Dictionary<string, int>();
        foreach (var m in Monitors.Where(m => m.IsSupported)) values[m.Id] = m.Brightness;
        return BrightnessSchedule.MatchPreset(_settings.Presets, values, _lastPreset, scheduled);
    }

    /// <summary>Texto corto de un brillo: "Todos al 80%" o "P27FBA 80% · C24F390 60%".</summary>
    public string Describe(IBrightnessValues v)
    {
        if (v.PerMonitor.Count == 0) return v.Global is { } g ? L.F("Todos al {0}%", g) : L.T("Sin brillo definido");
        var parts = Monitors.Where(m => v.PerMonitor.ContainsKey(m.Id)).Select(m => $"{m.Name} {v.PerMonitor[m.Id]}%").ToList();
        var unknown = v.PerMonitor.Keys.Count(id => Monitors.All(m => m.Id != id));
        if (unknown > 0) parts.Add(L.F("+{0} desconectado(s)", unknown));
        if (v.Global is { } rest) parts.Add(L.F("el resto {0}%", rest));
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Vuelve a evaluar la programación después de editar horarios. Si el horario editado es el vigente,
    /// se aplica de nuevo con sus valores nuevos; si no, solo se aplica si cambió cuál es el vigente.
    /// </summary>
    public void ReevaluateSchedule(string? editedId = null)
    {
        if (editedId is not null && BrightnessSchedule.ActiveAt(_settings.Schedule, DateTime.Now, _settings.GetLocation())?.Entry.Id == editedId)
            _lastScheduleKey = null;
        ApplySchedule();
    }

    /// <param name="animate">
    /// Desde el timer: si hay transición configurada, el brillo llega de a poco. Al arrancar o al editar
    /// horarios va de golpe: ahí no es un cambio de horario sino ponerse al día.
    /// </param>
    private void ApplySchedule(bool animate = false)
    {
        if (!_settings.ScheduleEnabled) { _lastScheduleKey = null; return; }
        var active = BrightnessSchedule.ActiveAt(_settings.Schedule, DateTime.Now, _settings.GetLocation());
        if (active is null || active.Key == _lastScheduleKey) return;
        animate &= _lastScheduleKey is not null && _settings.TransitionSeconds > 0;
        _lastScheduleKey = active.Key;
        foreach (var m in Monitors.Where(m => m.IsSupported)) _scheduleByMonitor[m.Id] = active.Key;
        IBrightnessValues? values = active.Entry.Target == ScheduleTarget.Custom ? active.Entry : FindPreset(active.Entry.Preset);
        if (animate && values is not null)
        {
            if (active.Entry.Target == ScheduleTarget.Preset) _lastPreset = active.Entry.Preset;
            Log.Info($"Horario de brillo {BrightnessSchedule.TimeLabel(active.Entry)}: transición de {_settings.TransitionSeconds} s");
            StartTransition(values, TimeSpan.FromSeconds(_settings.TransitionSeconds));
        }
        else ApplyScheduleEntry(active.Entry);
        StateChanged?.Invoke(); // aunque el brillo no cambie, cambió el horario vigente
    }

    // ------------------------------------------------------------------ transición gradual

    private void StartTransition(IBrightnessValues values, TimeSpan length)
    {
        CancelTransition();
        var plan = new Dictionary<DisplayMonitor, (int From, int To, int LastSet)>();
        foreach (var m in Monitors.Where(m => m.IsSupported))
            if (values.ValueFor(m.Id) is { } v && v != m.Brightness) plan[m] = (m.Brightness, v, m.Brightness);
        if (plan.Count == 0) return;
        _transition = plan;
        _transitionStart = DateTime.Now;
        _transitionLength = length;
        // Un paso por punto de brillo, pero no más de dos por segundo: DDC/CI es lento.
        var maxDelta = plan.Values.Max(p => Math.Abs(p.To - p.From));
        _transitionTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(length.TotalMilliseconds / maxDelta, 500, 10_000));
        _transitionTimer.Start();
    }

    private void TransitionStep()
    {
        if (_transition is null) { _transitionTimer.Stop(); return; }
        var progress = Math.Min(1, (DateTime.Now - _transitionStart) / _transitionLength);
        foreach (var (m, p) in _transition.ToList())
        {
            // Si alguien lo movió a mano durante la transición, ese monitor queda como lo dejó.
            if (m.Brightness != p.LastSet || !Monitors.Contains(m)) { _transition.Remove(m); continue; }
            var v = (int)Math.Round(p.From + (p.To - p.From) * progress);
            m.Brightness = v;
            _transition[m] = p with { LastSet = m.Brightness };
        }
        if (progress >= 1 || _transition.Count == 0) CancelTransition();
        StateChanged?.Invoke();
    }

    private void CancelTransition()
    {
        _transitionTimer.Stop();
        _transition = null;
    }

    /// <summary>
    /// Aplica el horario vigente solo a los monitores que no lo recibieron (se conectaron o encendieron después).
    /// Los que ya lo tenían no se tocan: pueden estar ajustados a mano.
    /// </summary>
    private void CatchUpSchedule()
    {
        if (_lastScheduleKey is not { } key || ActiveSchedule(DateTime.Now) is not { } active || active.Key != key) return;
        IBrightnessValues? values = active.Entry.Target == ScheduleTarget.Custom ? active.Entry : FindPreset(active.Entry.Preset);
        if (values is null) return;
        foreach (var m in Monitors.Where(m => m.IsSupported))
        {
            if (_scheduleByMonitor.TryGetValue(m.Id, out var received) && received == key) continue;
            _scheduleByMonitor[m.Id] = key;
            if (values.ValueFor(m.Id) is not { } v) continue;
            Log.Info($"Horario de brillo {BrightnessSchedule.TimeLabel(active.Entry)}: {m.Name} se conectó después, se pone en {v}%");
            m.Brightness = v;
        }
    }

    public void Dispose()
    {
        _scheduleTimer.Stop();
        CancelTransition();
        foreach (var m in Monitors) Release(m);
    }
}
