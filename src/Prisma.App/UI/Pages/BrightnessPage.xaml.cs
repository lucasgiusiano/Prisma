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
        TransitionCombo.ItemsSource = new[]
        {
            new { Label = L.T("De golpe"), Value = 0 }, new { Label = L.T("10 segundos"), Value = 10 },
            new { Label = L.T("1 minuto"), Value = 60 }, new { Label = L.T("5 minutos"), Value = 300 },
            new { Label = L.T("15 minutos"), Value = 900 }, new { Label = L.T("30 minutos"), Value = 1800 },
        };
        DataContext = B;
        MonitorList.ItemsSource = S.Brightness.Monitors;
        ShowLocation();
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
                .OrderBy(e => BrightnessSchedule.SortKey(e, B.GetLocation())).Select(BrightnessSchedule.TimeLabel).ToList();
            return new PresetRow(p, p.Name, S.Brightness.Describe(p), p.Hotkey,
                used.Count == 0 ? "" : L.F("Lo usa el horario de las {0}", string.Join(", ", used)));
        }).ToList();
        NoPresets.Visibility = B.Presets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var now = DateTime.Now;
        var active = S.Brightness.ActiveSchedule(now);
        _shownSchedule = active?.Key;
        ScheduleList.ItemsSource = B.Schedule
            .OrderBy(e => BrightnessSchedule.SortKey(e, B.GetLocation()))
            .Select(e => new ScheduleRow(e, RowTime(e), Title(e), Subtitle(e), active?.Entry == e))
            .ToList();

        UpdateStatus(active, now);
    }

    private static string Title(BrightnessScheduleEntry e) => e.Target == ScheduleTarget.Preset
        ? (S.Brightness.FindPreset(e.Preset) is null ? L.F("Nivel «{0}» (no existe)", e.Preset) : L.F("Nivel «{0}»", e.Preset))
        : S.Brightness.Describe(e);

    /// <summary>La hora grande de la fila: la fija, o la de hoy si va con el sol (sin ubicación, «--:--»).</summary>
    private static string RowTime(BrightnessScheduleEntry e) =>
        e.Anchor == ScheduleAnchor.Clock ? e.Time
        : BrightnessSchedule.OccurrenceOn(new BrightnessScheduleEntry { Anchor = e.Anchor, OffsetMinutes = e.OffsetMinutes },
            DateOnly.FromDateTime(DateTime.Now), B.GetLocation()) is { } at ? $"{at:HH:mm}" : "--:--";

    private static string Subtitle(BrightnessScheduleEntry e)
    {
        var parts = new List<string> { BrightnessSchedule.DescribeDays(e.Days) };
        if (e.Anchor != ScheduleAnchor.Clock)
            parts.Insert(0, B.GetLocation() is null ? BrightnessSchedule.TimeLabel(e) + " " + L.T("(falta la ubicación)") : BrightnessSchedule.TimeLabel(e));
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
        var next = BrightnessSchedule.NextAfter(B.Schedule, now, B.GetLocation());
        if (active is null && next is null)
        {
            ScheduleStatus.Text = L.T("Ningún horario activo.");
            return;
        }
        var parts = new List<string>();
        if (active is not null) parts.Add(L.F("Vigente: {0} (desde las {1}{2})", Short(active.Entry), $"{active.At:HH:mm}", BrightnessSchedule.DayHint(active.At, now)));
        if (next is not null) parts.Add(L.F("Próximo: {0} a las {1}{2}", Short(next.Entry), $"{next.At:HH:mm}", BrightnessSchedule.DayHint(next.At, now)));
        ScheduleStatus.Text = string.Join("   ·   ", parts);
    }

    private static string Short(BrightnessScheduleEntry e) => e.Target == ScheduleTarget.Preset ? e.Preset : S.Brightness.Describe(e);

    // ------------------------------------------------------------------ ubicación y panel

    private void ShowLocation()
    {
        var where = B.GetLocation();
        LocationBox.Text = where is { } p
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.Latitude:0.####}, {p.Longitude:0.####}")
            : "";
        SunText.Text = where is { } q && SunTimes.For(DateOnly.FromDateTime(DateTime.Now), q, TimeZoneInfo.Local) is { } sun
            ? L.F("Hoy: amanecer {0:HH:mm}, atardecer {1:HH:mm}", sun.Sunrise, sun.Sunset)
            : "";
    }

    private void LocationBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SaveLocation();
    }

    private void LocationBox_LostFocus(object sender, RoutedEventArgs e) => SaveLocation();

    private void SaveLocation()
    {
        var text = LocationBox.Text.Trim();
        if (text.Length == 0) { B.Latitude = B.Longitude = null; }
        else if (ParseLocation(text) is { } p) { B.Latitude = p.Latitude; B.Longitude = p.Longitude; }
        else { SunText.Text = L.T("No es una ubicación válida. Ejemplo: -34.90, -56.16"); return; }
        S.Settings.Flush();
        ShowLocation();
        RefreshLists();
        S.Brightness.ReevaluateSchedule();
    }

    /// <summary>"-34.90, -56.16" (con coma o espacio entre los dos números; el decimal con punto).</summary>
    private static GeoPoint? ParseLocation(string text)
    {
        var parts = text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (parts.Length != 2 || !double.TryParse(parts[0], System.Globalization.NumberStyles.Float, inv, out var lat) ||
            !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, inv, out var lon)) return null;
        var p = new GeoPoint(lat, lon);
        return p.IsValid ? p : null;
    }

    private void PanelCheck_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: string id } box)
            box.IsChecked = !B.HiddenMonitors.Contains(id, StringComparer.OrdinalIgnoreCase);
    }

    private void PanelCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string id } box) return;
        B.HiddenMonitors.RemoveAll(h => h.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (box.IsChecked != true) B.HiddenMonitors.Add(id);
        S.Settings.Flush();
    }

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
        var active = S.Brightness.ActiveSchedule(DateTime.Now);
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
