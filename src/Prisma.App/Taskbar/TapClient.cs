using System.Runtime.InteropServices;
using System.Windows.Threading;
using Prisma.App.Interop;
using Prisma.App.Services;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;

namespace Prisma.App.Taskbar;

public enum TapState { NotRequired, Disabled, Injecting, Connected, Failed, SafeMode }

/// <param name="Bound">Elementos que el TAP pudo asociar a su barra (v3). Si es menor que Fill, esas barras usan el estado por defecto.</param>
public sealed record TapStatus(int Frames, int Fill, int Stroke, int Peek, uint Flags, int Bound);

/// <summary>
/// Carga PrismaExplorerTap.dll en explorer.exe (XAML Diagnostics), le manda los flags y
/// vigila su salud. Cualquier cosa rara (no carga, no responde, no encuentra los elementos
/// XAML esperados, explorer se cae) termina en un reporte para revisar el código.
/// </summary>
public sealed class TapClient : IDisposable
{
    [DllImport("Windows.UI.Xaml.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int InitializeXamlDiagnosticsEx(string endPointName, uint pid, string? wszDllXamlDiagnostics,
        string wszTAPDllName, Guid tapClsid, string? wszInitializationData);

    private readonly HostWindow _host;
    private readonly ReportService _reports;
    private readonly TaskbarModuleSettings _settings;
    private readonly DiagnosticsSettings _diag;
    private readonly DispatcherTimer _helloTimeout;
    private readonly DispatcherTimer _healthTimer;
    private readonly List<DateTime> _injections = new();
    private readonly HashSet<string> _sessionIssues = new();

    private uint _flags;
    private (int Mode, uint Argb) _backdrop;
    private readonly Dictionary<IntPtr, ulong> _looks = new();
    private string? _lastDump;
    private Action<string>? _dumpWaiter;
    private int _injectAttempt;

    public TapState State { get; private set; } = TapState.Injecting;
    public TapStatus? Status { get; private set; }
    public string? LastError { get; private set; }
    public string? ActiveIssue { get; private set; }
    /// <summary>Versión que reportó el TAP en HELLO (0 = todavía no conectó).</summary>
    public int TapVersion { get; private set; }
    /// <summary>¿El TAP cargado sabe reemplazar el pincel del fondo (desenfoque/acrílico en Windows 11)?</summary>
    public bool SupportsBackdrop => State == TapState.Connected && TapVersion >= TapProtocol.BackdropMinVersion;
    /// <summary>¿El TAP cargado acepta un estado por barra y el radio del desenfoque?</summary>
    public bool SupportsPerTaskbar => State == TapState.Connected && TapVersion >= TapProtocol.PerTaskbarMinVersion;

    public event Action? StateChanged;

    public TapClient(HostWindow host, ReportService reports, TaskbarModuleSettings settings, DiagnosticsSettings diag)
    {
        _host = host;
        _reports = reports;
        _settings = settings;
        _diag = diag;
        _host.CopyDataReceived += OnCopyData;

        _helloTimeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _helloTimeout.Tick += (_, _) => { _helloTimeout.Stop(); OnHelloTimeout(); };

        _healthTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _healthTimer.Tick += (_, _) => { _healthTimer.Stop(); HealthCheck(); };
    }

    private static string DllPath => Path.Combine(AppContext.BaseDirectory, TapProtocol.DllName);

    /// <summary>
    /// explorer deja la DLL cargada (fijada) hasta que se reinicia. Se inyecta una copia con hash
    /// en %LOCALAPPDATA%\Prisma\tap para que el archivo de la carpeta de la app nunca quede bloqueado
    /// (se puede recompilar/actualizar sin reiniciar explorer). Solo en la versión zip.
    /// </summary>
    private static string StageDll()
    {
        var bytes = File.ReadAllBytes(DllPath);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..12].ToLowerInvariant();
        var dir = Path.Combine(AppEnvironment.LocalDir, "tap");
        Directory.CreateDirectory(dir);
        var staged = Path.Combine(dir, $"PrismaExplorerTap-{hash}.dll");
        if (!File.Exists(staged)) File.WriteAllBytes(staged, bytes);

        foreach (var old in Directory.EnumerateFiles(dir, "PrismaExplorerTap-*.dll").Where(f => f != staged))
        {
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { } // en uso por explorer
        }
        return staged;
    }

    private void SetState(TapState state, string? error = null)
    {
        State = state;
        if (error is not null) LastError = error;
        StateChanged?.Invoke();
    }

