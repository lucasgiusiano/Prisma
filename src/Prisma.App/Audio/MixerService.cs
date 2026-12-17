using System.Diagnostics;
using System.Runtime.InteropServices;
using Prisma.App.Interop;
using Prisma.Core.Audio;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;
using static Prisma.App.Audio.CoreAudio;

namespace Prisma.App.Audio;

/// <summary>Una sesión de audio de Windows (un proceso puede tener varias).</summary>
internal sealed record MixerSession(IAudioSessionControl2 Control, ISimpleAudioVolume Volume, IAudioMeterInformation? Meter, uint Pid, AudioSessionState State);

/// <summary>Una app en un dispositivo: todas sus sesiones agrupadas (Chrome abre varias).</summary>
public sealed class MixerApp
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? Path { get; init; }
    /// <summary>Ícono de la sesión o del ejecutable ("ruta,índice").</summary>
    public string? IconPath { get; init; }
    public bool IsSystem { get; init; }
    public required string DeviceId { get; init; }
    internal List<MixerSession> Sessions { get; } = new();

    public IEnumerable<uint> Pids => Sessions.Select(s => s.Pid).Where(p => p != 0).Distinct();
    public bool IsActive => Sessions.Any(s => s.State == AudioSessionState.Active);

    public float Volume
    {
        get
        {
            foreach (var s in Sessions)
                if (s.Volume.GetMasterVolume(out var v) == S_OK) return v;
            return 0;
        }
    }

    public bool Muted => Sessions.Count > 0 && Sessions.All(s => s.Volume.GetMute(out var m) == S_OK && m != 0);

    public float Peak()
    {
        float max = 0;
        foreach (var s in Sessions)
            if (s.Meter is not null && s.Meter.GetPeakValue(out var p) == S_OK && p > max) max = p;
        return max;
    }

    public void SetVolume(float level)
    {
        level = Math.Clamp(level, 0, 1);
        foreach (var s in Sessions) s.Volume.SetMasterVolume(level, IntPtr.Zero);
    }

    public void SetMute(bool mute)
    {
        foreach (var s in Sessions) s.Volume.SetMute(mute ? 1 : 0, IntPtr.Zero);
    }
}

/// <summary>Un dispositivo con su volumen general y sus apps.</summary>
public sealed class MixerEndpoint
{
    public required AudioDevice Device { get; init; }
    internal IAudioEndpointVolume? Volume { get; init; }
    internal IAudioMeterInformation? Meter { get; init; }
    internal IMMDevice? Handle { get; init; }
    public List<MixerApp> Apps { get; } = new();

    public float Level => Volume is not null && Volume.GetMasterVolumeLevelScalar(out var v) == S_OK ? v : 0;
    public bool Muted => Volume is not null && Volume.GetMute(out var m) == S_OK && m != 0;
    public float Peak() => Meter is not null && Meter.GetPeakValue(out var p) == S_OK ? p : 0;
    public void SetLevel(float level) => Volume?.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 1), IntPtr.Zero);
    public void SetMute(bool mute) => Volume?.SetMute(mute ? 1 : 0, IntPtr.Zero);
}

/// <summary>Foto del mezclador. Tiene referencias COM: hay que liberarla con Dispose.</summary>
public sealed class MixerSnapshot : IDisposable
{
    public MixerEndpoint? Output { get; init; }
    public MixerEndpoint? Input { get; init; }
    /// <summary>Otros dispositivos de salida que tienen apps.</summary>
    public List<MixerEndpoint> OtherOutputs { get; init; } = new();

    public IEnumerable<MixerEndpoint> All => new[] { Output, Input }.OfType<MixerEndpoint>().Concat(OtherOutputs);

    public void Dispose()
    {
        foreach (var ep in All)
        {
            foreach (var app in ep.Apps)
            foreach (var s in app.Sessions)
                Release(s.Control); // Volume y Meter son el mismo objeto COM (mismo RCW): se libera una sola vez
            Release(ep.Meter);
            Release(ep.Volume);
            Release(ep.Handle);
        }
    }
}

