using System.Windows;
using System.Windows.Controls;
using Prisma.App.Services;
using Prisma.Core.Settings;

namespace Prisma.App.UI.Pages;

public partial class BrightnessPage : UserControl
{
    private static AppServices S => App.Services;
    private static BrightnessSettings B => S.Settings.App.Brightness;

    public BrightnessPage()
    {
        InitializeComponent();
        DataContext = B;
        MonitorList.ItemsSource = S.Brightness.Monitors;
        Loaded += (_, _) => { S.Brightness.MonitorsChanged += UpdateHint; UpdateHint(); RefreshLists(); };
        Unloaded += (_, _) => S.Brightness.MonitorsChanged -= UpdateHint;
    }

    private void UpdateHint() =>
        DdcHint.Visibility = S.Brightness.Monitors.Any(m => !m.IsSupported) ? Visibility.Visible : Visibility.Collapsed;

    private void RefreshLists()
    {
        PresetList.ItemsSource = null;
        PresetList.ItemsSource = B.Presets;
        ScheduleList.ItemsSource = null;
        ScheduleList.ItemsSource = B.Schedule;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await S.Brightness.RefreshAsync();

    // ------------------------------------------------------------------ presets

    private void PresetSummary_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock { DataContext: BrightnessPreset p } tb) tb.Text = Summary(p);
    }

    private static string Summary(BrightnessPreset p)
    {
        if (p.PerMonitor.Count == 0) return p.Global is { } g ? $"Todos al {g}%" : "Vacío";
        var parts = S.Brightness.Monitors.Where(m => p.PerMonitor.ContainsKey(m.Id)).Select(m => $"{m.Name} {p.PerMonitor[m.Id]}%").ToList();
        var unknown = p.PerMonitor.Count - parts.Count;
        if (unknown > 0) parts.Add($"+{unknown} desconectado(s)");
        return string.Join(" · ", parts);
    }

    private void AddPreset_Click(object sender, RoutedEventArgs e)
    {
        var preset = new BrightnessPreset { Name = $"Nivel {B.Presets.Count + 1}" };
        S.Brightness.SaveCurrentInto(preset);
        B.Presets.Add(preset);
        RefreshLists();
    }

    private void ApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is BrightnessPreset p) S.Brightness.ApplyPreset(p);
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BrightnessPreset p) return;
        S.Brightness.SaveCurrentInto(p);
        S.Osd.ShowMessage("", $"«{p.Name}» guardado con el brillo actual");
        RefreshLists();
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BrightnessPreset p) return;
        B.Presets.Remove(p);
        RefreshLists();
    }

    // ------------------------------------------------------------------ programación

    private void PresetCombo_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox cb) return;
        var current = cb.SelectedValue;
        cb.ItemsSource = B.Presets.Select(p => p.Name).ToList();
        cb.SelectedValue = current;
    }

    private void AddSchedule_Click(object sender, RoutedEventArgs e)
    {
        B.Schedule.Add(new BrightnessScheduleEntry { Time = "12:00", Preset = B.Presets.FirstOrDefault()?.Name ?? "" });
        RefreshLists();
    }

    private void DeleteSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BrightnessScheduleEntry entry) return;
        B.Schedule.Remove(entry);
        RefreshLists();
    }
}
