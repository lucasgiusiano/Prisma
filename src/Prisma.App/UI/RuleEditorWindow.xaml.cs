using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Prisma.App.Services;
using Prisma.App.UI.Pages;
using Prisma.Core.Taskbar;

namespace Prisma.App.UI;

/// <summary>Cómo se reconoce la ventana de una regla (las tres listas de taskbar.json).</summary>
public enum RuleKind { Process, WindowClass, WindowTitle }

/// <summary>Crear o editar una regla por app de un estado de la barra («Ventana visible» o «Ventana maximizada»).</summary>
public partial class RuleEditorWindow : Window
{
    private static AppServices S => App.Services;
    private readonly RuleCollection _rules;
    private readonly (RuleKind Kind, string Key)? _original;
    private readonly RuleSet _draft;

    public RuleEditorWindow(RuleCollection rules, RuleKind? kind = null, string? key = null)
    {
        InitializeComponent();
        DialogChrome.Apply(this);
        _rules = rules;
        _original = kind is { } k && key is not null ? (k, key) : null;
        Heading.Text = _original is null ? L.T("Nueva regla") : L.T("Editar regla");

        KindCombo.ItemsSource = new[]
        {
            new { Label = L.T("Programa (.exe)"), Value = RuleKind.Process },
            new { Label = L.T("Clase de ventana"), Value = RuleKind.WindowClass },
            new { Label = L.T("El título contiene"), Value = RuleKind.WindowTitle },
        };
        KindCombo.SelectedValue = kind ?? RuleKind.Process;
        ValueBox.Text = key ?? "";

        // Una copia: si se cancela, la regla queda como estaba.
        _draft = _original is { } o && Dictionary(o.Kind).TryGetValue(o.Key, out var existing)
            ? (RuleSet)existing.Clone()
            : new RuleSet { Accent = AccentType.Opaque, Color = "#000000FF" };
        AppearanceHost.Content = new AppearanceEditor(_draft);
        Loaded += (_, _) => ValueBox.Focus();
    }

    public static string KindLabel(RuleKind kind) => kind switch
    {
        RuleKind.Process => L.T("Programa"),
        RuleKind.WindowClass => L.T("Clase de ventana"),
        _ => L.T("Título"),
    };

    public static IEnumerable<(RuleKind Kind, string Key, RuleSet Rule)> All(RuleCollection rules) =>
        rules.ProcessName.Select(r => (RuleKind.Process, r.Key, r.Value))
            .Concat(rules.WindowClass.Select(r => (RuleKind.WindowClass, r.Key, r.Value)))
            .Concat(rules.WindowTitle.Select(r => (RuleKind.WindowTitle, r.Key, r.Value)));

    public static Dictionary<string, RuleSet> Dictionary(RuleCollection rules, RuleKind kind) => kind switch
    {
        RuleKind.Process => rules.ProcessName,
        RuleKind.WindowClass => rules.WindowClass,
        _ => rules.WindowTitle,
    };

    private Dictionary<string, RuleSet> Dictionary(RuleKind kind) => Dictionary(_rules, kind);

    private void KindCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (KindCombo.SelectedValue is not RuleKind kind || ValueRow is null) return;
        ValueRow.Description = kind switch
        {
            RuleKind.Process => L.T("Por ejemplo chrome.exe. La lista muestra los programas que tienen una ventana abierta."),
            RuleKind.WindowClass => L.T("Nombre interno de la clase de la ventana (para usuarios avanzados)."),
            _ => L.T("Alcanza con una parte del título; no distingue mayúsculas."),
        };
        // Sugerencias: los programas con ventana abierta ahora.
        ValueBox.ItemsSource = kind == RuleKind.Process ? RunningPrograms() : null;
    }

    private static List<string> RunningPrograms()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { if (p.MainWindowHandle != IntPtr.Zero) names.Add(p.ProcessName + ".exe"); }
            catch { /* procesos protegidos */ }
            finally { p.Dispose(); }
        }
        return names.ToList();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var kind = KindCombo.SelectedValue as RuleKind? ?? RuleKind.Process;
        var key = ValueBox.Text.Trim();
        if (key.Length == 0) { Error(L.T("Escribí a qué app se aplica.")); return; }
        if (kind == RuleKind.Process && !key.Contains('.')) key += ".exe";
        var target = Dictionary(kind);
        var same = _original is { } o && o.Kind == kind && o.Key.Equals(key, StringComparison.OrdinalIgnoreCase);
        if (!same && target.Keys.Any(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)))
        {
            Error(L.F("Ya hay una regla para «{0}».", key));
            return;
        }
        if (_original is { } old) Dictionary(old.Kind).Remove(old.Key);
        target[key] = _draft;
        S.Settings.Flush();
        DialogResult = true;
    }

    private void Error(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