    // ------------------------------------------------------------------ ciclo de vida

    public void Start()
    {
        if (!AppEnvironment.IsWindows11) { SetState(TapState.NotRequired); return; }
        if (!_settings.UseExplorerTap) { SetState(TapState.Disabled); return; }
        if (State == TapState.SafeMode) return;
        _injectAttempt = 0;
        Inject();
    }

    /// <summary>Sale del modo seguro (lo pide el usuario al reactivar la barra o el TAP).</summary>
    public void ResetSafeMode()
    {
        if (State != TapState.SafeMode) return;
        _injections.Clear();
        SetState(TapState.Disabled);
    }

    public void Stop()
    {
        SendFlags(0, force: true);
        SendBackdrop((TapProtocol.BACKDROP_NONE, 0), force: true);
        ClearTaskbars();
        _helloTimeout.Stop();
        _healthTimer.Stop();
        if (State is TapState.Connected or TapState.Injecting) SetState(TapState.Disabled);
    }

    /// <summary>Explorer se reinició: el TAP murió con él. Reinyectar, salvo que parezca que lo estamos rompiendo.</summary>
    public void OnExplorerRestarted()
    {
        if (State is TapState.NotRequired or TapState.Disabled or TapState.SafeMode) return;

        var now = DateTime.UtcNow;
        _injections.RemoveAll(t => now - t > TimeSpan.FromSeconds(120));
        if (_injections.Count >= 3)
        {
            SetState(TapState.SafeMode, "Explorer se reinició varias veces justo después de inyectar.");
            _reports.Create("taskbar.explorer_crash_loop",
                "Explorer se reinicia después de cargar el TAP",
                "explorer.exe se reinició 3+ veces en menos de 2 minutos después de cargar PrismaExplorerTap.dll. " +
                "Se desactivó la inyección (modo seguro) para no dejar el sistema inestable. La barra queda solo con SetWindowCompositionAttribute.",
                ReportSeverity.Error,
                hint: "Probable crash dentro de native/ExplorerTap/ExplorerTap.cpp (Track/ApplyOne/OnVisualTreeChange). " +
                      "Revisar el Visor de eventos → Registros de Windows → Aplicación (Application Error, explorer.exe, módulo PrismaExplorerTap.dll).");
            return;
        }

        Status = null;
        _looks.Clear(); // las barras nuevas tienen otros HWND
        SetState(TapState.Injecting);
        _injectAttempt = 0;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        t.Tick += (_, _) => { t.Stop(); Inject(); };
        t.Start();
    }

    private void Inject()
    {
        _injectAttempt++;

        var existing = Native.FindWindowEx(Native.HWND_MESSAGE, IntPtr.Zero, TapProtocol.TapWindowClass, null);
        if (existing != IntPtr.Zero)
        {
            Log.Info("TAP ya cargado en explorer: re-attach");
            SetState(TapState.Injecting);
            Native.PostMessage(existing, TapProtocol.WM_ATTACH, (IntPtr)Environment.ProcessId, IntPtr.Zero);
            _helloTimeout.Start();
            return;
        }

        if (!File.Exists(DllPath))
        {
            SetState(TapState.Failed, "Falta PrismaExplorerTap.dll");
            Issue("taskbar.tap_missing", "Falta PrismaExplorerTap.dll",
                $"No se encontró {DllPath}. Sin el TAP, en Windows 11 el fondo XAML de la barra tapa el efecto.",
                ReportSeverity.Error,
                "Compilar native/ExplorerTap con CMake (ver README) o descargar el build de la CI y copiar la DLL junto a Prisma.exe.");
            return;
        }

        var tray = Native.FindWindow("Shell_TrayWnd", null);
        Native.GetWindowThreadProcessId(tray, out var explorerPid);
        if (tray == IntPtr.Zero || explorerPid == 0)
        {
            RetryOrFail("No se encontró Shell_TrayWnd (explorer no está corriendo).", 0);
            return;
        }

        // En la versión de la Store se carga la del paquete: una copia en LocalAppData quedaría en la carpeta
        // privada del paquete, que explorer no ve. Tampoco hace falta: cada actualización se instala en una
        // carpeta nueva, así que la DLL que explorer tiene fijada nunca bloquea la siguiente.
        string dll;
        if (AppEnvironment.IsPackaged) dll = DllPath;
        else
        {
            try { dll = StageDll(); }
            catch (Exception ex) { Log.Warn("No se pudo copiar la DLL a LocalAppData, se usa la original: " + ex.Message); dll = DllPath; }
        }

        int hr = 0;
        for (var i = 1; i <= 10; i++)
        {
            try
            {
                hr = InitializeXamlDiagnosticsEx($"VisualDiagConnection{i}", explorerPid, null, dll,
                    TapProtocol.Clsid, Environment.ProcessId.ToString());
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                SetState(TapState.Failed, ex.Message);
                Issue("taskbar.tap_api_missing", "InitializeXamlDiagnosticsEx no disponible",
                    "Windows.UI.Xaml.dll no exporta InitializeXamlDiagnosticsEx en este sistema.", ReportSeverity.Error,
                    "Revisar TapClient.Inject(). Puede que Microsoft haya movido/renombrado la API de XAML Diagnostics.",
                    new() { ["exception"] = ex.Message });
                return;
            }
            if (hr == 0) break;
        }

        if (hr != 0)
        {
            RetryOrFail($"InitializeXamlDiagnosticsEx devolvió 0x{hr:X8}", hr);
            return;
        }

        Log.Info($"TAP inyectado en explorer (pid {explorerPid})");
        _injections.Add(DateTime.UtcNow);
        SetState(TapState.Injecting);
        _helloTimeout.Start();
    }

