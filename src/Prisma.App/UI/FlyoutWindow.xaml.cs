using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Prisma.App.Audio;
using Prisma.App.Interop;
using Prisma.App.Services;
using Prisma.App.UI.Mixer;
using Prisma.Core.Audio;
using Prisma.Core.Brightness;
using Prisma.Core.Settings;

namespace Prisma.App.UI;

/// <summary>Panel rápido que se abre con clic izquierdo en el ícono de la bandeja.</summary>
public partial class FlyoutWindow : Window
{
    private static AppServices S => App.Services;
    private readonly MixerController _mixer;
    private DateTime _hiddenAt;
    private Native.RECT _work;
    private bool _taskbarAtTop;
    private bool _applyingLayout;
    private bool _menuOpen;

    public FlyoutWindow()
    {
        InitializeComponent();
        HistoryList.ItemsSource = S.ColorPicker.History;
        _mixer = new MixerController(S.Mixer, S.Audio, S.Settings.App.Audio);
        AudioSection.DataContext = _mixer;

        S.Brightness.StateChanged += () => { if (IsVisible) RefreshBrightness(); };
        S.Brightness.MonitorsChanged += () => { if (IsVisible) RefreshMonitors(); };
        S.Audio.DefaultChanged += () => { if (IsVisible) RefreshAudio(); }; // también avisa si cambió la lista

        Deactivated += (_, _) => HideFlyout();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) HideFlyout(); };
        PreviewMouseWheel += OnMouseWheel;
        SizeChanged += (_, _) => { if (IsVisible) Reposition(); }; // al desplegar secciones, mantener el panel pegado a la barra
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
        RefreshMonitors();
        RefreshBrightness(force: true);
        HistoryPanel.Visibility = S.ColorPicker.History.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        TaskbarTile.IsChecked = S.Taskbar.IsRunning;
        AwakeTile.IsChecked = S.Awake.IsActive;
        AwakeLabel.Text = S.Awake.IsActive ? L.T("Despierto") + " · " + S.Awake.Describe().ToLowerInvariant() : L.T("Mantener despierto");
        ColorTile.IsChecked = false;
        TextTile.IsChecked = false;

        RefreshAudio();

        var issue = S.Taskbar.IsRunning ? S.Taskbar.Tap.ActiveIssue : null;
        IssueBanner.Visibility = issue is null ? Visibility.Collapsed : Visibility.Visible;
        IssueText.Text = L.T("La barra no se está aplicando bien (posible cambio de Windows). Ver reporte.");
    }

    // ------------------------------------------------------------------ brillo

    /// <summary>Los monitores, menos los que se ocultaron en Prisma › Brillo.</summary>
    private void RefreshMonitors()
    {
        var hidden = S.Settings.App.Brightness.HiddenMonitors;
        MonitorList.ItemsSource = S.Brightness.Monitors.Where(m => !hidden.Contains(m.Id, StringComparer.OrdinalIgnoreCase)).ToList();
        NoMonitors.Visibility = S.Brightness.Monitors.Any(m => m.IsSupported) ? Visibility.Collapsed : Visibility.Visible;
    }

    private sealed record PresetChip(BrightnessPreset Preset, bool IsCurrent);

    /// <summary>Marca el nivel que coincide con el brillo actual y muestra el horario vigente y el próximo.</summary>
    /// <param name="force">Rearma los botones aunque no haya cambios (el clic ya alteró su estado marcado).</param>
    private void RefreshBrightness(bool force = false)
    {
        var b = S.Settings.App.Brightness;
        var current = S.Brightness.CurrentPreset();
        var chips = b.Presets.Select(p => new PresetChip(p, p == current)).ToList();
        if (force || PresetList.ItemsSource is not List<PresetChip> old || !old.SequenceEqual(chips)) PresetList.ItemsSource = chips;

        var now = DateTime.Now;
        var active = S.Brightness.ActiveSchedule(now);
        var next = b.ScheduleEnabled ? BrightnessSchedule.NextAfter(b.Schedule, now, b.GetLocation()) : null;
        var text = new List<string>();
        var tip = new List<string>();
        if (active is not null)
        {
            text.Add(ShortLabel(active.Entry));
            tip.Add(L.F("Horario vigente: {0}, desde las {1}{2}", ShortLabel(active.Entry), $"{active.At:HH:mm}", BrightnessSchedule.DayHint(active.At, now)));
        }
        if (next is not null)
        {
            // Dentro de las próximas 24 h la hora sola ya es clara.
            var day = next.At - now < TimeSpan.FromDays(1) ? "" : BrightnessSchedule.DayHint(next.At, now);
            text.Add(L.F("{0} a las {1}{2}", ShortLabel(next.Entry), $"{next.At:HH:mm}", day));
            tip.Add(L.F("Próximo: {0}, a las {1}{2}", ShortLabel(next.Entry), $"{next.At:HH:mm}", BrightnessSchedule.DayHint(next.At, now)));
        }
        ScheduleText.Text = string.Join(" · ", text);
        ScheduleText.ToolTip = string.Join("\n", tip);
        ScheduleText.Visibility = text.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string ShortLabel(BrightnessScheduleEntry e) =>
        e.Target == ScheduleTarget.Preset ? e.Preset
        : e.PerMonitor.Count == 0 && e.Global is { } g ? L.F("Brillo al {0}%", g)
        : L.T("Brillo propio");

    // ------------------------------------------------------------------ diseño (todo junto / pestañas)

    private bool AudioVisible => S.Settings.App.Audio is { } a && (a.ShowInTray || a.ShowMixer);

    private void ApplyLayout()
    {
        var tabs = S.Settings.App.General.FlyoutLayout == FlyoutLayout.Tabs;
        TabBar.Visibility = tabs ? Visibility.Visible : Visibility.Collapsed;
        TabAudio.Visibility = AudioVisible ? Visibility.Visible : Visibility.Collapsed;

        if (!tabs)
        {
            BrightnessSection.Visibility = ToolsSection.Visibility = Visibility.Visible;
            AudioSection.Visibility = Sep1.Visibility = AudioVisible ? Visibility.Visible : Visibility.Collapsed;
            Sep2.Visibility = Visibility.Visible;
            return;
        }

        var tab = S.Settings.App.General.FlyoutTab;
        if (tab == "audio" && !AudioVisible) tab = "brightness";
        _applyingLayout = true;
        (tab switch { "audio" => TabAudio, "tools" => TabTools, _ => TabBrightness }).IsChecked = true;
        _applyingLayout = false;
        ShowTab(tab);
    }

    private void ShowTab(string tab)
    {
        BrightnessSection.Visibility = tab == "brightness" ? Visibility.Visible : Visibility.Collapsed;
        AudioSection.Visibility = tab == "audio" ? Visibility.Visible : Visibility.Collapsed;
        ToolsSection.Visibility = tab == "tools" ? Visibility.Visible : Visibility.Collapsed;
        Sep1.Visibility = Sep2.Visibility = Visibility.Collapsed;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tab } || _applyingLayout || BrightnessSection is null) return;
        S.Settings.App.General.FlyoutTab = tab;
        ShowTab(tab);
    }

    // ------------------------------------------------------------------ audio

    private sealed record AudioChip(AudioFlow Flow, string? Id, string Label, string Glyph, bool IsCurrent, bool IsEnabled, string Tooltip);

    private void RefreshAudio()
    {
        var a = S.Settings.App.Audio;
        PlaybackChips.Visibility = RecordingChips.Visibility = a.ShowInTray ? Visibility.Visible : Visibility.Collapsed;
        MixerPanel.Visibility = InputMaster.Visibility = a.ShowMixer ? Visibility.Visible : Visibility.Collapsed;
        if (a.ShowInTray)
        {
            PlaybackChips.ItemsSource = Chips(AudioFlow.Playback);
            RecordingChips.ItemsSource = Chips(AudioFlow.Recording);
        }
        if (a.ShowMixer) _mixer.Refresh();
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
            chips.Add(new AudioChip(flow, null, flow == AudioFlow.Playback ? L.T("Silencio") : L.T("Silenciado"), AudioIcons.Glyph(null, flow), muted, true,
                L.T("Silenciar el dispositivo actual")));
        return chips;
    }

    private void AudioChip_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not AudioChip chip) return;
        if (chip.Id is null) S.Audio.Mute(chip.Flow, AudioSwitchSource.Flyout);
        else S.Audio.SwitchTo(chip.Id, AudioSwitchSource.Flyout);
        RefreshAudio(); // el predeterminado nuevo despliega sus apps
    }

    private void AppMute_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MixerRowBase row) row.IsMuted = !row.IsMuted;
    }

    private void DeviceMute_Click(object sender, RoutedEventArgs e) => AppMute_Click(sender, e);

    /// <summary>Menú ⋯ de una app: reproducir en otro dispositivo y fijar en el panel.</summary>
    private void AppMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: MixerAppRow row } button) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        var mixer = S.Mixer;

        if (row.App is { IsSystem: false } app && mixer.CanRoute)
        {
            var current = mixer.GetAppDevice(app);
            var playIn = new MenuItem { Header = L.T("Reproducir en") };
            var byDefault = new MenuItem { Header = L.T("Predeterminado"), IsCheckable = true, IsChecked = current is null };
            byDefault.Click += (_, _) => Route(app, null);
            playIn.Items.Add(byDefault);
            playIn.Items.Add(new Separator());
            foreach (var d in S.Audio.Devices.Where(d => d.Flow == AudioFlow.Playback && d.IsActive))
            {
                var id = d.Id;
                var item = new MenuItem
                {
                    Header = S.Audio.DisplayName(d),
                    IsCheckable = true,
                    IsChecked = string.Equals(current, id, StringComparison.OrdinalIgnoreCase),
                    Icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = AudioIcons.Glyph(d, AudioFlow.Playback), FontSize = 13 },
                };
                item.Click += (_, _) => Route(app, id);
                playIn.Items.Add(item);
            }
            menu.Items.Add(playIn);
            menu.Items.Add(new Separator());
        }

        var pinned = _mixer.IsPinned(row.Key);
        var full = !pinned && S.Settings.App.Audio.PinnedApps.Count >= MixerArrangement.MaxPinned;
        var pin = new MenuItem
        {
            Header = pinned ? L.T("Quitar del panel") : full ? L.F("Fijar en el panel (máximo {0})", MixerArrangement.MaxPinned) : L.T("Fijar en el panel"),
            IsEnabled = !full,
            ToolTip = S.Settings.App.Audio.MixerApps == MixerAppsMode.All
                ? L.T("Las apps fijadas se usan en el modo «Solo las elegidas» (Prisma › Audio).")
                : null,
        };
        ToolTipService.SetShowOnDisabled(pin, true);
        if (full) pin.ToolTip = L.T("Ya hay 5 apps elegidas. Quitá una para agregar otra.");
        pin.Click += (_, _) => _mixer.TogglePin(row.Key);
        menu.Items.Add(pin);

        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            if (!IsActive) Activate(); // si el clic fue fuera de todo, el panel debe poder cerrarse de nuevo al perder el foco
        };
        menu.IsOpen = true;
    }

    private void Route(MixerApp app, string? deviceId)
    {
        if (!S.Mixer.RouteApp(app, deviceId))
            S.Osd.ShowMessage("", L.F("No se pudo mover {0}", app.Name));
        _mixer.RefreshSoon();
    }

    // ------------------------------------------------------------------ mostrar / ocultar

    private void ShowAt(int anchorX, int anchorY)
    {
        Refresh();
        ApplyLayout();
        _ = S.Brightness.ReadAllAsync();

        var mi = Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.POINT { X = anchorX, Y = anchorY }, Native.MONITOR_DEFAULTTONEAREST));
        _work = mi.rcWork;
        _taskbarAtTop = _work.Top > mi.rcMonitor.Top;

        Opacity = 0;
        Scroller.MaxHeight = double.PositiveInfinity;
        Show();
        UpdateLayout();

        // Que nunca sea más alto que la pantalla: el contenido scrollea.
        var hwnd = new WindowInteropHelper(this).Handle;
        var scale = Native.GetDpiForWindow(hwnd) / 96.0;
        var chrome = ActualHeight - Scroller.ActualHeight;
        Scroller.MaxHeight = Math.Max(200, _work.Height / scale - chrome);
        UpdateLayout();

        var w = (int)(ActualWidth * scale);
        var x = Math.Clamp(anchorX - w / 2, _work.Left, _work.Right - w);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        Reposition();

        Native.SetForegroundWindow(hwnd);
        Activate();
        if (S.Settings.App.Audio.ShowMixer && AudioVisible) _mixer.Start();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(_taskbarAtTop ? -14 : 14, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    /// <summary>Pega el panel a la barra de tareas (abajo o arriba) según su alto actual.</summary>
    private void Reposition()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var scale = Native.GetDpiForWindow(hwnd) / 96.0;
        var h = (int)(ActualHeight * scale);
        Native.GetWindowRect(hwnd, out var r);
        var y = _taskbarAtTop ? _work.Top : _work.Bottom - h;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, r.Left, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    public void HideFlyout()
    {
        if (!IsVisible) return;
        // Si el menú ⋯ está abierto, el panel pierde el foco pero no hay que cerrarlo.
        if (_menuOpen) return;
        _hiddenAt = DateTime.UtcNow;
        _mixer.Stop();
        S.Settings.Flush();
        Hide();
    }

    // ------------------------------------------------------------------ acciones

    private void Settings_Click(object sender, RoutedEventArgs e) { HideFlyout(); S.ShowSettings(); }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        S.Audio.Refresh();
        await S.Brightness.RefreshAsync();
        Refresh();
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not PresetChip chip) return;
        S.Brightness.ApplyPreset(chip.Preset);
        RefreshBrightness(force: true);
    }

    private void Color_Click(object sender, RoutedEventArgs e) { HideFlyout(); _ = S.ColorPicker.PickAsync(); }
    private void Text_Click(object sender, RoutedEventArgs e) { HideFlyout(); _ = S.TextExtractor.ExtractAsync(); }

    private void Taskbar_Click(object sender, RoutedEventArgs e)
    {
        S.Taskbar.SetEnabled(TaskbarTile.IsChecked == true);
        Refresh();
    }

    /// <summary>
    /// La rueda sobre un slider (brillo o volumen) lo mueve un 2 % por paso, en vez de desplazar el panel.
    /// </summary>
    private static void OnMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        DependencyObject? node = e.OriginalSource as DependencyObject;
        while (node is not null and not Slider)
            node = node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        if (node is not Slider { IsEnabled: true } slider) return;
        var step = (slider.Maximum - slider.Minimum) / 50 * Math.Sign(e.Delta);
        slider.Value = Math.Clamp(slider.Value + step, slider.Minimum, slider.Maximum);
        e.Handled = true;
    }

    private void Awake_Click(object sender, RoutedEventArgs e)
    {
        S.Awake.Toggle();
        Refresh();
    }

    /// <summary>Clic derecho en «Mantener despierto»: elegir la duración (o apagarlo) sin ir a la configuración.</summary>
    private void Awake_RightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = AwakeTile, Placement = PlacementMode.Bottom };
        foreach (var (label, minutes) in Prisma.App.Tools.AwakeService.Durations)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => { S.Awake.Start(minutes); Refresh(); };
            menu.Items.Add(item);
        }
        if (S.Awake.IsActive)
        {
            menu.Items.Add(new Separator());
            var off = new MenuItem { Header = L.T("Apagar") };
            off.Click += (_, _) => { S.Awake.Stop(); Refresh(); };
            menu.Items.Add(off);
        }
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            if (!IsActive) Activate();
        };
        menu.IsOpen = true;
    }

    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is string hex)
        {
            if (!S.ColorPicker.Copy(hex))
            {
                S.Osd.ShowMessage("\uE7BA", Tools.ClipboardHelper.FailedMessage);
                return;
            }
            S.Osd.ShowMessage("", L.F("{0} copiado", S.ColorPicker.Format(hex)), new System.Windows.Media.BrushConverter().ConvertFromString(hex) as System.Windows.Media.Brush);
        }
    }

    private void Issue_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        HideFlyout();
        S.ShowSettings("diagnostics");
    }
}
