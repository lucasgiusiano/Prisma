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
            ("Escritorio", "No hay ninguna ventana abierta en ese monitor.", cfg.DesktopAppearance, false),
            ("Ventana visible", "Hay ventanas abiertas, ninguna maximizada.", cfg.VisibleWindowAppearance, false),
            ("Ventana maximizada", "Hay una ventana maximizada o a pantalla completa.", cfg.MaximizedWindowAppearance, false),
            ("Inicio abierto", "Mientras el menú Inicio está abierto.", cfg.StartOpenedAppearance, false),
            ("Búsqueda abierta", "Mientras la búsqueda de Windows está abierta.", cfg.SearchOpenedAppearance, false),
            ("Vista de tareas", "Win+Tab / Alt+Tab.", cfg.TaskViewOpenedAppearance, false),
            ("Ahorro de batería", "Cuando el ahorro de energía está activo.", cfg.BatterySaverAppearance, false),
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
                summary.Text = off ? "Desactivado" : Labels.Accents.First(a => a.Value == appearance.Accent).Label;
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
            ? "Desactivada: la barra tiene el estilo de Windows."
            : primary is null
                ? "Activa"
                : $"Ahora: {Labels.State(primary.State)} → {Labels.Accents.First(a => a.Value == primary.Appearance.Accent).Label}" +
                  (primary.MatchedRule is { } r ? $"  (regla {r})" : "");

        var tap = S.Taskbar.Tap;
        var (text, brush) = tap.State switch
        {
            TapState.NotRequired => ("Windows 10: no hace falta el TAP.", "Ok"),
            TapState.Disabled => ("TAP desactivado.", "TextTertiary"),
            TapState.Injecting => ("Cargando el TAP en explorer…", "Warn"),
            TapState.Connected when tap.ActiveIssue is not null => ($"TAP conectado, pero hay un problema ({tap.ActiveIssue}). Ver Diagnóstico.", "Warn"),
            TapState.Connected => (tap.Status is { } st ? $"TAP conectado · {st.Frames} barra(s) · fondo {st.Fill}/{st.Frames} · línea {st.Stroke}/{st.Frames}" : "TAP conectado", "Ok"),
            TapState.SafeMode => ("Modo seguro: el TAP se desactivó porque explorer se reiniciaba. Ver Diagnóstico.", "Bad"),
            _ => ($"El TAP falló: {tap.LastError}", "Bad"),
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
            var dlg = new OpenFileDialog { Title = "Elegí el settings.json de TranslucentTB", Filter = "JSON (*.json)|*.json" };
            if (dlg.ShowDialog() != true) return;
            path = dlg.FileName;
        }

        try
        {
            var cfg = JsonStore.TryLoad<TaskbarConfig>(path) ?? throw new InvalidOperationException("Archivo vacío");
            S.Settings.ReplaceTaskbar(cfg);
            BuildStates();
            S.Osd.ShowMessage("", "Configuración de TranslucentTB importada");
            Log.Info("Importado " + path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this)!, "No se pudo leer el archivo:\n" + ex.Message, "Prisma", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this)!, "¿Volver a la configuración por defecto de la barra?", "Prisma",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        S.Settings.ReplaceTaskbar(new TaskbarConfig());
        BuildStates();
    }
}
