using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Prisma.App.Audio;
using Prisma.App.Interop;
using Prisma.App.Services;
using Prisma.Core.Audio;
using Prisma.Core.Settings;

namespace Prisma.App.UI;

/// <summary>Panel rápido que se abre con clic izquierdo en el ícono de la bandeja.</summary>
public partial class FlyoutWindow : Window
{
    private static AppServices S => App.Services;
    private DateTime _hiddenAt;

    public FlyoutWindow()
    {
        InitializeComponent();
        MonitorList.ItemsSource = S.Brightness.Monitors;
        HistoryList.ItemsSource = S.ColorPicker.History;

        Deactivated += (_, _) => HideFlyout();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) HideFlyout(); };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(Native.GetExStyle(hwnd) | Native.WS_EX_TOOLWINDOW));
        };
    }

    public void Toggle(int anchorX, int anchorY)
    {
        if (IsVisible) { HideFlyout(); return; }
        // El clic en el ícono primero desactiva el flyout (lo oculta) y después llega acá: no reabrir.
        if ((DateTime.UtcNow - _hiddenAt).TotalMilliseconds < 350) return;
        ShowAt(anchorX, anchorY);
    }

    private void Refresh()
    {
        NoMonitors.Visibility = S.Brightness.Monitors.Any(m => m.IsSupported) ? Visibility.Collapsed : Visibility.Visible;
        PresetList.ItemsSource = null;
        PresetList.ItemsSource = S.Settings.App.Brightness.Presets;
        HistoryPanel.Visibility = S.ColorPicker.History.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        TaskbarTile.IsChecked = S.Taskbar.IsRunning;
        AwakeTile.IsChecked = S.Awake.IsActive;
        AwakeLabel.Text = S.Awake.IsActive ? "Despierto · " + S.Awake.Describe().ToLowerInvariant() : "Mantener despierto";
        ColorTile.IsChecked = false;
        TextTile.IsChecked = false;

        RefreshAudio();

        var issue = S.Taskbar.IsRunning ? S.Taskbar.Tap.ActiveIssue : null;
        IssueBanner.Visibility = issue is null ? Visibility.Collapsed : Visibility.Visible;
        IssueText.Text = "La barra no se está aplicando bien (posible cambio de Windows). Ver reporte.";
    }

    // ------------------------------------------------------------------ audio

    private sealed record AudioChip(AudioFlow Flow, string? Id, string Label, string Glyph, bool IsCurrent, bool IsEnabled, string Tooltip);

    private void RefreshAudio()
    {
        var a = S.Settings.App.Audio;
        AudioPanel.Visibility = a.ShowInTray ? Visibility.Visible : Visibility.Collapsed;
        if (!a.ShowInTray) return;
        PlaybackChips.ItemsSource = Chips(AudioFlow.Playback);
        RecordingChips.ItemsSource = Chips(AudioFlow.Recording);
    }

    private static List<AudioChip> Chips(AudioFlow flow)
    {
        var a = S.Settings.App.Audio;
        var muted = S.Audio.IsMuteStepActive(flow);
        var current = S.Audio.DefaultId(flow);
        var chips = S.Audio.QuickList(flow).Select(d => new AudioChip(flow, d.Id, S.Audio.DisplayName(d), AudioIcons.Glyph(d, flow),
            !muted && string.Equals(d.Id, current, StringComparison.OrdinalIgnoreCase),
            d.IsActive || !a.SkipDisconnected,
            d.IsActive ? d.Name : $"{d.Name} ({d.StateLabel.ToLowerInvariant()})")).ToList();
        if (a.For(flow).MuteStep)
            chips.Add(new AudioChip(flow, null, flow == AudioFlow.Playback ? "Silencio" : "Silenciado", AudioIcons.Glyph(null, flow), muted, true,
                "Silenciar el dispositivo actual"));
        return chips;
    }

    private void AudioChip_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not AudioChip chip) return;
        if (chip.Id is null) S.Audio.Mute(chip.Flow, AudioSwitchSource.Flyout);
        else S.Audio.SwitchTo(chip.Id, AudioSwitchSource.Flyout);
        RefreshAudio();
    }

    private void ShowAt(int anchorX, int anchorY)
    {
        Refresh();
        _ = S.Brightness.ReadAllAsync();

        Opacity = 0;
        Show();
        UpdateLayout();

        var hwnd = new WindowInteropHelper(this).Handle;
        var scale = Native.GetDpiForWindow(hwnd) / 96.0;
        var w = (int)(ActualWidth * scale);
        var h = (int)(ActualHeight * scale);

        var mi = Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.POINT { X = anchorX, Y = anchorY }, Native.MONITOR_DEFAULTTONEAREST));
        var work = mi.rcWork;
        var taskbarAtTop = work.Top > mi.rcMonitor.Top;
        var x = Math.Clamp(anchorX - w / 2, work.Left, work.Right - w);
        var y = taskbarAtTop ? work.Top : work.Bottom - h;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);

        Native.SetForegroundWindow(hwnd);
        Activate();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(taskbarAtTop ? -14 : 14, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    private void HideFlyout()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.UtcNow;
        S.Settings.Flush();
        Hide();
    }

    // ------------------------------------------------------------------ acciones

    private void Settings_Click(object sender, RoutedEventArgs e) { HideFlyout(); S.ShowSettings(); }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await S.Brightness.RefreshAsync();
        Refresh();
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is BrightnessPreset p) S.Brightness.ApplyPreset(p);
    }

    private void Color_Click(object sender, RoutedEventArgs e) { HideFlyout(); _ = S.ColorPicker.PickAsync(); }
    private void Text_Click(object sender, RoutedEventArgs e) { HideFlyout(); _ = S.TextExtractor.ExtractAsync(); }

    private void Taskbar_Click(object sender, RoutedEventArgs e)
    {
        S.Taskbar.SetEnabled(TaskbarTile.IsChecked == true);
        Refresh();
    }

    private void Awake_Click(object sender, RoutedEventArgs e)
    {
        S.Awake.Toggle();
        Refresh();
    }

    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is string hex)
        {
            S.ColorPicker.Copy(hex);
            S.Osd.ShowMessage("", $"{S.ColorPicker.Format(hex)} copiado", new System.Windows.Media.BrushConverter().ConvertFromString(hex) as System.Windows.Media.Brush);
        }
    }

    private void Issue_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        HideFlyout();
        S.ShowSettings("diagnostics");
    }
}
