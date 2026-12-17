using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Prisma.App.Services;
using Prisma.Core.Diagnostics;

namespace Prisma.App.UI.Pages;

public partial class DiagnosticsPage : UserControl
{
    private static AppServices S => App.Services;

    public sealed record ReportRow(ReportInfo Info, string Icon, Brush Brush, string When);

    public DiagnosticsPage()
    {
        InitializeComponent();
        DataContext = S.Settings.App.Diagnostics;
        Loaded += (_, _) =>
        {
            S.Reports.ReportCreated += OnReport;
            S.Taskbar.StateChanged += FillEnvironment;
            FillEnvironment();
            LoadReports();
        };
        Unloaded += (_, _) =>
        {
            S.Reports.ReportCreated -= OnReport;
            S.Taskbar.StateChanged -= FillEnvironment;
        };
    }

    private void OnReport(Report r, bool isNew) => Dispatcher.BeginInvoke(LoadReports);

    private void FillEnvironment()
    {
        var tap = S.Taskbar.Tap;
        var rows = new List<(string, string)>
        {
            ("Windows", AppEnvironment.WindowsDisplay),
            ("explorer.exe", AppEnvironment.ExplorerVersion),
            ("Prisma", AppEnvironment.AppVersion),
            (L.T("Barra"), S.Taskbar.IsRunning ? L.T("Activa") : L.T("Desactivada")),
            ("TAP", tap.State + (tap.Status is { } st ? $"  ·  frames={st.Frames} fill={st.Fill} stroke={st.Stroke} peek={st.Peek}" : "")),
            (L.T("Problema activo"), tap.ActiveIssue ?? L.T("Ninguno")),
            (L.T("Último build OK"), S.Settings.App.Diagnostics.LastGoodWindowsBuild ?? "—"),
        };
        if (tap.LastError is { } err) rows.Add((L.T("Último error del TAP"), err));

        EnvGrid.Children.Clear();
        EnvGrid.RowDefinitions.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            EnvGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = rows[i].Item1, Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 3, 0, 3) };
            var v = new TextBlock { Text = rows[i].Item2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) };
            Grid.SetRow(k, i);
            Grid.SetRow(v, i);
            Grid.SetColumn(v, 1);
            EnvGrid.Children.Add(k);
            EnvGrid.Children.Add(v);
        }
    }

    private void LoadReports()
    {
        var list = S.Reports.List().Select(r => new ReportRow(r,
            r.Severity switch { ReportSeverity.Error => "", ReportSeverity.Warning => "", _ => "" },
            (Brush)FindResource(r.Severity switch { ReportSeverity.Error => "Bad", ReportSeverity.Warning => "Warn", _ => "Accent" }),
            r.CreatedAt.ToString("dd/MM/yyyy HH:mm"))).ToList();
        ReportList.ItemsSource = list;
        EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ReportInfo? InfoOf(object sender) => (((FrameworkElement)sender).DataContext as ReportRow)?.Info;

    private void Manual_Click(object sender, RoutedEventArgs e)
    {
        S.Taskbar.Tap.RequestDump(dump =>
        {
            var r = S.Reports.Create("manual", "Reporte manual", "Reporte generado a mano desde Diagnóstico.", ReportSeverity.Info,
                details: new()
                {
                    ["taskbar.running"] = S.Taskbar.IsRunning.ToString(),
                    ["tap.state"] = S.Taskbar.Tap.State.ToString(),
                    ["tap.status"] = S.Taskbar.Tap.Status?.ToString() ?? "—",
                    ["monitors"] = string.Join(", ", S.Brightness.Monitors.Select(m => $"{m.Name} [{m.BackendLabel}]")),
                    ["hotkey.conflicts"] = string.Join(", ", S.Hotkeys.Conflicts),
                },
                attachments: new() { ["Árbol XAML de la barra"] = dump, ["taskbar.json"] = File.Exists(AppEnvironment.TaskbarConfigPath) ? File.ReadAllText(AppEnvironment.TaskbarConfigPath) : "" });
            if (r.FilePath is { } p) ReportService.Open(p);
        });
    }

    private void Folder_Click(object sender, RoutedEventArgs e) => ReportService.Open(S.Reports.Directory);

    private void Log_Click(object sender, RoutedEventArgs e)
    {
        if (Log.FilePath is { } p && File.Exists(p)) ReportService.Open(p);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        S.Reports.ResetSignatures();
        S.Osd.ShowMessage("", L.T("Se volverá a avisar de los problemas ya vistos"));
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (InfoOf(sender) is { } r) ReportService.Open(r.Path);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (InfoOf(sender) is not { } r) return;
        if (!Tools.ClipboardHelper.SetText(File.ReadAllText(r.Path)))
        {
            S.Osd.ShowMessage("\uE7BA", Tools.ClipboardHelper.FailedMessage);
            return;
        }
        S.Osd.ShowMessage("", L.T("Reporte copiado (Markdown)"));
    }

    private void Issue_Click(object sender, RoutedEventArgs e)
    {
        if (InfoOf(sender) is not { } r) return;
        S.Settings.Flush();
        if (!S.Reports.HasRepository)
        {
            RepoBox.Focus();
            S.Osd.ShowMessage("", L.T("Primero configurá la URL del repositorio"));
            return;
        }
        ReportService.Open(Path.GetDirectoryName(r.Path)!); // para arrastrar el .md al issue
        S.Reports.OpenIssue(r);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (InfoOf(sender) is not { } r) return;
        S.Reports.Delete(r);
        LoadReports();
    }
}