/// <summary>
/// Mezclador por app (como EarTrumpet): sesiones de audio por dispositivo, volumen/mute/medidor, y mover una app
/// a otro dispositivo. Solo se consulta mientras el panel está abierto (no hay costo con el panel cerrado).
/// </summary>
public sealed class MixerService
{
    private readonly AudioService _audio;
    private readonly AudioSettings _settings;
    private readonly Action<string, string> _reportProblem;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
    private static readonly Dictionary<string, string> NameCache = new(StringComparer.OrdinalIgnoreCase);

    public MixerService(AudioService audio, AudioSettings settings, Action<string, string> reportProblem)
    {
        _audio = audio;
        _settings = settings;
        _reportProblem = reportProblem;
    }

    // ------------------------------------------------------------------ lectura

    public MixerSnapshot Capture()
    {
        var outId = _audio.DefaultId(AudioFlow.Playback);
        var inId = _audio.DefaultId(AudioFlow.Recording);

        var others = new List<MixerEndpoint>();
        foreach (var d in _audio.Devices.Where(d => d.Flow == AudioFlow.Playback && d.IsActive && !Same(d.Id, outId)))
        {
            var ep = Open(d, withApps: true);
            if (ep is null) continue;
            if (ep.Apps.Count > 0) others.Add(ep);
            else new MixerSnapshot { OtherOutputs = [ep] }.Dispose();
        }

        var snapshot = new MixerSnapshot
        {
            Output = _audio.Find(outId) is { } o ? Open(o, withApps: true) : null,
            Input = _audio.Find(inId) is { } i ? Open(i, withApps: false) : null,
            OtherOutputs = others,
        };

        foreach (var app in snapshot.All.SelectMany(e => e.Apps).Where(a => !a.IsSystem))
            _settings.Remember(app.Key, app.Name, app.Path);
        return snapshot;
    }

    /// <summary>Registra las apps que tienen audio ahora (para la lista de elegibles).</summary>
    public void CollectKnownApps()
    {
        try { Capture().Dispose(); }
        catch (Exception ex) { Log.Warn("Mezclador: " + ex.Message); }
    }

    private MixerEndpoint? Open(AudioDevice device, bool withApps)
    {
        var handle = _audio.OpenDevice(device.Id);
        if (handle is null) return null;

        var volIid = IID_IAudioEndpointVolume;
        var meterIid = IID_IAudioMeterInformation;
        var volume = handle.Activate(ref volIid, CLSCTX_ALL, IntPtr.Zero, out var v) == S_OK ? v as IAudioEndpointVolume : null;
        var meter = handle.Activate(ref meterIid, CLSCTX_ALL, IntPtr.Zero, out var m) == S_OK ? m as IAudioMeterInformation : null;
        var ep = new MixerEndpoint { Device = device, Volume = volume, Meter = meter, Handle = handle };
        if (withApps)
        {
            try { ReadApps(ep, handle); }
            catch (Exception ex) { Log.Warn($"Mezclador: no se pudieron leer las apps de {device.Name}: {ex.Message}"); }
        }
        return ep;
    }

