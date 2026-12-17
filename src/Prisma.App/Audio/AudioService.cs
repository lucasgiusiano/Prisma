using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Prisma.Core.Audio;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;
using static Prisma.App.Audio.CoreAudio;

namespace Prisma.App.Audio;

public sealed class AudioDevice
{
    public required string Id { get; init; }
    public required AudioFlow Flow { get; init; }
    /// <summary>Nombre completo, como en el panel de sonido: "Altavoces (Xiaomi Desktop Speaker-6004)".</summary>
    public required string Name { get; init; }
    public FormFactor FormFactor { get; init; } = FormFactor.Unknown;
    public uint State { get; init; }
    /// <summary>Ícono del panel de sonido ("%windir%\system32\mmres.dll,-3010").</summary>
    public string? IconPath { get; init; }

    public bool IsActive => State == DEVICE_STATE_ACTIVE;
    /// <summary>Windows ya no lo lista (desinstalado o nunca visto en esta sesión): solo se conoce por settings.json.</summary>
    public bool IsMissing => State == 0;

    public string StateLabel => State switch
    {
        DEVICE_STATE_ACTIVE => L.T("Conectado"),
        DEVICE_STATE_UNPLUGGED => L.T("Desconectado"),
        DEVICE_STATE_DISABLED => L.T("Deshabilitado"),
        DEVICE_STATE_NOTPRESENT => L.T("No presente"),
        _ => L.T("No encontrado"),
    };
}

public enum AudioSwitchSource { Hotkey, Tray, Flyout, Settings, AutoConnect }

/// <summary>Resultado de un cambio: Device es null cuando se activó el paso "Silencio".</summary>
public sealed record AudioSwitchInfo(AudioFlow Flow, AudioDevice? Device, AudioSwitchSource Source)
{
    public bool IsMute => Device is null;
}

/// <summary>
/// Reemplazo de SoundSwitch: lista los dispositivos de reproducción y grabación, cambia el predeterminado
/// (y el de comunicaciones) rotando entre los marcados, con paso "Silencio" opcional.
/// Todo corre en el hilo de la UI (MMDeviceEnumerator es de modelo "Both").
/// </summary>
public sealed class AudioService : IDisposable
{
    private readonly AudioSettings _settings;
    private readonly DispatcherTimer _refreshDebounce;
    private IMMDeviceEnumerator? _enumerator;
    private NotificationClient? _client;
    private bool _started;

    private readonly Dictionary<AudioFlow, string?> _defaults = new() { [AudioFlow.Playback] = null, [AudioFlow.Recording] = null };
    // Dispositivo que Prisma silenció al entrar en el paso "Silencio" (por dirección).
    private readonly Dictionary<AudioFlow, string?> _muted = new() { [AudioFlow.Playback] = null, [AudioFlow.Recording] = null };

    public List<AudioDevice> Devices { get; private set; } = new();

    /// <summary>Cambió la lista o el estado de algún dispositivo.</summary>
    public event Action? DevicesChanged;
    /// <summary>Cambió el predeterminado (desde Prisma o desde Windows).</summary>
    public event Action? DefaultChanged;
    /// <summary>Prisma cambió de dispositivo (para la notificación y el sonido).</summary>
    public event Action<AudioSwitchInfo>? Switched;
    /// <summary>Un atajo no pudo hacer nada (texto para mostrar en el OSD).</summary>
    public event Action<string>? Failed;

    public AudioService(AudioSettings settings)
    {
        _settings = settings;
        _refreshDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _refreshDebounce.Tick += (_, _) => { _refreshDebounce.Stop(); Refresh(); };
    }

