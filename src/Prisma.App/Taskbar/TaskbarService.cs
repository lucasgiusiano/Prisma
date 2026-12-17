using System.Windows.Threading;
using Prisma.App.Interop;
using Prisma.App.Services;
using Prisma.Core.Diagnostics;
using Prisma.Core.Taskbar;

namespace Prisma.App.Taskbar;

/// <summary>
/// Reemplazo de TranslucentTB: detecta el estado (escritorio / ventana visible / maximizada /
/// Inicio / búsqueda / vista de tareas / ahorro de batería) por monitor y aplica el acento
/// con SetWindowCompositionAttribute. En Windows 11 el TAP oculta el fondo XAML.
/// </summary>
public sealed class TaskbarService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly HostWindow _host;
    private readonly ReportService _reports;
    private readonly WindowTracker _tracker = new();
    private readonly DispatcherTimer _debounce;
    private readonly DispatcherTimer _reapply;
    private readonly List<IntPtr> _hooks = new();
    private readonly Native.WinEventDelegate _winEvent; // referencia viva: si el GC la junta, crash
    private readonly Dictionary<IntPtr, ResolvedAppearance> _current = new();
    private bool _running;
    private bool _accentFailureReported;
    private bool _tapBackdrop;

    public TapClient Tap { get; }
    public bool IsRunning => _running;
    public IReadOnlyDictionary<IntPtr, ResolvedAppearance> Current => _current;

    public event Action? StateChanged;

    public TaskbarService(SettingsService settings, HostWindow host, ReportService reports)
    {
        _settings = settings;
        _host = host;
        _reports = reports;
        Tap = new TapClient(host, reports, settings.App.Taskbar, settings.App.Diagnostics);
        Tap.StateChanged += () =>
        {
            // Si cambia lo que sabe hacer el TAP (conectó uno v2, o se cayó), el acento cambia.
            if (_tapBackdrop != Tap.SupportsBackdrop)
            {
                _tapBackdrop = Tap.SupportsBackdrop;
                if (_running) { _current.Clear(); Schedule(); }
            }
            StateChanged?.Invoke();
        };

        _winEvent = OnWinEvent;
        _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Evaluate(); };
        _reapply = new DispatcherTimer(DispatcherPriority.Background);
        _reapply.Tick += (_, _) => Reapply();

        _host.TaskbarCreated += OnTaskbarCreated;
        _host.PowerChanged += Schedule;
        _host.DisplayChanged += Schedule;
        _host.SettingChanged += Schedule;
        _settings.TaskbarChanged += () => { if (_running) { _current.Clear(); Schedule(); } };
    }

    public void Start()
    {
        if (_settings.App.Taskbar.Enabled) Enable();
    }

    public void SetEnabled(bool enabled)
    {
        _settings.App.Taskbar.Enabled = enabled;
        _settings.Flush();
        if (enabled) Tap.ResetSafeMode();
        if (enabled) Enable(); else Disable();
    }

    private void Enable()
    {
        if (_running) return;
        _running = true;
        InstallHooks();
        _reapply.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.App.Taskbar.ReapplyIntervalMs, 250, 10000));
        _reapply.Start();
        Tap.Start();
        Evaluate();
        Log.Info("Barra de tareas: activado");
        StateChanged?.Invoke();
    }

    private void Disable()
    {
        if (!_running) return;
        _running = false;
        RemoveHooks();
        _reapply.Stop();
        _debounce.Stop();
        Restore();
        Tap.Stop();
        Log.Info("Barra de tareas: desactivado");
        StateChanged?.Invoke();
    }

    private void OnTaskbarCreated()
    {
        if (!_running) return;
        _current.Clear();
        Tap.OnExplorerRestarted();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) => { t.Stop(); Evaluate(); };
        t.Start();
    }

    // ------------------------------------------------------------------ hooks

    private void InstallHooks()
    {
        const uint flags = Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS;
        (uint, uint)[] ranges =
        [
            (Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND),
            (Native.EVENT_SYSTEM_MINIMIZESTART, Native.EVENT_SYSTEM_MINIMIZEEND),
            (Native.EVENT_OBJECT_DESTROY, Native.EVENT_OBJECT_HIDE),
            (Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_LOCATIONCHANGE),
            (Native.EVENT_OBJECT_CLOAKED, Native.EVENT_OBJECT_UNCLOAKED),
        ];
        foreach (var (min, max) in ranges)
        {
            var h = Native.SetWinEventHook(min, max, IntPtr.Zero, _winEvent, 0, 0, flags);
            if (h != IntPtr.Zero) _hooks.Add(h);
            else Log.Warn($"SetWinEventHook falló para 0x{min:X}");
        }
    }

    private void RemoveHooks()
    {
        foreach (var h in _hooks) Native.UnhookWinEvent(h);
        _hooks.Clear();
    }

    private void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return; // solo ventanas (OBJID_WINDOW)
        if (evt == Native.EVENT_OBJECT_LOCATIONCHANGE && Native.GetAncestor(hwnd, Native.GA_ROOT) != hwnd) return;
        Schedule();
    }

    private void Schedule()
    {
        if (!_running || _debounce.IsEnabled) return;
        _debounce.Start();
    }

    // ------------------------------------------------------------------ evaluación

    private static List<IntPtr> FindTaskbars()
    {
        var list = new List<IntPtr>();
        var primary = Native.FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero) list.Add(primary);
        var secondary = IntPtr.Zero;
        while ((secondary = Native.FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            list.Add(secondary);
        return list;
    }

    private void Evaluate()
    {
        if (!_running) return;
        try
        {
            var cfg = _settings.Taskbar;
            var foreground = Native.GetForegroundWindow();
            var overlay = _tracker.DetectOverlay(foreground);
            var overlayMonitor = foreground != IntPtr.Zero ? Native.MonitorFromWindow(foreground, Native.MONITOR_DEFAULTTONEAREST) : IntPtr.Zero;
            var windows = _tracker.Snapshot(foreground);
            var battery = Native.IsBatterySaverOn();

            ResolvedAppearance? primaryResult = null;
            var taskbars = FindTaskbars();
            var changed = false;

            foreach (var tb in taskbars)
            {
                var mon = Native.MonitorFromWindow(tb, Native.MONITOR_DEFAULTTONEAREST);
                var monitorWindows = windows.Where(w => w.Monitor == mon).Select(w => w.Snapshot).ToList();
                var ov = overlay == ShellOverlay.TaskView ? overlay : (mon == overlayMonitor ? overlay : ShellOverlay.None);

                var result = TaskbarStateResolver.Resolve(cfg, monitorWindows, ov, battery);
                primaryResult ??= result;

                if (!_current.TryGetValue(tb, out var prev) || !SameAppearance(prev, result))
                {
                    _current[tb] = result;
                    changed = true;
                    Apply(tb, result.Appearance);
                }

                // Cada barra con lo suyo (TAP v3). Un TAP viejo lo ignora y usa lo de abajo.
                var look = TapLook(result.Appearance);
                var radius = Math.Clamp((int)Math.Round(result.Appearance.BlurRadius), 0, TapProtocol.RADIUS_MAX);
                Tap.SetTaskbar(tb, TapProtocol.PackLook(look.Argb, look.Flags, look.Mode, radius));
            }

            foreach (var dead in _current.Keys.Where(k => !taskbars.Contains(k)).ToList()) _current.Remove(dead);
            Tap.ForgetTaskbarsExcept(taskbars);

            // Estado por defecto del TAP: el de la barra principal. Es el único que entiende un TAP v1/v2,
            // y el que usa uno v3 para los elementos que no pudo asociar a una barra.
            if (primaryResult is { } p)
            {
                var look = TapLook(p.Appearance);
                Tap.SetFlags(look.Flags);
                Tap.SetBackdrop(look.Mode, look.Argb);
            }

            if (changed) StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("TaskbarService.Evaluate", ex);
        }
    }

    /// <summary>Qué tiene que hacer el TAP con el fondo XAML, la línea y el botón de una barra.</summary>
    private static (uint Flags, int Mode, uint Argb) TapLook(TaskbarAppearance appearance)
    {
        var accent = appearance.Accent;
        uint flags = 0;
        if (accent != AccentType.Normal && !UsesXamlBackdrop(accent)) flags |= TapProtocol.FLAG_HIDE_FILL;
        if (!appearance.ShowLine) flags |= TapProtocol.FLAG_HIDE_STROKE;
        if (!appearance.ShowPeek) flags |= TapProtocol.FLAG_HIDE_PEEK;

        var mode = !UsesXamlBackdrop(accent) ? TapProtocol.BACKDROP_NONE
            : accent == AccentType.Blur ? TapProtocol.BACKDROP_BLUR : TapProtocol.BACKDROP_ACRYLIC;
        var tint = HexColor.Parse(appearance.Color);
        return (flags, mode, ((uint)tint.A << 24) | ((uint)tint.R << 16) | ((uint)tint.G << 8) | tint.B);
    }

    private static bool SameAppearance(ResolvedAppearance a, ResolvedAppearance b) =>
        a.State == b.State && a.MatchedRule == b.MatchedRule &&
        a.Appearance.Accent == b.Appearance.Accent && a.Appearance.Color == b.Appearance.Color &&
        a.Appearance.ShowLine == b.Appearance.ShowLine && a.Appearance.ShowPeek == b.Appearance.ShowPeek &&
        a.Appearance.BlurRadius == b.Appearance.BlurRadius;

    private void Reapply()
    {
        // Explorer a veces resetea el acento (al abrir menús, cambiar de tema, etc.).
        foreach (var (tb, r) in _current)
            if (Native.IsWindow(tb)) Apply(tb, r.Appearance);
    }

    /// <summary>
    /// En Windows 11 los acentos BlurBehind/AcrylicBlurBehind de SetWindowCompositionAttribute se
    /// pintan negros sobre la barra (verificado en 26300). Ahí el desenfoque lo hace el fondo XAML
    /// (BackgroundFill): el TAP v2 le pone un AcrylicBrush con el tinte; sin él, queda el nativo.
    /// </summary>
    private static bool UsesXamlBackdrop(AccentType accent) =>
        AppEnvironment.IsWindows11 && accent is AccentType.Blur or AccentType.Acrylic;

    private void Apply(IntPtr taskbar, TaskbarAppearance appearance)
    {
        var color = HexColor.Parse(appearance.Color);
        if (UsesXamlBackdrop(appearance.Accent))
        {
            // Acento transparente para que DWM no pinte negro debajo del fondo XAML (EnableHostBackdrop
            // también sale negro en 26300). Si el TAP no puede teñir el fondo, el tinte va acá.
            SetAccentOrReport(taskbar, appearance, Native.AccentState.EnableTransparentGradient,
                Tap.SupportsBackdrop ? 0u : color.ToAbgr());
            return;
        }

        var state = appearance.Accent switch
        {
            AccentType.Opaque => Native.AccentState.EnableGradient,
            AccentType.Clear => Native.AccentState.EnableTransparentGradient,
            AccentType.Blur => Native.AccentState.EnableBlurBehind,
            AccentType.Acrylic => Native.AccentState.EnableAcrylicBlurBehind,
            _ => Native.AccentState.Disabled,
        };
        // Acrílico con alfa 0 se ve roto: mínimo 1.
        if (state == Native.AccentState.EnableAcrylicBlurBehind && color.A == 0) color = color with { A = 1 };
        if (state == Native.AccentState.EnableGradient) color = color with { A = 0xFF };

        SetAccentOrReport(taskbar, appearance, state, color.ToAbgr());
    }

    private void SetAccentOrReport(IntPtr taskbar, TaskbarAppearance appearance, Native.AccentState state, uint abgr)
    {
        if (!Native.SetAccent(taskbar, state, abgr) && !_accentFailureReported)
        {
            _accentFailureReported = true;
            _reports.Create("taskbar.accent_failed", "SetWindowCompositionAttribute falló",
                "No se pudo aplicar el acento a la barra de tareas.", ReportSeverity.Warning,
                "Interop/Native.cs → SetAccent. Esta API no está documentada; si Microsoft la cambió, hay que buscar la alternativa (DwmSetWindowAttribute / backdrop).",
                new() { ["accent"] = appearance.Accent.ToString(), ["class"] = Native.GetClassName(taskbar) });
        }
    }

    private void Restore()
    {
        foreach (var tb in FindTaskbars())
            Native.SetAccent(tb, Native.AccentState.Disabled, 0, 0);
        _current.Clear();
        Tap.SetFlags(0);
        Tap.SetBackdrop(TapProtocol.BACKDROP_NONE, 0);
    }

    public void Dispose()
    {
        Disable();
        Tap.Dispose();
    }
}