    private void ReadApps(MixerEndpoint ep, IMMDevice handle)
    {
        var iid = IID_IAudioSessionManager2;
        if (handle.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) != S_OK || obj is not IAudioSessionManager2 manager) return;
        try
        {
            if (manager.GetSessionEnumerator(out var sessions) != S_OK) return;
            try
            {
                sessions.GetCount(out var count);
                var groups = new Dictionary<string, MixerApp>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var control) != S_OK) continue;
                    if (!TryAdd(ep, control, groups)) Release(control);
                }
                ep.Apps.AddRange(groups.Values.OrderBy(a => a.IsSystem).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase));
            }
            finally { Release(sessions); }
        }
        finally { Release(manager); }
    }

    private bool TryAdd(MixerEndpoint ep, IAudioSessionControl2 control, Dictionary<string, MixerApp> groups)
    {
        if (control.GetState(out var state) != S_OK || state == AudioSessionState.Expired) return false;
        control.GetProcessId(out var pid);
        if (pid == _ownPid) return false; // el "ding" de confirmación de Prisma no es una app para el usuario

        var isSystemSounds = control.IsSystemSoundsSession() == S_OK;
        string key, name;
        string? path = null, icon;
        bool isSystem;
        if (isSystemSounds)
        {
            key = AudioAppKey.SystemSounds;
            name = L.T("Sonidos del sistema");
            icon = @"%windir%\system32\AudioSrv.Dll,-203";
            isSystem = true;
        }
        else
        {
            path = Native.GetProcessPath(pid);
            if (path is null) return false; // el proceso ya terminó
            key = AudioAppKey.FromPath(path);
            control.GetDisplayName(out var display);
            name = !string.IsNullOrWhiteSpace(display) && !display.StartsWith('@') ? display : FriendlyName(path);
            control.GetIconPath(out var sessionIcon);
            icon = !string.IsNullOrWhiteSpace(sessionIcon) && !sessionIcon.StartsWith('@') ? sessionIcon : path + ",0";
            isSystem = path.StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase);
        }
        if (isSystem && !_settings.ShowSystemSounds) return false;

        // La misma interfaz COM implementa el volumen y el medidor de la sesión.
        var volume = (ISimpleAudioVolume)control;
        var meter = control as IAudioMeterInformation;

        if (!groups.TryGetValue(key, out var app))
        {
            app = new MixerApp { Key = key, Name = name, Path = path, IconPath = icon, IsSystem = isSystem, DeviceId = ep.Device.Id };
            groups[key] = app;
        }
        app.Sessions.Add(new MixerSession(control, volume, meter, pid, state));
        return true;
    }

    private static string FriendlyName(string path)
    {
        if (NameCache.TryGetValue(path, out var cached)) return cached;
        string name;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            name = !string.IsNullOrWhiteSpace(info.FileDescription) ? info.FileDescription.Trim()
                 : !string.IsNullOrWhiteSpace(info.ProductName) ? info.ProductName.Trim()
                 : System.IO.Path.GetFileNameWithoutExtension(path);
        }
        catch { name = System.IO.Path.GetFileNameWithoutExtension(path); }
        NameCache[path] = name;
        return name;
    }

    // ------------------------------------------------------------------ mover una app a otro dispositivo

    private const string MmDevApiToken = @"\\?\SWD#MMDEVAPI#";
    private const string RenderInterface = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private object? _policy;
    private bool _policyTried;

    /// <summary>Si Windows permite elegir el dispositivo por app (interfaz no documentada).</summary>
    public bool CanRoute => Policy() is not null;

    private object? Policy()
    {
        if (_policyTried) return _policy;
        _policyTried = true;
        IntPtr className = IntPtr.Zero, factory = IntPtr.Zero;
        var legacy = Environment.OSVersion.Version.Build < 21390;
        try
        {
            const string cls = "Windows.Media.Internal.AudioPolicyConfig";
            WindowsCreateString(cls, cls.Length, out className);
            var iid = legacy ? typeof(IAudioPolicyConfigFactoryLegacy).GUID : typeof(IAudioPolicyConfigFactory).GUID;
            var hr = RoGetActivationFactory(className, ref iid, out factory);
            if (hr != S_OK || factory == IntPtr.Zero) throw new COMException("RoGetActivationFactory", hr);
            var obj = Marshal.GetObjectForIUnknown(factory);
            _policy = legacy ? (IAudioPolicyConfigFactoryLegacy)obj : (IAudioPolicyConfigFactory)obj;
        }
        catch (Exception ex)
        {
            Log.Warn("Mezclador: no está disponible el cambio de dispositivo por app: " + ex.Message);
            _reportProblem("No se puede mover apps entre dispositivos",
                $"Windows no ofreció la interfaz AudioPolicyConfig ({ex.Message}). Puede que una actualización la haya cambiado. " +
                "El mezclador sigue funcionando; solo se oculta «Reproducir en».");
        }
        finally
        {
            if (factory != IntPtr.Zero) Marshal.Release(factory);
            if (className != IntPtr.Zero) WindowsDeleteString(className);
        }
        return _policy;
    }

    private int SetPersisted(uint pid, ERole role, IntPtr device) => Policy() switch
    {
        IAudioPolicyConfigFactory p => p.SetPersistedDefaultAudioEndpoint(pid, (int)AudioFlow.Playback, role, device),
        IAudioPolicyConfigFactoryLegacy p => p.SetPersistedDefaultAudioEndpoint(pid, (int)AudioFlow.Playback, role, device),
        _ => -1,
    };

    private int GetPersisted(uint pid, ERole role, out IntPtr device)
    {
        device = IntPtr.Zero;
        return Policy() switch
        {
            IAudioPolicyConfigFactory p => p.GetPersistedDefaultAudioEndpoint(pid, (int)AudioFlow.Playback, role, out device),
            IAudioPolicyConfigFactoryLegacy p => p.GetPersistedDefaultAudioEndpoint(pid, (int)AudioFlow.Playback, role, out device),
            _ => -1,
        };
    }

    /// <summary>Dispositivo elegido para la app, o null si usa el predeterminado.</summary>
    public string? GetAppDevice(MixerApp app)
    {
        if (app.IsSystem || Policy() is null) return null;
        foreach (var pid in app.Pids)
        {
            try
            {
                if (GetPersisted(pid, ERole.Multimedia, out var h) != S_OK || h == IntPtr.Zero) continue;
                try
                {
                    var raw = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(h, out var len), len);
                    var start = raw.IndexOf("MMDEVAPI#", StringComparison.OrdinalIgnoreCase);
                    if (start < 0) continue;
                    start += "MMDEVAPI#".Length;
                    var end = raw.IndexOf('#', start);
                    return end > start ? raw[start..end] : raw[start..];
                }
                finally { WindowsDeleteString(h); }
            }
            catch (Exception ex) { Log.Debug("GetPersistedDefaultAudioEndpoint: " + ex.Message); }
        }
        return null;
    }

    /// <summary>Hace que la app suene por <paramref name="deviceId"/> (null = volver al predeterminado).</summary>
    public bool RouteApp(MixerApp app, string? deviceId)
    {
        if (app.IsSystem || Policy() is null) return false;
        var hstring = IntPtr.Zero;
        try
        {
            if (deviceId is not null)
            {
                var full = MmDevApiToken + deviceId + RenderInterface;
                WindowsCreateString(full, full.Length, out hstring);
            }
            var ok = false;
            foreach (var pid in app.Pids)
            {
                var a = SetPersisted(pid, ERole.Console, hstring);
                var b = SetPersisted(pid, ERole.Multimedia, hstring);
                ok |= a == S_OK && b == S_OK;
                if (a != S_OK || b != S_OK) Log.Warn($"SetPersistedDefaultAudioEndpoint({app.Name}, {pid}) = 0x{a:X8}/0x{b:X8}");
            }
            if (ok) Log.Info($"Mezclador: {app.Name} → {(deviceId is null ? "predeterminado" : _audio.Find(deviceId)?.Name ?? deviceId)}");
            return ok;
        }
        catch (Exception ex)
        {
            Log.Error("Mezclador: mover app", ex);
            return false;
        }
        finally
        {
            if (hstring != IntPtr.Zero) WindowsDeleteString(hstring);
        }
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