    public void Start()
    {
        try
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            _client = new NotificationClient(this);
            var hr = _enumerator.RegisterEndpointNotificationCallback(_client);
            if (hr != S_OK) Log.Warn($"Audio: no se pudo registrar el aviso de cambios (0x{hr:X8})");
        }
        catch (Exception ex)
        {
            Log.Error("Audio: no se pudo inicializar Core Audio", ex);
            return;
        }
        Refresh();
        // Si Prisma se cerró en el paso "Silencio", se retoma: el dispositivo sigue silenciado y el
        // siguiente atajo lo vuelve a activar. Si mientras tanto cambió algo, ValidateMuteState lo descarta.
        foreach (var flow in new[] { AudioFlow.Playback, AudioFlow.Recording })
        {
            _muted[flow] = _settings.For(flow).MutedDevice;
            ValidateMuteState(flow);
        }
        _started = true;
    }

    // ------------------------------------------------------------------ lectura

    public void Refresh()
    {
        if (_enumerator is null) return;
        var previous = Devices.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
        var list = new List<AudioDevice>();
        foreach (var flow in new[] { AudioFlow.Playback, AudioFlow.Recording })
        {
            foreach (var device in Enumerate(flow))
            {
                // Los "no presentes" y deshabilitados son muchos y viejos: solo interesan si el usuario los usa.
                var relevant = device.State is DEVICE_STATE_ACTIVE or DEVICE_STATE_UNPLUGGED || IsKnown(device.Id);
                if (relevant) list.Add(device);
            }
        }

        // Marcados que Windows ya no lista: se muestran con el último nombre conocido.
        foreach (var entry in _settings.Devices)
        {
            if (list.Any(d => Same(d.Id, entry.Id)) || !InRotation(entry.Flow, entry.Id)) continue;
            list.Add(new AudioDevice { Id = entry.Id, Flow = entry.Flow, Name = entry.Name, State = 0 });
        }

        // Recordar el nombre de los marcados para cuando no estén.
        foreach (var d in list.Where(d => !d.IsMissing && InRotation(d.Flow, d.Id)))
            if (_settings.Find(d.Id) is not { } e || e.Name != d.Name) _settings.GetOrAdd(d.Id, d.Flow, d.Name);

        Devices = list;
        RefreshDefaults(raise: false);
        DevicesChanged?.Invoke();
        DefaultChanged?.Invoke();

        if (_started && _settings.AutoSwitchOnConnect) AutoSwitch(previous, list);
    }

    private List<AudioDevice> Enumerate(AudioFlow flow)
    {
        var result = new List<AudioDevice>();
        if (_enumerator!.EnumAudioEndpoints((int)flow, DEVICE_STATEMASK_ALL, out var collection) != S_OK) return result;
        try
        {
            collection.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var dev) != S_OK) continue;
                try { if (Read(dev, flow) is { } d) result.Add(d); }
                catch (Exception ex) { Log.Warn("Audio: no se pudo leer un dispositivo: " + ex.Message); }
                finally { Release(dev); }
            }
        }
        finally { Release(collection); }
        return result;
    }

    private static AudioDevice? Read(IMMDevice dev, AudioFlow flow)
    {
        if (dev.GetId(out var id) != S_OK || string.IsNullOrEmpty(id)) return null;
        dev.GetState(out var state);
        string? name = null, desc = null, iface = null, icon = null;
        uint? form = null;
        if (dev.OpenPropertyStore(STGM_READ, out var store) == S_OK)
        {
            try
            {
                name = GetString(store, PKEY_Device_FriendlyName);
                desc = GetString(store, PKEY_Device_DeviceDesc);
                iface = GetString(store, PKEY_DeviceInterface_FriendlyName);
                icon = GetString(store, PKEY_DeviceClass_IconPath);
                form = GetUInt(store, PKEY_AudioEndpoint_FormFactor);
            }
            finally { Release(store); }
        }
        name ??= desc is not null && iface is not null ? $"{desc} ({iface})" : desc ?? iface ?? id;
        return new AudioDevice
        {
            Id = id,
            Flow = flow,
            Name = name,
            State = state,
            IconPath = icon,
            FormFactor = form is { } f && f <= (uint)FormFactor.Unknown ? (FormFactor)f : FormFactor.Unknown,
        };
    }

    private void RefreshDefaults(bool raise)
    {
        if (_enumerator is null) return;
        var changed = false;
        foreach (var flow in new[] { AudioFlow.Playback, AudioFlow.Recording })
        {
            string? id = null;
            if (_enumerator.GetDefaultAudioEndpoint((int)flow, ERole.Multimedia, out var dev) == S_OK)
            {
                dev.GetId(out id);
                Release(dev);
            }
            if (!Same(_defaults[flow], id)) { _defaults[flow] = id; changed = true; }
        }
        if (raise && changed) DefaultChanged?.Invoke();
    }

    /// <summary>Abre el dispositivo COM (hay que liberarlo con CoreAudio.Release).</summary>
    internal IMMDevice? OpenDevice(string id) =>
        _enumerator is not null && _enumerator.GetDevice(id, out var d) == S_OK ? d : null;

    public AudioDevice? Find(string? id) => id is null ? null : Devices.FirstOrDefault(d => Same(d.Id, id));
    public string? DefaultId(AudioFlow flow) => _defaults[flow];
    public AudioDevice? Default(AudioFlow flow) => Find(_defaults[flow]);
    /// <summary>True si sigue el paso "Silencio". Se revalida: el silencio se puede quitar desde el panel o desde Windows.</summary>
    public bool IsMuteStepActive(AudioFlow flow)
    {
        ValidateMuteState(flow);
        return _muted[flow] is not null;
    }

    /// <summary>Alias si tiene, si no el nombre de Windows.</summary>
    public string DisplayName(AudioDevice d) =>
        _settings.Find(d.Id)?.Alias is { Length: > 0 } alias ? alias : d.Name;

    public bool InRotation(AudioFlow flow, string id) =>
        _settings.For(flow).Rotation.Contains(id, StringComparer.OrdinalIgnoreCase);

    private bool IsKnown(string id) => _settings.Find(id) is not null ||
        InRotation(AudioFlow.Playback, id) || InRotation(AudioFlow.Recording, id);

    /// <summary>Los que se muestran en la bandeja/flyout: los marcados, o si no hay ninguno, los conectados.</summary>
    public List<AudioDevice> QuickList(AudioFlow flow)
    {
        var rotation = _settings.For(flow).Rotation;
        var marked = rotation.Select(Find).OfType<AudioDevice>().Where(d => d.Flow == flow).ToList();
        return marked.Count > 0 ? marked : Devices.Where(d => d.Flow == flow && d.IsActive).ToList();
    }

    // ------------------------------------------------------------------ acciones

    /// <summary>Pasa al siguiente (+1) o anterior (-1) dispositivo marcado.</summary>
    public void Cycle(AudioFlow flow, int direction, AudioSwitchSource source = AudioSwitchSource.Hotkey)
    {
        if (_enumerator is null) { Failed?.Invoke(L.T("Audio no disponible")); return; }
        RefreshDefaults(raise: false);
        ValidateMuteState(flow);

        var fs = _settings.For(flow);
        if (fs.Rotation.Count == 0 && !fs.MuteStep)
        {
            Failed?.Invoke((flow == AudioFlow.Playback ? L.T("Elegí los dispositivos de salida en Prisma › Audio") : L.T("Elegí los dispositivos de entrada en Prisma › Audio")));
            return;
        }

        var cursor = _muted[flow] is not null ? AudioRotation.MuteStepId : _defaults[flow];
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var attempt = 0; attempt <= fs.Rotation.Count; attempt++)
        {
            var next = AudioRotation.Next(fs.Rotation, cursor, direction, id => !failed.Contains(id) && IsAvailable(id), fs.MuteStep);
            if (next is null) break;
            if (next == AudioRotation.MuteStepId ? EnterMuteStep(flow, source) : TrySwitch(flow, next, source)) return;
            failed.Add(next);
            cursor = next;
        }
        Failed?.Invoke(_settings.SkipDisconnected ? L.T("Ningún dispositivo marcado está conectado") : L.T("No se pudo cambiar el dispositivo"));
    }

    private bool IsAvailable(string id)
    {
        var d = Find(id);
        return _settings.SkipDisconnected ? d is { IsActive: true } : d is not null;
    }

    /// <summary>Cambia a un dispositivo concreto (atajo directo, bandeja, flyout, configuración).</summary>
    public bool SwitchTo(string id, AudioSwitchSource source)
    {
        if (_enumerator is null) return false;
        var device = Find(id);
        var flow = device?.Flow ?? _settings.Find(id)?.Flow ?? AudioFlow.Playback;
        ValidateMuteState(flow);
        if (TrySwitch(flow, id, source)) return true;
        Failed?.Invoke((device is null ? L.T("No se pudo cambiar a ese dispositivo") : L.F("No se pudo cambiar a {0}", DisplayName(device))));
        return false;
    }

    /// <summary>Activa el paso "Silencio" directamente (bandeja/flyout).</summary>
    public bool Mute(AudioFlow flow, AudioSwitchSource source)
    {
        ValidateMuteState(flow);
        return _muted[flow] is not null || EnterMuteStep(flow, source);
    }

    private bool TrySwitch(AudioFlow flow, string id, AudioSwitchSource source)
    {
        LeaveMuteStep(flow);
        if (!SetDefault(id))
        {
            Log.Warn($"Audio: Windows no aceptó {Find(id)?.Name ?? id} como predeterminado");
            return false;
        }
        _defaults[flow] = id;
        var device = Find(id) ?? new AudioDevice { Id = id, Flow = flow, Name = _settings.Find(id)?.Name ?? id };
        Log.Info($"Audio: {(flow == AudioFlow.Playback ? "salida" : "entrada")} → {device.Name}");
        Switched?.Invoke(new AudioSwitchInfo(flow, device, source));
        DefaultChanged?.Invoke();
        if (_settings.PlaySound) PlayConfirmation();
        return true;
    }

    private bool EnterMuteStep(AudioFlow flow, AudioSwitchSource source)
    {
        var current = _defaults[flow];
        if (current is null || !SetMute(current, true)) return false;
        SetMuted(flow, current);
        Log.Info($"Audio: paso Silencio ({(flow == AudioFlow.Playback ? "salida" : "entrada")})");
        Switched?.Invoke(new AudioSwitchInfo(flow, null, source));
        DefaultChanged?.Invoke();
        return true;
    }

    private void LeaveMuteStep(AudioFlow flow)
    {
        if (_muted[flow] is not { } id) return;
        SetMute(id, false);
        SetMuted(flow, null);
    }

    private void SetMuted(AudioFlow flow, string? id)
    {
        _muted[flow] = id;
        _settings.For(flow).MutedDevice = id;
    }

    /// <summary>Si el usuario desmuteó a mano o cambió el predeterminado desde Windows, ya no estamos en "Silencio".</summary>
    private void ValidateMuteState(AudioFlow flow)
    {
        if (_muted[flow] is not { } id) return;
        if (!Same(_defaults[flow], id) || GetMute(id) != true) SetMuted(flow, null);
    }

    private void AutoSwitch(Dictionary<string, AudioDevice> before, List<AudioDevice> now)
    {
        foreach (var d in now)
        {
            if (!d.IsActive || !InRotation(d.Flow, d.Id)) continue;
            if (before.TryGetValue(d.Id, out var old) && old.IsActive) continue;
            if (Same(_defaults[d.Flow], d.Id)) continue;
            Log.Info($"Audio: se conectó {d.Name}, cambio automático");
            TrySwitch(d.Flow, d.Id, AudioSwitchSource.AutoConnect);
        }
    }

    // ------------------------------------------------------------------ COM

    private bool SetDefault(string id)
    {
        IPolicyConfig? policy = null;
        try
        {
            policy = (IPolicyConfig)new PolicyConfigComObject();
            var hr = policy.SetDefaultEndpoint(id, ERole.Console);
            if (hr != S_OK) { Log.Warn($"SetDefaultEndpoint(Console) = 0x{hr:X8}"); return false; }
            policy.SetDefaultEndpoint(id, ERole.Multimedia);
            if (_settings.SwitchCommunications) policy.SetDefaultEndpoint(id, ERole.Communications);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Audio: SetDefaultEndpoint", ex);
            return false;
        }
        finally { Release(policy); }
    }

    private IAudioEndpointVolume? Volume(string id, out IMMDevice? dev)
    {
        dev = null;
        if (_enumerator is null || _enumerator.GetDevice(id, out var d) != S_OK) return null;
        dev = d;
        var iid = IID_IAudioEndpointVolume;
        return d.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) == S_OK ? obj as IAudioEndpointVolume : null;
    }

    private bool SetMute(string id, bool mute)
    {
        var vol = Volume(id, out var dev);
        try { return vol is not null && vol.SetMute(mute ? 1 : 0, IntPtr.Zero) is S_OK or 1 /* S_FALSE: ya estaba */; }
        catch (Exception ex) { Log.Error("Audio: SetMute", ex); return false; }
        finally { Release(vol); Release(dev); }
    }

    private bool? GetMute(string id)
    {
        var vol = Volume(id, out var dev);
        try { return vol is not null && vol.GetMute(out var m) == S_OK ? m != 0 : null; }
        catch { return null; }
        finally { Release(vol); Release(dev); }
    }

    // ------------------------------------------------------------------ sonido de confirmación

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);
    private const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_FILENAME = 0x20000;

    private static void PlayConfirmation()
    {
        var media = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
        var file = new[] { "Windows Notify System Generic.wav", "Windows Ding.wav", "ding.wav" }
            .Select(f => Path.Combine(media, f)).FirstOrDefault(File.Exists);
        if (file is null) return;
        // Pequeña espera: el motor de audio tarda unos ms en mover el stream al nuevo predeterminado.
        _ = Task.Delay(150).ContinueWith(_ => PlaySound(file, IntPtr.Zero, SND_ASYNC | SND_FILENAME | SND_NODEFAULT));
    }

    // ------------------------------------------------------------------ avisos de Windows

    private void OnSystemChange(bool defaultsOnly) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (defaultsOnly)
        {
            RefreshDefaults(raise: true);
            return;
        }
        _refreshDebounce.Stop();
        _refreshDebounce.Start();
    });

    /// <summary>Recibe los avisos de Core Audio (en un hilo del sistema) y los pasa al de la UI.</summary>
    private sealed class NotificationClient(AudioService owner) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string id, uint newState) => owner.OnSystemChange(false);
        public void OnDeviceAdded(string id) => owner.OnSystemChange(false);
        public void OnDeviceRemoved(string id) => owner.OnSystemChange(false);
        public void OnDefaultDeviceChanged(int flow, ERole role, string? defaultId)
        {
            if (role == ERole.Multimedia) owner.OnSystemChange(true);
        }
        public void OnPropertyValueChanged(string id, PROPERTYKEY key)
        {
            // Solo interesa si cambió el nombre (renombrado desde el panel de sonido).
            if (key.fmtid == PKEY_Device_FriendlyName.fmtid && key.pid == PKEY_Device_FriendlyName.pid) owner.OnSystemChange(false);
        }
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        _refreshDebounce.Stop();
        if (_enumerator is not null && _client is not null)
        {
            try { _enumerator.UnregisterEndpointNotificationCallback(_client); } catch { }
        }
        Release(_enumerator);
        _enumerator = null;
    }
}
