using System.Windows;
using System.Windows.Controls;
using Prisma.App.Services;

namespace Prisma.App.UI.Pages;

public partial class AwakePage : UserControl
{
    private static AppServices S => App.Services;
    private sealed record Duration(string Label, int Minutes);

    public AwakePage()
    {
        InitializeComponent();
        DurationCombo.ItemsSource = Prisma.App.Tools.AwakeService.Durations.Select(d => new Duration(d.Label, d.Minutes)).ToList();
        DataContext = S.Settings.App.Awake;
        Loaded += (_, _) => { S.Awake.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => S.Awake.Changed -= Refresh;
    }

    private void Refresh()
    {
        ActiveSwitch.IsChecked = S.Awake.IsActive;
        StatusText.Text = S.Awake.Describe();
    }

    // Con una sesión activa, el cambio se aplica en el momento (antes recién en la próxima).
    private void KeepDisplay_Click(object sender, RoutedEventArgs e) => S.Awake.ApplyExecutionState();

    private void Active_Click(object sender, RoutedEventArgs e)
    {
        S.Settings.Flush(); // por si cambió la duración o la pantalla
        if (ActiveSwitch.IsChecked == true) S.Awake.Start(S.Settings.App.Awake.DefaultMinutes);
        else S.Awake.Stop();
    }
}
