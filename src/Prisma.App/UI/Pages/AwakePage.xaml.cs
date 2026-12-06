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
        DurationCombo.ItemsSource = new[]
        {
            new Duration("Indefinido", 0), new Duration("30 minutos", 30), new Duration("1 hora", 60),
            new Duration("2 horas", 120), new Duration("4 horas", 240), new Duration("8 horas", 480),
        };
        DataContext = S.Settings.App.Awake;
        Loaded += (_, _) => { S.Awake.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => S.Awake.Changed -= Refresh;
    }

    private void Refresh()
    {
        ActiveSwitch.IsChecked = S.Awake.IsActive;
        StatusText.Text = S.Awake.Describe();
    }

    private void Active_Click(object sender, RoutedEventArgs e)
    {
        S.Settings.Flush(); // por si cambió la duración o la pantalla
        if (ActiveSwitch.IsChecked == true) S.Awake.Start(S.Settings.App.Awake.DefaultMinutes);
        else S.Awake.Stop();
    }
}
