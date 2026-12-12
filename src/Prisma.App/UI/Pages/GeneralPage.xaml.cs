using System.Windows;
using System.Windows.Controls;
using Prisma.App.Services;

namespace Prisma.App.UI.Pages;

public partial class GeneralPage : UserControl
{
    private static AppServices S => App.Services;

    public GeneralPage()
    {
        InitializeComponent();
        LayoutCombo.ItemsSource = new[]
        {
            new { Label = "Todo junto", Value = Prisma.Core.Settings.FlyoutLayout.Combined },
            new { Label = "Con pestañas", Value = Prisma.Core.Settings.FlyoutLayout.Tabs },
        };
        DataContext = S.Settings.App;
        AboutText.Text = $"Prisma {AppEnvironment.AppVersion} · {AppEnvironment.WindowsDisplay}";
        ConflictCard.Visibility = S.Hotkeys.Conflicts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConflictText.Text = string.Join(", ", S.Hotkeys.Conflicts);
    }

    private void Config_Click(object sender, RoutedEventArgs e) => ReportService.Open(AppEnvironment.DataDir);
    private void Data_Click(object sender, RoutedEventArgs e) => ReportService.Open(AppEnvironment.LocalDir);
    private void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
