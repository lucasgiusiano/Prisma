using System.Windows.Input;
using Prisma.Core.Diagnostics;

namespace Prisma.App.Interop;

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
        Key.OemPlus => "+",
        Key.OemMinus => "-",
        _ => key.ToString(),
    };

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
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

    /// <summary>Atajos que no se pudieron registrar (otro programa ya los usa).</summary>
    public List<string> Conflicts { get; } = new();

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
        Conflicts.Clear();
    }

    public bool Register(string name, string? text, Action action)
    {
        if (!Hotkey.TryParse(text, out var hk)) return false;

        uint mods = Native.MOD_NOREPEAT;
        if (hk.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= Native.MOD_ALT;
        if (hk.Modifiers.HasFlag(ModifierKeys.Control)) mods |= Native.MOD_CONTROL;
        if (hk.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= Native.MOD_SHIFT;
        if (hk.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= Native.MOD_WIN;
        var vk = (uint)KeyInterop.VirtualKeyFromKey(hk.Key);

        var id = _nextId++;
        if (!Native.RegisterHotKey(_host.Handle, id, mods, vk))
        {
            Log.Warn($"No se pudo registrar el atajo {hk} ({name}); probablemente lo usa otra app.");
            Conflicts.Add($"{hk} ({name})");
            return false;
        }
        _actions[id] = (name, action);
        Log.Debug($"Atajo {hk} → {name}");
        return true;
    }

    public void Dispose() => Clear();
}
