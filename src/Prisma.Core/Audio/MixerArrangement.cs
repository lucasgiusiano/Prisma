namespace Prisma.Core.Audio;

public enum MixerAppsMode
{
    /// <summary>Todas las apps con audio en el dispositivo predeterminado.</summary>
    All,
    /// <summary>Solo las elegidas (hasta <see cref="MixerArrangement.MaxPinned"/>); el resto va a "Otras apps".</summary>
    Pinned,
}

/// <summary>Una fila principal del mezclador: una app con audio, o una elegida que no está sonando.</summary>
public sealed record MixerSlot<T>(string Key, T? App) where T : class
{
    public bool IsPlaying => App is not null;
}

/// <summary>Cómo se ordenan las apps en el panel (puro, testeable).</summary>
public static class MixerArrangement
{
    public const int MaxPinned = 5;

    /// <summary>
    /// Arma la lista principal y la de "Otras apps". En modo Todas, todo va a la principal (en el orden recibido)
    /// y no hay "Otras". En modo Elegidas, la principal son las elegidas en su orden (con App = null si no tienen
    /// audio ahora) y el resto de las que suenan va a "Otras".
    /// </summary>
    public static (List<MixerSlot<T>> Main, List<T> Others) Arrange<T>(
        IReadOnlyList<T> apps, Func<T, string> keyOf, MixerAppsMode mode, IReadOnlyList<string> pinned) where T : class
    {
        if (mode == MixerAppsMode.All)
            return (apps.Select(a => new MixerSlot<T>(keyOf(a), a)).ToList(), new List<T>());

        var byKey = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in apps) byKey.TryAdd(keyOf(a), a);

        var pins = pinned.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxPinned).ToList();
        var main = pins.Select(k => new MixerSlot<T>(k, byKey.GetValueOrDefault(k))).ToList();
        var pinSet = new HashSet<string>(pins, StringComparer.OrdinalIgnoreCase);
        var others = apps.Where(a => !pinSet.Contains(keyOf(a))).ToList();
        return (main, others);
    }

    /// <summary>Agrega una app a las elegidas. False si ya hay <see cref="MaxPinned"/>.</summary>
    public static bool TryPin(List<string> pinned, string key)
    {
        if (pinned.Contains(key, StringComparer.OrdinalIgnoreCase)) return true;
        if (pinned.Count >= MaxPinned) return false;
        pinned.Add(key);
        return true;
    }

    public static void Unpin(List<string> pinned, string key) =>
        pinned.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));

    public static bool IsPinned(IEnumerable<string> pinned, string key) =>
        pinned.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Mueve una elegida una posición (delta -1 o +1).</summary>
    public static void Move(List<string> pinned, string key, int delta)
    {
        var i = pinned.FindIndex(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        var j = i + delta;
        if (i < 0 || j < 0 || j >= pinned.Count) return;
        (pinned[i], pinned[j]) = (pinned[j], pinned[i]);
    }
}

/// <summary>Identidad estable de una app para el mezclador (no cambia al actualizarla ni al reabrirla).</summary>
public static class AudioAppKey
{
    public const string SystemSounds = "system";

    /// <summary>
    /// Apps de la Store: "pkg:" + familia del paquete (la carpeta de WindowsApps trae la versión, que cambia).
    /// El resto: el nombre del ejecutable, porque muchas apps se instalan en carpetas con versión (Discord\app-1.0.x).
    /// </summary>
    public static string FromPath(string path)
    {
        var parts = path.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var apps = Array.FindIndex(parts, p => p.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase));
        if (apps >= 0 && apps + 1 < parts.Length - 1)
        {
            // Nombre_Versión_Arquitectura_Recurso_IdEditor → Nombre_IdEditor
            var pkg = parts[apps + 1].Split('_');
            if (pkg.Length >= 2) return $"pkg:{pkg[0]}_{pkg[^1]}".ToLowerInvariant();
        }
        return Path.GetFileName(path).ToLowerInvariant();
    }
}
