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
            new { Label = L.T("Todo junto"), Value = Prisma.Core.Settings.FlyoutLayout.Combined },
            new { Label = L.T("Con pestañas"), Value = Prisma.Core.Settings.FlyoutLayout.Tabs },
        };
        LanguageCombo.ItemsSource = new[] { new { Label = L.T("Automático (Windows)"), Value = "" } }
            .Concat(L.Languages.Select(l => new { Label = l.NativeName, Value = l.Code })).ToList();
        LanguageCombo.SelectedValue = S.Settings.App.General.Language;
        _languageReady = true;
        DataContext = S.Settings.App;
        AboutText.Text = $"Prisma {AppEnvironment.AppVersion} · {AppEnvironment.WindowsDisplay}";
        ConflictCard.Visibility = S.Hotkeys.Conflicts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConflictText.Text = string.Join(", ", S.Hotkeys.Conflicts);
    }

    private bool _languageReady;

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_languageReady || LanguageCombo.SelectedValue is not string code) return;
        S.Settings.App.General.Language = code;
        S.Settings.Flush();
        var wanted = L.Resolve(code, System.Globalization.CultureInfo.CurrentUICulture.Name);
        RestartCard.Visibility = wanted == L.Current ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Restart_Click(object sender, RoutedEventArgs e) => App.Restart();

    private void Config_Click(object sender, RoutedEventArgs e) => ReportService.Open(AppEnvironment.DataDir);
    private void Data_Click(object sender, RoutedEventArgs e) => ReportService.Open(AppEnvironment.LocalDir);
    private void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
