using Prisma.Core.Audio;

namespace Prisma.Core.Settings;

public enum OsdIconStyle
{
    /// <summary>Íconos Segoe Fluent según el tipo de dispositivo (consistente con Prisma).</summary>
    Fluent,
    /// <summary>El ícono que muestra el panel de sonido de Windows (como SoundSwitch).</summary>
    System,
}

public enum OsdPosition
{
    TopCenter,
    BottomCenter,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>Reemplazo de SoundSwitch: rotar el dispositivo predeterminado con atajos.</summary>
public sealed class AudioSettings
{
    public AudioFlowSettings Playback { get; set; } = new();
    public AudioFlowSettings Recording { get; set; } = new();

    /// <summary>Cambiar también el dispositivo de comunicaciones (no solo el predeterminado).</summary>
    public bool SwitchCommunications { get; set; } = true;
    /// <summary>Saltear en la rotación los dispositivos marcados que no están conectados.</summary>
    public bool SkipDisconnected { get; set; }
    /// <summary>Habilita los atajos de "anterior".</summary>
    public bool EnablePrevious { get; set; }
    /// <summary>Habilita los atajos directos por dispositivo.</summary>
    public bool EnableDirectHotkeys { get; set; }
    /// <summary>Al conectarse un dispositivo marcado, pasar automáticamente a ese.</summary>
    public bool AutoSwitchOnConnect { get; set; }
    /// <summary>Reproducir un sonido corto al cambiar.</summary>
    public bool PlaySound { get; set; }
    /// <summary>Dispositivos en el panel rápido y en el menú de la bandeja.</summary>
    public bool ShowInTray { get; set; } = true;
    /// <summary>Dispositivos actuales en el tooltip del ícono.</summary>
    public bool ShowInTooltip { get; set; } = true;

    public bool ShowNotification { get; set; } = true;
    /// <summary>Íconos de la notificación y de las listas de dispositivos.</summary>
    public OsdIconStyle IconStyle { get; set; } = OsdIconStyle.Fluent;
    public OsdPosition NotificationPosition { get; set; } = OsdPosition.TopCenter;
    public int NotificationMs { get; set; } = 1500;

    /// <summary>Mezclador por app (como EarTrumpet) en el panel rápido.</summary>
    public bool ShowMixer { get; set; } = true;
    public MixerAppsMode MixerApps { get; set; } = MixerAppsMode.All;
    /// <summary>Mostrar "Sonidos del sistema" y los procesos internos de Windows.</summary>
    public bool ShowSystemSounds { get; set; }
    /// <summary>Barrita que se mueve con el sonido de cada app.</summary>
    public bool ShowPeakMeters { get; set; } = true;
    /// <summary>Apps elegidas para el panel (claves de <see cref="AudioAppKey"/>), en orden.</summary>
    public List<string> PinnedApps { get; set; } = new();
    /// <summary>Apps que tuvieron audio alguna vez (para poder elegirlas aunque no estén abiertas).</summary>
    public List<KnownAudioApp> KnownApps { get; set; } = new();

    public KnownAudioApp? FindApp(string key) =>
        KnownApps.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Registra o actualiza una app conocida. Devuelve true si cambió algo.</summary>
    public bool Remember(string key, string name, string? path)
    {
        var app = FindApp(key);
        if (app is null)
        {
            KnownApps.Add(new KnownAudioApp { Key = key, Name = name, Path = path });
            return true;
        }
        if (app.Name == name && app.Path == path) return false;
        app.Name = name;
        app.Path = path;
        return true;
    }

    /// <summary>Datos por dispositivo (alias, atajo directo, último nombre conocido).</summary>
    public List<AudioDeviceEntry> Devices { get; set; } = new();

    public AudioFlowSettings For(AudioFlow flow) => flow == AudioFlow.Recording ? Recording : Playback;

    public AudioDeviceEntry? Find(string id) =>
        Devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));

    public AudioDeviceEntry GetOrAdd(string id, AudioFlow flow, string name)
    {
        var entry = Find(id);
        if (entry is null)
        {
            entry = new AudioDeviceEntry { Id = id, Flow = flow, Name = name };
            Devices.Add(entry);
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            entry.Name = name;
        }
        return entry;
    }

    /// <summary>Quita entradas que ya no aportan nada (sin alias, sin atajo y fuera de la rotación).</summary>
    public void Prune() =>
        Devices.RemoveAll(d => string.IsNullOrWhiteSpace(d.Alias) && string.IsNullOrWhiteSpace(d.Hotkey) &&
                               !For(d.Flow).Rotation.Contains(d.Id, StringComparer.OrdinalIgnoreCase));
}

public sealed class KnownAudioApp
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Ruta del ejecutable (para el ícono).</summary>
    public string? Path { get; set; }
}

public sealed class AudioFlowSettings
{
    public string? NextHotkey { get; set; }
    public string? PreviousHotkey { get; set; }
    /// <summary>Agregar el paso "Silencio" al final de la rotación.</summary>
    public bool MuteStep { get; set; }
    /// <summary>Dispositivo que Prisma dejó silenciado en el paso "Silencio", para retomarlo al volver a abrir.</summary>
    public string? MutedDevice { get; set; }
    /// <summary>Ids de los dispositivos marcados, en el orden de la rotación.</summary>
    public List<string> Rotation { get; set; } = new();
}

public sealed class AudioDeviceEntry
{
    public string Id { get; set; } = "";
    public AudioFlow Flow { get; set; }
    /// <summary>Último nombre conocido (para mostrarlo aunque Windows ya no lo liste).</summary>
    public string Name { get; set; } = "";
    public string? Alias { get; set; }
    public string? Hotkey { get; set; }
}
