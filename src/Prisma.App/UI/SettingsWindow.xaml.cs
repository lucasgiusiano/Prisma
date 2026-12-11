using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Prisma.App.Interop;
using Prisma.App.Services;
using Prisma.App.UI.Pages;

namespace Prisma.App.UI;

public partial class SettingsWindow : Window
{
    private static AppServices S => App.Services;
    private readonly Dictionary<string, Func<UserControl>> _pages = new()
    {
        ["home"] = () => new HomePage(),
        ["taskbar"] = () => new TaskbarPage(),
        ["brightness"] = () => new BrightnessPage(),
        ["audio"] = () => new AudioPage(),
        ["colorpicker"] = () => new ColorPickerPage(),
        ["text"] = () => new TextExtractorPage(),
        ["awake"] = () => new AwakePage(),
        ["diagnostics"] = () => new DiagnosticsPage(),
        ["general"] = () => new GeneralPage(),
    };

    public SettingsWindow()
    {
        InitializeComponent();
        VersionText.Text = $"v{AppEnvironment.AppVersion}";
        FooterText.Text = AppEnvironment.WindowsDisplay;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
            Native.SetWindowAttribute(hwnd, 35 /* DWMWA_CAPTION_COLOR */, 0x001B1919);
        };

        S.Settings.BeginEditing();
        Closed += (_, _) => S.Settings.EndEditing();
        Activated += (_, _) => UpdateBadge();
        Action<Prisma.Core.Diagnostics.Report, bool> onReport = (_, _) => Dispatcher.BeginInvoke(UpdateBadge);
        S.Reports.ReportCreated += onReport;
        Closed += (_, _) => S.Reports.ReportCreated -= onReport;

        Navigate("home");
        UpdateBadge();
    }

    public void Navigate(string key)
    {
        var item = Nav.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == key);
        if (item is not null) Nav.SelectedItem = item;
    }

    private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is not ListBoxItem { Tag: string key } || !_pages.TryGetValue(key, out var factory)) return;
        S.Settings.Flush();

        var page = factory();
        page.Opacity = 0;
        page.RenderTransform = new System.Windows.Media.TranslateTransform(0, 10);
        PageHost.Content = page;
        Scroller.ScrollToTop();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        page.RenderTransform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    private void UpdateBadge() =>
        DiagBadge.Visibility = S.Taskbar.Tap.ActiveIssue is not null ? Visibility.Visible : Visibility.Collapsed;
}
