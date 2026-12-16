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
            ? "Desactivada"
            : primary is null ? "Activa" : $"{Labels.State(primary.State)} · {Labels.Accents.First(a => a.Value == primary.Appearance.Accent).Label}" +
              (S.Taskbar.Tap.State == TapState.Connected ? " · TAP conectado" : $" · TAP: {S.Taskbar.Tap.State}");

        var supported = S.Brightness.Monitors.Count(m => m.IsSupported);
        BrightnessText.Text = supported == 0
            ? "Ningún monitor compatible detectado"
            : string.Join("  ·  ", S.Brightness.Monitors.Where(m => m.IsSupported).Select(m => $"{m.Name}: {m.Brightness}%"));

        ColorText.Text = $"{S.Settings.App.ColorPicker.Hotkey}  ·  {S.ColorPicker.History.Count} en historial";
        OcrText.Text = $"{S.Settings.App.TextExtractor.Hotkey}  ·  Shift al soltar = una línea";

        string Current(Prisma.Core.Audio.AudioFlow flow) =>
            S.Audio.IsMuteStepActive(flow) ? "silenciado" : S.Audio.Default(flow) is { } d ? S.Audio.DisplayName(d) : "ninguno";
        AudioText.Text = $"Salida: {Current(Prisma.Core.Audio.AudioFlow.Playback)}  ·  Entrada: {Current(Prisma.Core.Audio.AudioFlow.Recording)}";
        AwakeText.Text = S.Awake.IsActive ? S.Awake.Describe() : "Apagado";

        IssueCard.Visibility = issue is null ? Visibility.Collapsed : Visibility.Visible;
        IssueText.Text = "La barra no se está aplicando como se espera (probablemente cambió algo en Windows). Se generó un reporte con el detalle.";
    }

    private void Go(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string key }) S.ShowSettings(key);
    }

    private void Pick_Click(object sender, RoutedEventArgs e) => _ = S.ColorPicker.PickAsync();
    private void Ocr_Click(object sender, RoutedEventArgs e) => _ = S.TextExtractor.ExtractAsync();
    private void Json_Click(object sender, RoutedEventArgs e) => ReportService.Open(AppEnvironment.TaskbarConfigPath);
}