    private void RetryOrFail(string message, int hr)
    {
        if (_injectAttempt < 4)
        {
            Log.Warn($"{message} — reintento {_injectAttempt}/4");
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (_, _) => { t.Stop(); Inject(); };
            t.Start();
            return;
        }
        SetState(TapState.Failed, message);
        Issue("taskbar.tap_inject_failed", "No se pudo cargar el TAP en explorer",
            message, ReportSeverity.Error,
            "TapClient.Inject(). HRESULTs comunes: 0x80070005 (acceso denegado: ¿Prisma corre con otro nivel de integridad?), " +
            "0x8007007E (DLL o dependencia no encontrada: revisar CRT estático en CMakeLists.txt), " +
            "0x80040111 (CLSID no coincide entre TapProtocol.cs y ExplorerTap.cpp).",
            new() { ["hresult"] = $"0x{hr:X8}", ["dll"] = DllPath });
    }

    private void OnHelloTimeout()
    {
        if (State == TapState.Connected) return;
        SetState(TapState.Failed, "El TAP no respondió");
        Issue("taskbar.tap_no_response", "El TAP se cargó pero no respondió",
            "InitializeXamlDiagnosticsEx tuvo éxito pero PrismaExplorerTap.dll no mandó HELLO en 10 s.",
            ReportSeverity.Error,
            "native/ExplorerTap/ExplorerTap.cpp: SetSite → TapThread → AttachHost. Verificar que la ventana host se llame " +
            $"\"{HostWindow.Title}\" en ambos lados y que WM_COPYDATA llegue (UIPI).");
    }

    // ------------------------------------------------------------------ flags

    public void SetFlags(uint flags) => SendFlags(flags, force: false);

    private void SendFlags(uint flags, bool force)
    {
        if (flags == _flags && !force) return;
        _flags = flags;
        var w = Native.FindWindowEx(Native.HWND_MESSAGE, IntPtr.Zero, TapProtocol.TapWindowClass, null);
        if (w != IntPtr.Zero) Native.PostMessage(w, TapProtocol.WM_SET_FLAGS, (IntPtr)flags, IntPtr.Zero);
        if (State == TapState.Connected) ScheduleHealthCheck();
    }

    /// <summary>Fondo XAML de la barra (TAP v2+). Con un TAP viejo el mensaje se ignora.</summary>
    public void SetBackdrop(int mode, uint argb) => SendBackdrop((mode, argb), force: false);

    private void SendBackdrop((int Mode, uint Argb) backdrop, bool force)
    {
        if (backdrop == _backdrop && !force) return;
        _backdrop = backdrop;
        var w = Native.FindWindowEx(Native.HWND_MESSAGE, IntPtr.Zero, TapProtocol.TapWindowClass, null);
        if (w != IntPtr.Zero)
            Native.PostMessage(w, TapProtocol.WM_SET_BACKDROP, (IntPtr)backdrop.Mode, (IntPtr)unchecked((int)backdrop.Argb));
    }

