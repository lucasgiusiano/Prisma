using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Prisma.App.Services;
using Prisma.Core.Brightness;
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
        Loaded += (_, _) =>
        {
            S.Brightness.MonitorsChanged += OnMonitorsChanged;
            S.Brightness.StateChanged += OnStateChanged;
            OnMonitorsChanged();
        };
        Unloaded += (_, _) =>
        {
            S.Brightness.MonitorsChanged -= OnMonitorsChanged;
            S.Brightness.StateChanged -= OnStateChanged;
        };
    }

    private string? _shownSchedule;

    /// <summary>Empezó otro horario con la página abierta. El aviso llega también con cada paso de un slider: ahí no se rearma nada.</summary>
    private void OnStateChanged()
    {
        if (S.Brightness.ActiveSchedule(DateTime.Now)?.Key != _shownSchedule) RefreshLists();
    }

    private void OnMonitorsChanged()
    {
        DdcHint.Visibility = S.Brightness.Monitors.Any(m => !m.IsSupported) ? Visibility.Visible : Visibility.Collapsed;
        RefreshLists(); // los resúmenes usan los nombres de los monitores
    }

    // ------------------------------------------------------------------ filas

    private sealed record PresetRow(BrightnessPreset Preset, string Name, string Summary, string? Hotkey, string UsedBy)
    {
        public bool HasHotkey => !string.IsNullOrWhiteSpace(Hotkey);
        public bool HasUsedBy => UsedBy.Length > 0;
    }

    private sealed record ScheduleRow(BrightnessScheduleEntry Entry, string Time, string Title, string Subtitle, bool IsActive)
    {
        public bool Enabled { get => Entry.Enabled; set => Entry.Enabled = value; }
        public double ContentOpacity => Entry.Enabled ? 1 : 0.45;
    }

    private void RefreshLists()
    {
        PresetList.ItemsSource = B.Presets.Select(p =>
        {
            var used = B.Schedule.Where(e => e.Target == ScheduleTarget.Preset && e.Preset.Equals(p.Name, StringComparison.OrdinalIgnoreCase))
                .Select(e => e.Time).OrderBy(t => t).ToList();
            return new PresetRow(p, p.Name, S.Brightness.Describe(p), p.Hotkey,
                used.Count == 0 ? "" : L.F("Lo usa el horario de las {0}", string.Join(", ", used)));
        }).ToList();
        NoPresets.Visibility = B.Presets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var now = DateTime.Now;
        var active = S.Brightness.ActiveSchedule(now);
        _shownSchedule = active?.Key;
        ScheduleList.ItemsSource = B.Schedule
            .OrderBy(e => BrightnessSchedule.TryParseTime(e.Time, out var t) ? t : TimeOnly.MaxValue)
            .Select(e => new ScheduleRow(e, e.Time, Title(e), Subtitle(e), active?.Entry == e))
            .ToList();

        UpdateStatus(active, now);
    }

    private static string Title(BrightnessScheduleEntry e) => e.Target == ScheduleTarget.Preset
        ? (S.Brightness.FindPreset(e.Preset) is null ? L.F("Nivel «{0}» (no existe)", e.Preset) : L.F("Nivel «{0}»", e.Preset))
        : S.Brightness.Describe(e);

    private static string Subtitle(BrightnessScheduleEntry e)
    {
        var parts = new List<string> { BrightnessSchedule.DescribeDays(e.Days) };
        if (e.Target == ScheduleTarget.Preset && S.Brightness.FindPreset(e.Preset) is { } p) parts.Add(S.Brightness.Describe(p));
        if (e.Target == ScheduleTarget.Custom) parts.Add(L.T("brillo propio"));
        if (!e.Enabled) parts.Add(L.T("desactivado"));
        return string.Join(" · ", parts);
    }

    private void UpdateStatus(ScheduleOccurrence? active, DateTime now)
    {
        if (!B.ScheduleEnabled || B.Schedule.Count == 0)
        {
            ScheduleStatusCard.Visibility = Visibility.Collapsed;
            return;
        }
        ScheduleStatusCard.Visibility = Visibility.Visible;
        var next = BrightnessSchedule.NextAfter(B.Schedule, now);
        if (active is null && next is null)
        {
            ScheduleStatus.Text = L.T("Ningún horario activo.");
            return;
        }
        var parts = new List<string>();
        if (active is not null) parts.Add(L.F("Vigente: {0} (desde las {1}{2})", Short(active.Entry), active.Entry.Time, BrightnessSchedule.DayHint(active.At, now)));
        if (next is not null) parts.Add(L.F("Próximo: {0} a las {1}{2}", Short(next.Entry), next.Entry.Time, BrightnessSchedule.DayHint(next.At, now)));
        ScheduleStatus.Text = string.Join("   ·   ", parts);
    }

    private static string Short(BrightnessScheduleEntry e) => e.Target == ScheduleTarget.Preset ? e.Preset : S.Brightness.Describe(e);

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await S.Brightness.RefreshAsync();

    private static T? Item<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    // ------------------------------------------------------------------ niveles

    private void AddPreset_Click(object sender, RoutedEventArgs e)
    {
        if (DialogChrome.ShowFor(new PresetEditorWindow(null), this)) RefreshLists();
    }

    private void EditPreset_Click(object sender, RoutedEventArgs e)
    {
        if (Item<PresetRow>(sender) is not { } row || !DialogChrome.ShowFor(new PresetEditorWindow(row.Preset), this)) return;
        RefreshLists();
        // Si el horario vigente usa este nivel, aplicar los valores nuevos.
        var active = B.ScheduleEnabled ? BrightnessSchedule.ActiveAt(B.Schedule, DateTime.Now) : null;
        if (active is { Entry.Target: ScheduleTarget.Preset } && active.Entry.Preset.Equals(row.Preset.Name, StringComparison.OrdinalIgnoreCase))
            S.Brightness.ReevaluateSchedule(active.Entry.Id);
    }

    private void ApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (Item<PresetRow>(sender) is { } row) S.Brightness.ApplyPreset(row.Preset);
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        if (Item<PresetRow>(sender) is not { } row) return;
        S.Brightness.SaveCurrentInto(row.Preset);
        S.Osd.ShowMessage("", L.F("«{0}» guardado con el brillo actual", row.Name));
        RefreshLists();
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        if (Item<PresetRow>(sender) is not { } row) return;
        var p = row.Preset;
        var users = B.Schedule.Where(x => x.Target == ScheduleTarget.Preset && x.Preset.Equals(p.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var question = users.Count == 0
            ? L.F("¿Borrar el nivel «{0}»?", p.Name)
            : L.F("¿Borrar el nivel «{0}»?", p.Name) + "\n\n" + L.F("Lo usan {0} horario(s). Van a conservar el mismo brillo, guardado en el propio horario.", users.Count);
        if (MessageBox.Show(Window.GetWindow(this)!, question, L.T("Borrar nivel"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        foreach (var entry in users)
        {
            entry.Target = ScheduleTarget.Custom;
            entry.Preset = "";
            entry.CopyValuesFrom(p);
        }
        B.Presets.Remove(p);
        RefreshLists();
    }

    // ------------------------------------------------------------------ horarios

    private void AddSchedule_Click(object sender, RoutedEventArgs e) => OpenSchedule(null);

    private void EditSchedule_Click(object sender, RoutedEventArgs e) => OpenSchedule(Item<ScheduleRow>(sender)?.Entry);

    private void EditScheduleRow_Click(object sender, MouseButtonEventArgs e) => OpenSchedule(Item<ScheduleRow>(sender)?.Entry);

    private void OpenSchedule(BrightnessScheduleEntry? entry, BrightnessScheduleEntry? template = null)
    {
        var dialog = new ScheduleEditorWindow(entry, template);
        if (!DialogChrome.ShowFor(dialog, this)) return;
        RefreshLists();
        S.Brightness.ReevaluateSchedule(dialog.SavedId);
    }

    private void ApplySchedule_Click(object sender, RoutedEventArgs e)
    {
        if (Item<ScheduleRow>(sender) is { } row) S.Brightness.ApplyScheduleEntry(row.Entry);
    }

    private void DuplicateSchedule_Click(object sender, RoutedEventArgs e)
    {
        // Se abre como horario nuevo con los datos de este: si se cancela, no queda ninguna copia.
        if (Item<ScheduleRow>(sender)?.Entry is { } src) OpenSchedule(null, template: src);
    }

    private void DeleteSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (Item<ScheduleRow>(sender) is not { } row) return;
        B.Schedule.Remove(row.Entry);
        RefreshLists();
    }

    private void ScheduleEnabled_Click(object sender, RoutedEventArgs e)
    {
        var row = Item<ScheduleRow>(sender);
        RefreshLists();
        if (row is not null) S.Brightness.ReevaluateSchedule(row.Entry.Id);
    }

    private void ScheduleSwitch_Click(object sender, RoutedEventArgs e)
    {
        RefreshLists();
        S.Brightness.ReevaluateSchedule();
    }
}
