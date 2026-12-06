using System.Windows;
using Prisma.App.Brightness;
using Prisma.App.Interop;
using Prisma.App.Taskbar;
using Prisma.App.Tools;
using Prisma.App.UI;
using Prisma.Core.Diagnostics;

namespace Prisma.App.Services;

/// <summary>Raíz de composición: crea y conecta todos los módulos.</summary>
public sealed class AppServices : IDisposable
{
    public SettingsService Settings { get; }
    public ReportService Reports { get; }
    public HostWindow Host { get; }
    public TrayIcon Tray { get; }
    public HotkeyManager Hotkeys { get; }
    public TaskbarService Taskbar { get; }
    public BrightnessService Brightness { get; }
    public ColorPickerService ColorPicker { get; }
    public TextExtractorService TextExtractor { get; }
    public AwakeService Awake { get; }

    private FlyoutWindow? _flyout;
    private SettingsWindow? _settingsWindow;
    private OsdWindow? _osd;
    private string _notifiedConflicts = "";

    public AppServices()
    {
        Settings = new SettingsService();
        Reports = new ReportService(Settings.App.Diagnostics);
        Host = new HostWindow();
        Tray = new TrayIcon(Host.Handle, Path.Combine(AppContext.BaseDirectory, "prisma-tray.ico"), "Prisma");
        Hotkeys = new HotkeyManager(Host);
        Taskbar = new TaskbarService(Settings, Host, Reports);
        Brightness = new BrightnessService(Settings.App.Brightness, Host);
        ColorPicker = new ColorPickerService(Settings.App.ColorPicker);
        TextExtractor = new TextExtractorService(Settings.App.TextExtractor);
        Awake = new AwakeService(Settings.App.Awake);
    }

    public OsdWindow Osd => _osd ??= new OsdWindow();

    public async Task StartAsync()
    {
        Tray.Show();
        Host.TaskbarCreated += Tray.Show;
        Host.TrayEvent += OnTrayEvent;
        Host.ShowSettingsRequested += () => ShowSettings();

        Reports.ReportCreated += OnReportCreated;
        Settings.AppChanged += OnAppSettingsChanged;

        ColorPicker.ColorPicked += (c, text) => Osd.ShowMessage("", $"{text} copiado", HexToBrushConverter.FromRgb(c));
        TextExtractor.TextExtracted += text =>
        {
            if (Settings.App.TextExtractor.ShowNotification)
                Osd.ShowMessage("", text.Length > 60 ? $"Texto copiado ({text.Length} caracteres)" : $"Copiado: {text}");
        };
        TextExtractor.Failed += msg => Osd.ShowMessage("", msg);
        Brightness.HotkeyChanged += (v, label) => Osd.ShowLevel("", label, v);
        Awake.Changed += UpdateTooltip;
        Taskbar.StateChanged += UpdateTooltip;

        RegisterHotkeys();
        AutoStart.Apply(Settings.App.General.StartWithWindows);

        Taskbar.Start();
        await Brightness.StartAsync();
        UpdateTooltip();

        Log.Info($"Prisma {AppEnvironment.AppVersion} iniciado en {AppEnvironment.WindowsDisplay}");
    }

    // ------------------------------------------------------------------ atajos

    public void RegisterHotkeys()
    {
        var s = Settings.App;
        Hotkeys.Clear();
        Hotkeys.Register("Selector de color", s.ColorPicker.Hotkey, () => _ = ColorPicker.PickAsync());
        Hotkeys.Register("Extraer texto", s.TextExtractor.Hotkey, () => _ = TextExtractor.ExtractAsync());
        Hotkeys.Register("Subir brillo", s.Brightness.HotkeyUp, () => Brightness.Step(+1));
        Hotkeys.Register("Bajar brillo", s.Brightness.HotkeyDown, () => Brightness.Step(-1));
        Hotkeys.Register("Mantener despierto", s.Awake.Hotkey, () =>
        {
            Awake.Toggle();
            Osd.ShowMessage("", Awake.IsActive ? "Mantener despierto: " + Awake.Describe() : "Mantener despierto: apagado");
        });
        foreach (var preset in s.Brightness.Presets)
        {
            var p = preset;
            Hotkeys.Register($"Preset {p.Name}", p.Hotkey, () => Brightness.ApplyPreset(p, fromHotkey: true));
        }

        Hotkeys.NotifyChanged();

        var conflicts = string.Join(", ", Hotkeys.Conflicts);
        if (conflicts == _notifiedConflicts) return; // no repetir el aviso en cada guardado
        _notifiedConflicts = conflicts;
        if (Hotkeys.Conflicts.Count > 0)
            Notify("Atajos en uso", "No se pudieron registrar: " + string.Join(", ", Hotkeys.Conflicts) +
                   ". ¿Sigue abierto PowerToys u otra app?", TrayIcon.Kind.Warning, () => ShowSettings("general"));
    }