    /// <summary>Estado propio de una barra (TAP v3+). Con un TAP viejo el mensaje se ignora.</summary>
    public void SetTaskbar(IntPtr taskbar, ulong look)
    {
        if (_looks.TryGetValue(taskbar, out var prev) && prev == look) return;
        _looks[taskbar] = look;
        var w = Native.FindWindowEx(Native.HWND_MESSAGE, IntPtr.Zero, TapProtocol.TapWindowClass, null);
        if (w != IntPtr.Zero) Native.PostMessage(w, TapProtocol.WM_SET_TASKBAR, taskbar, (IntPtr)(long)look);
    }

    /// <summary>Olvida las barras que ya no existen (se desconectó un monitor).</summary>
    public void ForgetTaskbarsExcept(IReadOnlyCollection<IntPtr> alive)
    {
        foreach (var dead in _looks.Keys.Where(k => !alive.Contains(k)).ToList()) _looks.Remove(dead);
    }

    private void ClearTaskbars()
    {
        _looks.Clear();
        var w = Native.FindWindowEx(Native.HWND_MESSAGE, IntPtr.Zero, TapProtocol.TapWindowClass, null);
        if (w != IntPtr.Zero) Native.PostMessage(w, TapProtocol.WM_SET_TASKBAR, IntPtr.Zero, IntPtr.Zero);
    }

    private void ResendTaskbars()
    {
        var w = Native.FindWindowEx(Native.HWND_MESSAGE, IntPtr.Zero, TapProtocol.TapWindowClass, null);
        if (w == IntPtr.Zero) return;
        foreach (var (taskbar, look) in _looks)
            Native.PostMessage(w, TapProtocol.WM_SET_TASKBAR, taskbar, (IntPtr)(long)look);
    }

    public void RequestDump(Action<string> onDump)
    {
        _dumpWaiter = onDump;
        var w = Native.FindWindowEx(Native.HWND_MESSAGE, IntPtr.Zero, TapProtocol.TapWindowClass, null);
        if (w == IntPtr.Zero) { onDump("(TAP no cargado)"); _dumpWaiter = null; return; }
        Native.PostMessage(w, TapProtocol.WM_REQUEST_DUMP, IntPtr.Zero, IntPtr.Zero);

        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timeout.Tick += (_, _) =>
        {
            timeout.Stop();
            if (_dumpWaiter is { } waiter) { _dumpWaiter = null; waiter(_lastDump ?? "(sin respuesta del TAP)"); }
        };
        timeout.Start();
    }

    // ------------------------------------------------------------------ mensajes del TAP

    private void OnCopyData(int kind, string text)
    {
        switch (kind)
        {
            case TapProtocol.CD_HELLO:
                _helloTimeout.Stop();
                Log.Info($"TAP conectado: {text}");
                TapVersion = ParseVersion(text);
                if (TapVersion < TapProtocol.BackdropMinVersion)
                    Log.Info("TAP viejo cargado en explorer: el desenfoque usa el fondo nativo de Windows hasta que se reinicie explorer.");
                SetState(TapState.Connected);
                SendFlags(_flags, force: true);
                SendBackdrop(_backdrop, force: true);
                ResendTaskbars();
                ScheduleHealthCheck();
                break;

            case TapProtocol.CD_STATUS:
                Status = ParseStatus(text);
                Log.Debug($"TAP status: {text}");
                if (SupportsPerTaskbar && Status.Bound < Status.Fill && _sessionIssues.Add("unbound"))
                    Log.Warn($"TAP: {Status.Fill - Status.Bound} fondo(s) sin barra asociada; usan el estado de la principal ({text})");
                StateChanged?.Invoke();
                ScheduleHealthCheck();
                break;

            case TapProtocol.CD_DUMP:
                _lastDump = text;
                if (_dumpWaiter is { } waiter) { _dumpWaiter = null; waiter(text); }
                break;

            case TapProtocol.CD_ERROR:
                Log.Warn($"TAP error: {text}");
                LastError = text;
                var code = text.Split('|')[0];
                if (_sessionIssues.Add("err:" + code))
                {
                    _reports.Create($"taskbar.tap_error.{code}", $"Error dentro del TAP ({code})", text, ReportSeverity.Warning,
                        $"native/ExplorerTap/ExplorerTap.cpp — buscar SendError(L\"{code}\"...).");
                }
                StateChanged?.Invoke();
                break;

            case TapProtocol.CD_LOG:
                Log.Info("[tap] " + text);
                break;
        }
    }

