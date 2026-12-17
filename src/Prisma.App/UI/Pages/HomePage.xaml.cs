using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Prisma.App.Services;
using Prisma.App.Taskbar;

namespace Prisma.App.UI.Pages;

public partial class HomePage : UserControl
{
    private static AppServices S => App.Services;

    public HomePage()
    {
        InitializeComponent();
        Loaded += (_, _) => { S.Taskbar.StateChanged += Refresh; S.Audio.DefaultChanged += Refresh; S.Brightness.StateChanged += Refresh; S.Awake.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => { S.Taskbar.StateChanged -= Refresh; S.Audio.DefaultChanged -= Refresh; S.Brightness.StateChanged -= Refresh; S.Awake.Changed -= Refresh; };
    }

    private void Refresh()
    {
        var running = S.Taskbar.IsRunning;
        var issue = S.Taskbar.Tap.ActiveIssue;
        TaskbarDot.Fill = (System.Windows.Media.Brush)FindResource(!running ? "TextTertiary" : issue is null ? "Ok" : "Warn");

        var primary = S.Taskbar.Current.Values.FirstOrDefault();
        TaskbarText.Text = !running
            ? L.T("Desactivada")
            : primary is null ? L.T("Activa") : $"{Labels.State(primary.State)} · {Labels.Accents.First(a => a.Value == primary.Appearance.Accent).Label}" +
              (S.Taskbar.Tap.State == TapState.Connected ? L.T(" · TAP conectado") : " · TAP: " + S.Taskbar.Tap.State);

        var supported = S.Brightness.Monitors.Count(m => m.IsSupported);
        BrightnessText.Text = supported == 0
            ? L.T("Ningún monitor compatible detectado")
            : string.Join("  ·  ", S.Brightness.Monitors.Where(m => m.IsSupported).Select(m => $"{m.Name}: {m.Brightness}%"));

        ColorText.Text = L.F("{0}  ·  {1} en historial", S.Settings.App.ColorPicker.Hotkey, S.ColorPicker.History.Count);
        OcrText.Text = S.Settings.App.TextExtractor.Hotkey + "  ·  " + L.T("Shift al soltar = una línea");

        string Current(Prisma.Core.Audio.AudioFlow flow) =>
            S.Audio.IsMuteStepActive(flow) ? L.T("silenciado") : S.Audio.Default(flow) is { } d ? S.Audio.DisplayName(d) : L.T("ninguno");
        AudioText.Text = L.F("Salida: {0}  ·  Entrada: {1}", Current(Prisma.Core.Audio.AudioFlow.Playback), Current(Prisma.Core.Audio.AudioFlow.Recording));
        AwakeText.Text = S.Awake.IsActive ? S.Awake.Describe() : L.T("Apagado");

        IssueCard.Visibility = issue is null ? Visibility.Collapsed : Visibility.Visible;
        IssueText.Text = L.T("La barra no se está aplicando como se espera (probablemente cambió algo en Windows). Se generó un reporte con el detalle.");
    }

    private void Go(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string key }) S.ShowSettings(key);
    }

    private void Pick_Click(object sender, RoutedEventArgs e) => _ = S.ColorPicker.PickAsync();
    private void Ocr_Click(object sender, RoutedEventArgs e) => _ = S.TextExtractor.ExtractAsync();
    private void Json_Click(object sender, RoutedEventArgs e) => ReportService.Open(AppEnvironment.TaskbarConfigPath);
}
