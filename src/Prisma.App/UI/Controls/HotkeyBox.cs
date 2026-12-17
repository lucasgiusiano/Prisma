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

    public static readonly DependencyProperty IssueLevelProperty = DependencyProperty.Register(
        nameof(IssueLevel), typeof(HotkeyIssueLevel), typeof(HotkeyBox), new PropertyMetadata(HotkeyIssueLevel.None));
    public static readonly DependencyProperty IssueTextProperty = DependencyProperty.Register(
        nameof(IssueText), typeof(string), typeof(HotkeyBox), new PropertyMetadata(null));

    /// <summary>Gravedad del conflicto del atajo actual (el template colorea según esto).</summary>
    public HotkeyIssueLevel IssueLevel { get => (HotkeyIssueLevel)GetValue(IssueLevelProperty); private set => SetValue(IssueLevelProperty, value); }
    /// <summary>Aviso corto que se muestra debajo de la caja.</summary>
    public string? IssueText { get => (string?)GetValue(IssueTextProperty); private set => SetValue(IssueTextProperty, value); }

    private static string Hint => L.T("Hacé clic y apretá la combinación. Supr para borrar.");

    public HotkeyBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        MinWidth = 150;
        TextAlignment = TextAlignment.Center;
        Cursor = Cursors.Hand;
        ToolTip = Hint;
        Loaded += (_, _) => { if (App.Services is { } s) s.Hotkeys.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => { if (App.Services is { } s) s.Hotkeys.Changed -= Refresh; };
        Refresh();
    }

    private void Refresh()
    {
        Text = string.IsNullOrWhiteSpace(Hotkey) ? L.T("Sin atajo") : Hotkey;
        if (IsKeyboardFocused) return; // grabando: se evalúa al terminar

        var issue = App.Services?.Hotkeys.Check(Hotkey) ?? HotkeyIssue.None;
        IssueLevel = issue.Level;
        IssueText = issue.Level == HotkeyIssueLevel.None ? null : issue.Short;
        ToolTip = issue.Level == HotkeyIssueLevel.None ? Hint : issue.Detail + "\n\n" + Hint;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        App.Services.Hotkeys.Clear(); // si no, la combinación ya registrada dispara su acción
        Text = L.T("Apretá la combinación…");
        IssueLevel = HotkeyIssueLevel.None;
        IssueText = null;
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
        if (!hk.IsValid) { Text = L.T("Usá al menos un modificador (Ctrl, Alt, Shift, Win)"); return; }

        Hotkey = hk.ToString();
        Keyboard.ClearFocus();
    }
}
