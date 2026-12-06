using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Prisma.App.Interop;

namespace Prisma.App.UI.Controls;

/// <summary>Caja que graba un atajo: hacer clic y apretar la combinación. Supr/Retroceso lo borra.</summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey), typeof(string), typeof(HotkeyBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((HotkeyBox)d).Refresh()));

    public string? Hotkey { get => (string?)GetValue(HotkeyProperty); set => SetValue(HotkeyProperty, value); }

    public HotkeyBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        MinWidth = 150;
        TextAlignment = TextAlignment.Center;
        Cursor = Cursors.Hand;
        ToolTip = "Hacé clic y apretá la combinación. Supr para borrar.";
        Refresh();
    }

    private void Refresh() => Text = string.IsNullOrWhiteSpace(Hotkey) ? "Sin atajo" : Hotkey;

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        App.Services.Hotkeys.Clear(); // si no, la combinación ya registrada dispara su acción
        Text = "Apretá la combinación…";
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Refresh();
        App.Services.RegisterHotkeys();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.Delete or Key.Back && Keyboard.Modifiers == ModifierKeys.None)
        {
            Hotkey = null;
            Keyboard.ClearFocus();
            return;
        }
        if (key is Key.Escape) { Keyboard.ClearFocus(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var mods = Keyboard.Modifiers;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) mods |= ModifierKeys.Windows;
        var hk = new Hotkey(mods, key);
        if (!hk.IsValid) { Text = "Usá al menos un modificador (Ctrl, Alt, Shift, Win)"; return; }

        Hotkey = hk.ToString();
        Keyboard.ClearFocus();
    }
}
