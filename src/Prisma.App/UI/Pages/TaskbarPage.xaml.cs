using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Prisma.App.Services;
using Prisma.App.Taskbar;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;
using Prisma.Core.Taskbar;

namespace Prisma.App.UI.Pages;

public partial class TaskbarPage : UserControl
{
    private static AppServices S => App.Services;
    private TaskbarConfig? _built;

    public TaskbarPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            S.Taskbar.StateChanged += RefreshStatus;
            S.Settings.TaskbarChanged += RebuildIfReplaced;
            BuildStates();
            RefreshStatus();
        };
        Unloaded += (_, _) =>
        {
            S.Taskbar.StateChanged -= RefreshStatus;
            S.Settings.TaskbarChanged -= RebuildIfReplaced;
        };
    }

    private void RebuildIfReplaced()
    {
        if (!ReferenceEquals(_built, S.Settings.Taskbar)) BuildStates();
    }

    private void BuildStates()
    {
        var cfg = S.Settings.Taskbar;
        _built = cfg;
        StatesPanel.Children.Clear();

        (string Title, string Desc, TaskbarAppearance A, bool Expanded)[] states =
        [
            (L.T("Escritorio"), L.T("No hay ninguna ventana abierta en ese monitor."), cfg.DesktopAppearance, false),
            (L.T("Ventana visible"), L.T("Hay ventanas abiertas, ninguna maximizada."), cfg.VisibleWindowAppearance, false),
            (L.T("Ventana maximizada"), L.T("Hay una ventana maximizada o a pantalla completa."), cfg.MaximizedWindowAppearance, false),
            (L.T("Inicio abierto"), L.T("Mientras el menú Inicio está abierto."), cfg.StartOpenedAppearance, false),
            (L.T("Búsqueda abierta"), L.T("Mientras la búsqueda de Windows está abierta."), cfg.SearchOpenedAppearance, false),
            (L.T("Vista de tareas"), "Win+Tab / Alt+Tab.", cfg.TaskViewOpenedAppearance, false),
            (L.T("Ahorro de batería"), L.T("Cuando el ahorro de energía está activo."), cfg.BatterySaverAppearance, false),
        ];

        foreach (var (title, desc, appearance, expanded) in states)
        {
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, 4, 0, 4),
                Children =
                {
                    new TextBlock { Text = title, FontSize = 14 },
                    new TextBlock { Text = desc, Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 2, 0, 0) },
                },
            });
            var summary = new TextBlock { Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            Grid.SetColumn(summary, 1);
            header.Children.Add(summary);

            void UpdateSummary()
            {
                var off = appearance is OptionalTaskbarAppearance { Enabled: false };
                summary.Text = off ? L.T("Desactivado") : Labels.Accents.First(a => a.Value == appearance.Accent).Label;
            }
            UpdateSummary();

            var expander = new Expander
            {
                Header = header,
                IsExpanded = expanded,
                Margin = new Thickness(0, 0, 0, 4),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new AppearanceEditor(appearance),
            };
            expander.LostKeyboardFocus += (_, _) => UpdateSummary();
            expander.MouseLeave += (_, _) => UpdateSummary();
            StatesPanel.Children.Add(expander);
        }
    }

    private void RefreshStatus()
    {
        EnabledSwitch.IsChecked = S.Taskbar.IsRunning;
        TapSwitch.IsChecked = S.Settings.App.Taskbar.UseExplorerTap;
        TapSwitch.IsEnabled = AppEnvironment.IsWindows11;

        var primary = S.Taskbar.Current.Values.FirstOrDefault();
        StateText.Text = !S.Taskbar.IsRunning
            ? L.T("Desactivada: la barra tiene el estilo de Windows.")
            : primary is null
                ? L.T("Activa")
                : L.F("Ahora: {0} → {1}", Labels.State(primary.State), Labels.Accents.First(a => a.Value == primary.Appearance.Accent).Label) +
                  (primary.MatchedRule is { } r ? "  " + L.F("(regla {0})", r) : "");

        var tap = S.Taskbar.Tap;
        var (text, brush) = tap.State switch
        {
            TapState.NotRequired => (L.T("Windows 10: no hace falta el TAP."), "Ok"),
            TapState.Disabled => (L.T("TAP desactivado."), "TextTertiary"),
            TapState.Injecting => (L.T("Cargando el TAP en explorer…"), "Warn"),
            TapState.Connected when tap.ActiveIssue is not null => (L.F("TAP conectado, pero hay un problema ({0}). Ver Diagnóstico.", tap.ActiveIssue), "Warn"),
            TapState.Connected => (tap.Status is { } st ? L.F("TAP conectado · {0} barra(s) · fondo {1}/{0} · línea {2}/{0}", st.Frames, st.Fill, st.Stroke) : L.T("TAP conectado"), "Ok"),
            TapState.SafeMode => (L.T("Modo seguro: el TAP se desactivó porque explorer se reiniciaba. Ver Diagnóstico."), "Bad"),
            _ => (L.F("El TAP falló: {0}", tap.LastError), "Bad"),
        };
        TapText.Text = text;
        TapDot.Fill = (System.Windows.Media.Brush)FindResource(brush);
    }

    private void Enabled_Click(object sender, RoutedEventArgs e) => S.Taskbar.SetEnabled(EnabledSwitch.IsChecked == true);

    private void Tap_Click(object sender, RoutedEventArgs e)
    {
        S.Settings.App.Taskbar.UseExplorerTap = TapSwitch.IsChecked == true;
        S.Settings.Flush();
        if (S.Taskbar.IsRunning)
        {
            S.Taskbar.SetEnabled(false);
            S.Taskbar.SetEnabled(true);
        }
    }

    private void EditJson_Click(object sender, RoutedEventArgs e)
    {
        S.Settings.Flush();
        ReportService.Open(AppEnvironment.TaskbarConfigPath);
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var candidates = new List<string>();
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (Directory.Exists(packages))
            foreach (var dir in Directory.EnumerateDirectories(packages, "*TranslucentTB*"))
                candidates.Add(Path.Combine(dir, "RoamingState", "settings.json"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TranslucentTB", "settings.json"));

        var path = candidates.FirstOrDefault(File.Exists);
        if (path is null)
        {
            var dlg = new OpenFileDialog { Title = L.T("Elegí el settings.json de TranslucentTB"), Filter = "JSON (*.json)|*.json" };
            if (dlg.ShowDialog() != true) return;
            path = dlg.FileName;
        }

        try
        {
            var cfg = JsonStore.TryLoad<TaskbarConfig>(path) ?? throw new InvalidOperationException("Archivo vacío");
            S.Settings.ReplaceTaskbar(cfg);
            BuildStates();
            S.Osd.ShowMessage("", L.T("Configuración de TranslucentTB importada"));
            Log.Info("Importado " + path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this)!, L.T("No se pudo leer el archivo:") + "\n" + ex.Message, "Prisma", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this)!, L.T("¿Volver a la configuración por defecto de la barra?"), "Prisma",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        S.Settings.ReplaceTaskbar(new TaskbarConfig());
        BuildStates();
    }
}
