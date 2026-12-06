using System.Windows.Input;
using Prisma.Core.Diagnostics;

namespace Prisma.App.Interop;

public enum HotkeyIssueLevel { None, Warning, Error }

public sealed record HotkeyIssue(HotkeyIssueLevel Level, string Short, string Detail)
{
    public static readonly HotkeyIssue None = new(HotkeyIssueLevel.None, "", "");
}

public readonly record struct Hotkey(ModifierKeys Modifiers, Key Key)
{
    public bool IsValid => Key != Key.None && Modifiers != ModifierKeys.None;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(KeyName(Key));
        return string.Join("+", parts);
    }

    public static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        Key.PageUp => "PageUp",
        Key.Next => "PageDown",
        Key.OemPlus => "Plus",
        Key.OemMinus => "Minus",
        _ => key.ToString(),
    };

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.EndsWith("++")) text = text[..^1] + "Plus"; // formato viejo: "Ctrl++"
        var mods = ModifierKeys.None;
        var key = Key.None;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "win": mods |= ModifierKeys.Windows; break;
                case "ctrl" or "control": mods |= ModifierKeys.Control; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "pagedown": key = Key.PageDown; break;
                case "plus": key = Key.OemPlus; break;
                case "minus" or "-": key = Key.OemMinus; break;
                default:
                    if (raw.Length == 1 && char.IsDigit(raw[0])) key = Key.D0 + (raw[0] - '0');
                    else if (!Enum.TryParse(raw, true, out key)) return false;
                    break;
            }
        }
        hotkey = new Hotkey(mods, key);
        return hotkey.IsValid;
    }
}

/// <summary>Registra atajos globales (RegisterHotKey) sobre la ventana host.</summary>
public sealed class HotkeyManager : IDisposable
{
    private readonly HostWindow _host;
    private readonly Dictionary<int, (string Name, Action Action)> _actions = new();
    private int _nextId = 0x100;

    // Funciones de Prisma que pidieron cada combinación (la primera es la que quedó registrada).
    private readonly Dictionary<Hotkey, List<string>> _owners = new();
    // Combinaciones que RegisterHotKey rechazó: las tiene otra app o Windows.
    private readonly HashSet<Hotkey> _taken = new();
    private const int ProbeId = 0xBFFE;

    /// <summary>Atajos que no se pudieron registrar (otro programa ya los usa, o están repetidos).</summary>
    public List<string> Conflicts { get; } = new();

    /// <summary>Se dispara después de volver a registrar todos los atajos.</summary>
    public event Action? Changed;

    public HotkeyManager(HostWindow host)
    {
        _host = host;
        _host.HotkeyPressed += id =>
        {
            if (_actions.TryGetValue(id, out var a))
            {
                try { a.Action(); }
                catch (Exception ex) { Log.Error($"Hotkey {a.Name}", ex); }
            }
        };
    }

    public void Clear()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_host.Handle, id);
        _actions.Clear();
        _owners.Clear();
        _taken.Clear();
        Conflicts.Clear();
    }

    public void NotifyChanged() => Changed?.Invoke();

    public bool Register(string name, string? text, Action action)
    {
        if (!Hotkey.TryParse(text, out var hk)) return false;

        if (_owners.TryGetValue(hk, out var owners))
        {
            owners.Add(name);
            Log.Warn($"El atajo {hk} está repetido: {string.Join(", ", owners)}");
            Conflicts.Add($"{hk} (repetido: {owners[0]} y {name})");
            return false;
        }
        _owners[hk] = new List<string> { name };

        var (mods, vk) = ToNative(hk);
        var id = _nextId++;
        if (!Native.RegisterHotKey(_host.Handle, id, mods, vk))
        {
            Log.Warn($"No se pudo registrar el atajo {hk} ({name}); probablemente lo usa otra app.");
            _taken.Add(hk);
            Conflicts.Add($"{hk} ({name})");
            return false;
        }
        _actions[id] = (name, action);
        Log.Debug($"Atajo {hk} → {name}");
        return true;
    }

    private static (uint Mods, uint Vk) ToNative(Hotkey hk)
    {
        uint mods = Native.MOD_NOREPEAT;
        if (hk.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= Native.MOD_ALT;
        if (hk.Modifiers.HasFlag(ModifierKeys.Control)) mods |= Native.MOD_CONTROL;
        if (hk.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= Native.MOD_SHIFT;
        if (hk.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= Native.MOD_WIN;
        return (mods, (uint)KeyInterop.VirtualKeyFromKey(hk.Key));
    }

    /// <summary>¿Se puede registrar ahora? Lo registra y lo suelta enseguida.</summary>
    private bool Probe(Hotkey hk)
    {
        var (mods, vk) = ToNative(hk);
        if (!Native.RegisterHotKey(_host.Handle, ProbeId, mods, vk)) return false;
        Native.UnregisterHotKey(_host.Handle, ProbeId);
        return true;
    }

    /// <summary>Busca conflictos de un atajo: con otra app, con Windows, con apps comunes o dentro de Prisma.</summary>
    public HotkeyIssue Check(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return HotkeyIssue.None;
        if (!Hotkey.TryParse(text, out var hk))
            return new(HotkeyIssueLevel.Error, "Combinación no válida", $"«{text}» no es un atajo válido. Volvé a grabarlo.");

        var known = KnownShortcuts.Find(hk);

        if (_owners.TryGetValue(hk, out var owners) && owners.Count > 1)
            return new(HotkeyIssueLevel.Error, "Repetido en Prisma",
                $"{hk} está asignado a {string.Join(" y ", owners.Select(o => $"«{o}»"))}. Solo funciona para «{owners[0]}».");

        var registeredByUs = _owners.ContainsKey(hk) && !_taken.Contains(hk);
        if (!registeredByUs && (_taken.Contains(hk) || !Probe(hk)))
            return known is { IsWindows: true }
                ? new(HotkeyIssueLevel.Error, $"Lo usa Windows: {known.Action}",
                      $"Windows ya tiene {hk} para «{known.Action}», así que Prisma no lo puede usar. Elegí otra combinación.")
                : new(HotkeyIssueLevel.Error, "Lo usa otra app",
                      $"Otro programa ya registró {hk} (¿PowerToys, Twinkle Tray, un launcher?). Cerralo o elegí otra combinación.");

        if (known is null) return HotkeyIssue.None;
        return known.IsWindows
            ? new(HotkeyIssueLevel.Warning, $"Atajo de Windows: {known.Action}",
                  $"Windows usa {hk} para «{known.Action}». Con Prisma usándolo, puede que deje de andar en Windows o que no llegue a Prisma.")
            : new(HotkeyIssueLevel.Warning, $"Pisa «{known.Action}» en apps",
                  $"Muchas apps usan {hk} para «{known.Action}». Mientras Prisma lo tenga, esas apps no lo van a recibir.");
    }

    public void Dispose() => Clear();
}
