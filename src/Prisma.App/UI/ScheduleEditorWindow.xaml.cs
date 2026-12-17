using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Prisma.App.Services;
using Prisma.Core.Brightness;
using Prisma.Core.Settings;

namespace Prisma.App.UI;

/// <summary>Crear o editar un horario de brillo: hora, días y qué aplicar (un nivel o un brillo propio).</summary>
public partial class ScheduleEditorWindow : Window
{
    private static AppServices S => App.Services;
    private static BrightnessSettings B => S.Settings.App.Brightness;

    // De lunes a domingo, como en un calendario de acá.
    private static readonly (DayOfWeek Day, string Label, string Name)[] Week =
    [
        (DayOfWeek.Monday, "L", "Lunes"), (DayOfWeek.Tuesday, "M", "Martes"), (DayOfWeek.Wednesday, "X", "Miércoles"),
        (DayOfWeek.Thursday, "J", "Jueves"), (DayOfWeek.Friday, "V", "Viernes"), (DayOfWeek.Saturday, "S", "Sábado"),
        (DayOfWeek.Sunday, "D", "Domingo"),
    ];

    private readonly BrightnessScheduleEntry? _original;
    private readonly Dictionary<DayOfWeek, ToggleButton> _dayButtons = new();

    public string? SavedId { get; private set; }

    /// <param name="original">El horario a editar, o null para crear uno nuevo.</param>
    /// <param name="template">Al crear: datos de partida (para "Duplicar").</param>
    public ScheduleEditorWindow(BrightnessScheduleEntry? original, BrightnessScheduleEntry? template = null)
    {
        InitializeComponent();
        DialogChrome.Apply(this);
        _original = original;
        var entry = original ?? template;
        Heading.Text = original is not null ? L.T("Editar horario") : template is not null ? L.T("Duplicar horario") : L.T("Nuevo horario");

        HourCombo.ItemsSource = Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToList();
        MinuteCombo.ItemsSource = Enumerable.Range(0, 60).Select(m => m.ToString("00")).ToList();
        var time = BrightnessSchedule.TryParseTime(entry?.Time, out var t) ? t : new TimeOnly(DateTime.Now.Hour, 0);
        HourCombo.SelectedIndex = time.Hour;
        MinuteCombo.SelectedIndex = time.Minute;

        EnabledSwitch.IsChecked = entry?.Enabled ?? true;

        // En otros idiomas, los nombres de los días salen de la cultura (en español quedan L M X J V S D).
        var names = L.Culture.DateTimeFormat;
        foreach (var (day, esLabel, esName) in Week)
        {
            var label = L.Current == L.Base ? esLabel : names.GetShortestDayName(day);
            var name = L.Current == L.Base ? esName : L.Culture.TextInfo.ToTitleCase(names.GetDayName(day));
            var b = new ToggleButton
            {
                Style = (Style)FindResource("ChipToggle"),
                Content = label,
                Width = 38,
                ToolTip = name,
                IsChecked = entry is null || entry.RunsOn(day),
            };
            b.Click += (_, _) => UpdateDaysSummary();
            _dayButtons[day] = b;
            DayChips.Children.Add(b);
        }
        UpdateDaysSummary();

        PresetCombo.ItemsSource = B.Presets.Select(p => p.Name).ToList();
        PresetCombo.SelectedItem = B.Presets.Select(p => p.Name)
            .FirstOrDefault(n => n.Equals(entry?.Preset, StringComparison.OrdinalIgnoreCase)) ?? B.Presets.FirstOrDefault()?.Name;

        var custom = entry?.Target == ScheduleTarget.Custom || B.Presets.Count == 0;
        Editor.Load(entry is { Target: ScheduleTarget.Custom } ? entry : null);
        if (custom) CustomMode.IsChecked = true;
        else PresetMode.IsChecked = true;
        PresetMode.IsEnabled = B.Presets.Count > 0;
        Target_Checked(this, new RoutedEventArgs());
    }

    private List<DayOfWeek> SelectedDays() => _dayButtons.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();

    private void SetDays(params DayOfWeek[] days)
    {
        foreach (var (day, button) in _dayButtons) button.IsChecked = days.Contains(day);
        UpdateDaysSummary();
    }

    private void UpdateDaysSummary()
    {
        var days = SelectedDays();
        DaysSummary.Text = days.Count == 0 ? L.T("Ningún día: no se va a ejecutar") : BrightnessSchedule.DescribeDays(days);
    }

    private void AllDays_Click(object sender, RoutedEventArgs e) => SetDays(Week.Select(w => w.Day).ToArray());
    private void Weekdays_Click(object sender, RoutedEventArgs e) =>
        SetDays(DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday);
    private void Weekend_Click(object sender, RoutedEventArgs e) => SetDays(DayOfWeek.Saturday, DayOfWeek.Sunday);

    private void Target_Checked(object sender, RoutedEventArgs e)
    {
        if (PresetPanel is null || CustomPanel is null) return;
        var preset = PresetMode.IsChecked == true;
        PresetPanel.IsEnabled = preset;
        PresetPanel.Opacity = preset ? 1 : 0.45;
        CustomPanel.IsEnabled = !preset;
        CustomPanel.Opacity = preset ? 0.45 : 1;
        UpdatePresetSummary();
    }

    private void PresetCombo_Changed(object sender, SelectionChangedEventArgs e) => UpdatePresetSummary();

    private void UpdatePresetSummary()
    {
        if (PresetSummary is null) return;
        PresetSummary.Text = PresetCombo.SelectedItem is string name && S.Brightness.FindPreset(name) is { } p ? S.Brightness.Describe(p) : "";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var days = SelectedDays();
        if (days.Count == 0) { Error(L.T("Elegí al menos un día.")); return; }

        var draft = new BrightnessScheduleEntry();
        if (PresetMode.IsChecked == true)
        {
            if (PresetCombo.SelectedItem is not string name) { Error(L.T("Elegí un nivel.")); return; }
            draft.Target = ScheduleTarget.Preset;
            draft.Preset = name;
        }
        else
        {
            draft.Target = ScheduleTarget.Custom;
            if (!Editor.TrySave(draft)) { Error(L.T("Marcá al menos un monitor.")); return; }
        }

        var target = _original ?? new BrightnessScheduleEntry();
        target.Enabled = EnabledSwitch.IsChecked == true;
        target.Time = $"{HourCombo.SelectedIndex:00}:{MinuteCombo.SelectedIndex:00}";
        target.Days = days.Count == 7 ? new() : days; // vacío = todos los días
        target.Target = draft.Target;
        target.Preset = draft.Target == ScheduleTarget.Preset ? draft.Preset : "";
        target.CopyValuesFrom(draft.Target == ScheduleTarget.Custom ? draft : new BrightnessScheduleEntry());

        if (_original is null) B.Schedule.Add(target);
        SavedId = target.Id;
        S.Settings.Flush();
        DialogResult = true;
    }

    private void Error(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