    private static int ParseVersion(string hello)
    {
        foreach (var part in hello.Split(';'))
            if (part.StartsWith("version=") && int.TryParse(part["version=".Length..], out var v)) return v;
        return 1;
    }

    private static TapStatus ParseStatus(string text)
    {
        var map = text.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0], p => p[1]);
        int I(string k) => map.TryGetValue(k, out var v) && int.TryParse(v, out var n) ? n : 0;
        return new TapStatus(I("frames"), I("fill"), I("stroke"), I("peek"), (uint)I("flags"), I("bound"));
    }

    private void ScheduleHealthCheck()
    {
        _healthTimer.Stop();
        _healthTimer.Start();
    }

    // ------------------------------------------------------------------ salud → reportes

    private void HealthCheck()
    {
        if (State != TapState.Connected || Status is not { } s) return;

        string? issue = null;
        if (s.Frames == 0)
            issue = "taskbar.frame_not_found";
        else if ((_flags & TapProtocol.FLAG_HIDE_FILL) != 0 && s.Fill < s.Frames)
            issue = "taskbar.background_not_found";
        else if ((_flags & TapProtocol.FLAG_HIDE_STROKE) != 0 && s.Stroke < s.Frames)
            issue = "taskbar.stroke_not_found";
        else if ((_flags & TapProtocol.FLAG_HIDE_PEEK) != 0 && s.Peek == 0)
            issue = "taskbar.peek_not_found";

        if (issue is null)
        {
            if (ActiveIssue is not null) Log.Info($"Barra OK de nuevo (antes: {ActiveIssue})");
            ActiveIssue = null;
            _diag.LastGoodWindowsBuild = AppEnvironment.WindowsBuild;
            StateChanged?.Invoke();
            return;
        }

        ActiveIssue = issue;
        StateChanged?.Invoke();
        if (!_sessionIssues.Add(issue)) return;

        var details = new Dictionary<string, string>
        {
            ["tap.status"] = $"frames={s.Frames} fill={s.Fill} stroke={s.Stroke} peek={s.Peek} flags={_flags}",
        };

        var (title, summary, severity, hint) = issue switch
        {
            "taskbar.frame_not_found" => (
                "No se encontró la barra XAML (Taskbar.TaskbarFrame)",
                "El TAP está cargado pero no vio ningún elemento de tipo Taskbar.TaskbarFrame. Probablemente Windows cambió la estructura de la barra.",
                ReportSeverity.Error,
                "native/ExplorerTap/ExplorerTap.cpp → constante FrameType. Buscar en el volcado el tipo raíz nuevo de la barra."),
            "taskbar.background_not_found" => (
                "No se encontró el fondo XAML de la barra (BackgroundFill)",
                "Hay barras XAML pero no se encontró el Rectangle \"BackgroundFill\" dentro. El efecto queda tapado por el fondo de Windows.",
                ReportSeverity.Error,
                "ExplorerTap.cpp → OnVisualTreeChange: nombre \"BackgroundFill\". Buscar en el volcado el elemento que pinta el fondo (ej. Rectangle/Border bajo Taskbar.TaskbarBackground)."),
            "taskbar.stroke_not_found" => (
                "No se encontró la línea superior de la barra (BackgroundStroke)",
                "show_line=false no se puede aplicar: falta el elemento \"BackgroundStroke\".",
                ReportSeverity.Warning,
                "ExplorerTap.cpp → OnVisualTreeChange: nombre \"BackgroundStroke\"."),
            _ => (
                "No se encontró el botón \"Mostrar escritorio\"",
                "show_peek=false no se puede aplicar: no apareció ShowDesktopStack/ShowDesktopButton.",
                ReportSeverity.Warning,
                "ExplorerTap.cpp → IsPeekCandidate(). Buscar en el volcado el elemento del extremo derecho de la bandeja."),
        };

        RequestDump(dump => Issue(issue, title, summary, severity, hint, details,
            new() { ["Árbol XAML de la barra (volcado del TAP)"] = dump }));
    }

    private void Issue(string kind, string title, string summary, ReportSeverity severity, string hint,
        Dictionary<string, string>? details = null, Dictionary<string, string>? attachments = null)
    {
        details ??= new();
        details["tap.state"] = State.ToString();
        if (LastError is not null) details["tap.last_error"] = LastError;
        _reports.Create(kind, title, summary, severity, hint, details, attachments);
    }

    public void Dispose()
    {
        _host.CopyDataReceived -= OnCopyData;
        Stop();
    }
}
