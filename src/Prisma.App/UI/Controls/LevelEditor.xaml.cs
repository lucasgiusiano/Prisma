using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Prisma.App.Services;
using Prisma.Core.Settings;

namespace Prisma.App.UI.Controls;

/// <summary>Edita un brillo a mano: el mismo para todos los monitores, o uno por monitor (con opción de no tocar alguno).</summary>
public partial class LevelEditor : UserControl
{
    private static AppServices S => App.Services;
    private List<MonitorLevel> _rows = new();

    /// <summary>Valores de trabajo (no se escriben en settings hasta que el diálogo guarda).</summary>
    private sealed class Values : IBrightnessValues
    {
        public int? Global { get; set; }
        public Dictionary<string, int> PerMonitor { get; set; } = new();
    }

    public LevelEditor()
    {
        InitializeComponent();
    }

    /// <summary>Carga un brillo existente. Sin valores, arranca con el brillo actual para todos.</summary>
    public void Load(IBrightnessValues? source)
    {
        var supported = S.Brightness.Monitors.Where(m => m.IsSupported).ToList();
        var current = supported.Count > 0 ? (int)Math.Round(supported.Average(m => m.Brightness)) : 50;
        var hasPer = source is { PerMonitor.Count: > 0 };

        _rows = supported.Select(m => new MonitorLevel
        {
            Id = m.Id,
            Name = m.Name,
            Caption = m.BackendLabel,
            Include = !hasPer || source!.PerMonitor.ContainsKey(m.Id) || source.Global is not null,
            Value = (hasPer ? source!.ValueFor(m.Id) : source?.Global) ?? m.Brightness,
        }).ToList();

        // Monitores guardados que ahora no están conectados: se conservan.
        if (hasPer)
        {
            foreach (var (id, value) in source!.PerMonitor.Where(kv => supported.All(m => m.Id != kv.Key)))
                _rows.Add(new MonitorLevel { Id = id, Name = L.T("Monitor no conectado"), Caption = L.T("Se aplica cuando se conecte"), Include = true, Value = value });
        }

        MonitorRows.ItemsSource = _rows;
        AllSlider.Value = source?.Global ?? current;

        if (hasPer) PerMode.IsChecked = true;
        else AllMode.IsChecked = true;
        Mode_Checked(this, new RoutedEventArgs());
    }

    /// <summary>Escribe los valores del editor en <paramref name="target"/>. False si no quedó nada para aplicar.</summary>
    public bool TrySave(IBrightnessValues target)
    {
        var v = Current();
        if (!v.HasValues()) return false;
        target.CopyValuesFrom(v);
        return true;
    }

    private Values Current()
    {
        var v = new Values();
        if (AllMode.IsChecked == true) v.Global = (int)AllSlider.Value;
        else v.PerMonitor = _rows.Where(r => r.Include).ToDictionary(r => r.Id, r => r.Value);
        return v;
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (AllPanel is null || PerPanel is null) return;
        var all = AllMode.IsChecked == true;
        AllPanel.IsEnabled = all;
        AllPanel.Opacity = all ? 1 : 0.45;
        PerPanel.IsEnabled = !all;
        PerPanel.Opacity = all ? 0.45 : 1;
    }

    private void UseCurrent_Click(object sender, RoutedEventArgs e)
    {
        var supported = S.Brightness.Monitors.Where(m => m.IsSupported).ToList();
        if (supported.Count == 0) return;
        AllSlider.Value = (int)Math.Round(supported.Average(m => m.Brightness));
        foreach (var row in _rows)
            if (supported.FirstOrDefault(m => m.Id == row.Id) is { } m) row.Value = m.Brightness;
    }

    private void Try_Click(object sender, RoutedEventArgs e)
    {
        var v = Current();
        if (!v.HasValues()) { S.Osd.ShowMessage("", L.T("No hay ningún monitor marcado")); return; }
        S.Brightness.ApplyValues(v);
    }

    private sealed class MonitorLevel : INotifyPropertyChanged
    {
        private bool _include;
        private int _value;

        public required string Id { get; init; }
        public required string Name { get; init; }
        public string Caption { get; init; } = "";

        public bool Include
        {
            get => _include;
            set { _include = value; Raise(); Raise(nameof(TextOpacity)); }
        }

        public int Value
        {
            get => _value;
            set { _value = Math.Clamp(value, 0, 100); Raise(); }
        }

        public double TextOpacity => Include ? 1 : 0.4;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    }
}