    private void OnAppSettingsChanged()
    {
        RegisterHotkeys();
        AutoStart.Apply(Settings.App.General.StartWithWindows);
    }

    // ------------------------------------------------------------------ tray

    private void OnTrayEvent(int evt, int x, int y)
    {
        switch (evt)
        {
            case TrayIcon.NIN_SELECT:
            case TrayIcon.NIN_KEYSELECT:
                ToggleFlyout(x, y);
                break;
            case Native.WM_CONTEXTMENU:
                ShowContextMenu(x, y);
                break;
            case TrayIcon.NIN_BALLOONUSERCLICK:
                Tray.BalloonClickAction?.Invoke();
                break;
        }
    }

    private void ToggleFlyout(int x, int y)
    {
        _flyout ??= new FlyoutWindow();
        _flyout.Toggle(x, y);
    }

    private void ShowContextMenu(int x, int y)
    {
        const int Open = 1, Color = 2, Text = 3, Bar = 4, Awake_ = 5, Exit = 9;
        var menu = Native.CreatePopupMenu();
        try
        {
            Native.AppendMenu(menu, Native.MF_STRING, (UIntPtr)Open, "Abrir Prisma");
            Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            Native.AppendMenu(menu, Native.MF_STRING, (UIntPtr)Color, "Selector de color\t" + Settings.App.ColorPicker.Hotkey);
            Native.AppendMenu(menu, Native.MF_STRING, (UIntPtr)Text, "Extraer texto\t" + Settings.App.TextExtractor.Hotkey);
            Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            Native.AppendMenu(menu, Native.MF_STRING | (Taskbar.IsRunning ? Native.MF_CHECKED : 0), (UIntPtr)Bar, "Barra de tareas personalizada");
            Native.AppendMenu(menu, Native.MF_STRING | (Awake.IsActive ? Native.MF_CHECKED : 0), (UIntPtr)Awake_, "Mantener despierto");
            Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            Native.AppendMenu(menu, Native.MF_STRING, (UIntPtr)Exit, "Salir");

            Native.SetForegroundWindow(Host.Handle);
            var cmd = Native.TrackPopupMenuEx(menu, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON | Native.TPM_BOTTOMALIGN | Native.TPM_RIGHTALIGN, x, y, Host.Handle, IntPtr.Zero);
            Native.PostMessage(Host.Handle, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero);

            switch (cmd)
            {
                case Open: ShowSettings(); break;
                case Color: _ = ColorPicker.PickAsync(); break;
                case Text: _ = TextExtractor.ExtractAsync(); break;
                case Bar: Taskbar.SetEnabled(!Taskbar.IsRunning); break;
                case Awake_: Awake.Toggle(); break;
                case Exit: Application.Current.Shutdown(); break;
            }
        }
        finally { Native.DestroyMenu(menu); }
    }

    private void UpdateTooltip()
    {
        var parts = new List<string> { "Prisma" };
        if (Taskbar.IsRunning && Taskbar.Tap.ActiveIssue is not null) parts.Add("⚠ barra: revisar reporte");
        if (Awake.IsActive) parts.Add("despierto " + Awake.Describe().ToLowerInvariant());
        Tray.SetTooltip(string.Join(" · ", parts));
    }

    // ------------------------------------------------------------------ ventanas / avisos

    public void ShowSettings(string? page = null)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow();
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        if (page is not null) _settingsWindow.Navigate(page);
        _settingsWindow.Show();
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    public void Notify(string title, string message, TrayIcon.Kind kind = TrayIcon.Kind.Info, Action? onClick = null)
    {
        if (!Settings.App.General.ShowNotifications && kind == TrayIcon.Kind.Info) return;
        Tray.Notify(title, message, kind, onClick);
    }

    private void OnReportCreated(Report report, bool isNew)
    {
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            UpdateTooltip();
            if (!isNew || !Settings.App.Diagnostics.NotifyOnReport) return;
            var kind = report.Severity == ReportSeverity.Error ? TrayIcon.Kind.Error : TrayIcon.Kind.Warning;
            Notify("Prisma: " + report.Title,
                "Se generó un reporte para revisar el código. Clic para abrirlo.", kind,
                () => { if (report.FilePath is { } p) ReportService.Open(p); ShowSettings("diagnostics"); });
        });
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Settings.Flush();
        Hotkeys.Dispose();
        Taskbar.Dispose();
        Brightness.Dispose();
        Awake.Dispose();
        Tray.Dispose();
        Settings.Dispose();
        Host.Dispose();
    }
}
