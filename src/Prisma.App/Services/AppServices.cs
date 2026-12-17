using System.Windows;
using Prisma.App.Audio;
using Prisma.App.Brightness;
using Prisma.App.Interop;
using Prisma.App.Taskbar;
using Prisma.App.Tools;
using Prisma.App.UI;
using Prisma.Core.Audio;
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
    public AudioService Audio { get; }
    public MixerService Mixer { get; }

    private FlyoutWindow? _flyout;
    private DateTime _ignoreSelectUntil;
    private SettingsWindow? _settingsWindow;
    private OsdWindow? _osd;
    private DeviceToastWindow? _deviceToast;
    private string _notifiedConflicts = "";

    public AppServices()
    {
        Settings = new SettingsService();
        // El idioma va antes que cualquier ventana o menú: los textos se traducen al crearse.
        L.Load(L.Resolve(Settings.App.General.Language, System.Globalization.CultureInfo.CurrentUICulture.Name));
        Log.Info($"Idioma de la interfaz: {L.Current}");
        Reports = new ReportService(Settings.App.Diagnostics);
        Host = new HostWindow();
        Tray = new TrayIcon(Host.Handle, Path.Combine(AppContext.BaseDirectory, "prisma-tray.ico"), "Prisma");
        Hotkeys = new HotkeyManager(Host);
        Taskbar = new TaskbarService(Settings, Host, Reports);
        Brightness = new BrightnessService(Settings.App.Brightness, Host);
        ColorPicker = new ColorPickerService(Settings.App.ColorPicker);
        TextExtractor = new TextExtractorService(Settings.App.TextExtractor);
        Awake = new AwakeService(Settings.App.Awake);
        Audio = new AudioService(Settings.App.Audio);
        Mixer = new MixerService(Audio, Settings.App.Audio, (title, summary) =>
            Reports.Create("audio.app_routing_unavailable", title, summary, ReportSeverity.Warning,
                hint: "Revisar las interfaces IAudioPolicyConfigFactory en Audio/CoreAudio.cs (cambian entre builds de Windows)."));
    }

    public OsdWindow Osd => _osd ??= new OsdWindow();
    public DeviceToastWindow DeviceToast => _deviceToast ??= new DeviceToastWindow();

    public async Task StartAsync()
    {
        Tray.Show();
        Host.TaskbarCreated += Tray.Show;
        Host.TrayEvent += OnTrayEvent;
        Host.ShowSettingsRequested += () => ShowSettings();
        Host.ExitRequested += () => Application.Current.Shutdown();

        Reports.ReportCreated += OnReportCreated;
        Settings.AppChanged += OnAppSettingsChanged;
        Awake.Expired += () => Notify(L.T("Mantener despierto terminó"), L.T("La PC vuelve a suspenderse como siempre."));

        // Un archivo de configuración dañado se reemplaza por los valores por defecto: hay que decirlo.
        foreach (var broken in Settings.BrokenFiles)
        {
            Log.Warn($"Configuración dañada, se usan los valores por defecto. Copia: {broken}");
            Notify(L.T("La configuración estaba dañada"),
                L.F("{0} no se pudo leer y se volvió a los valores por defecto. La copia quedó en {1}. Clic para abrir la carpeta.",
                    Path.GetFileName(broken[..^".broken".Length]), Path.GetFileName(broken)),
                TrayIcon.Kind.Warning, () => ReportService.Open(AppEnvironment.DataDir));
        }

        ColorPicker.ColorPicked += (c, text, copied) =>
        {
            if (copied != false) Osd.ShowMessage("", copied is null ? text : L.F("{0} copiado", text), HexToBrushConverter.FromRgb(c));
            else Osd.ShowMessage("\uE7BA", ClipboardHelper.FailedMessage);
        };
        TextExtractor.TextExtracted += text =>
        {
            if (Settings.App.TextExtractor.ShowNotification)
                Osd.ShowMessage("", text.Length > 60 ? L.F("Texto copiado ({0} caracteres)", text.Length) : L.F("Copiado: {0}", text));
        };
        TextExtractor.Failed += msg => Osd.ShowMessage("", msg);
        Brightness.HotkeyChanged += (v, label) => Osd.ShowLevel("", label, v);
        Awake.Changed += UpdateTooltip;
        Taskbar.StateChanged += UpdateTooltip;
        Audio.Switched += OnAudioSwitched;
        Audio.Failed += msg => Osd.ShowMessage("\uE7BA", msg);
        Audio.DefaultChanged += UpdateTooltip;
        Audio.Start();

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
        Hotkeys.Register(L.T("Selector de color"), s.ColorPicker.Hotkey, () => _ = ColorPicker.PickAsync());
        Hotkeys.Register(L.T("Extraer texto"), s.TextExtractor.Hotkey, () => _ = TextExtractor.ExtractAsync());
        Hotkeys.Register(L.T("Subir brillo"), s.Brightness.HotkeyUp, () => Brightness.Step(+1));
        Hotkeys.Register(L.T("Bajar brillo"), s.Brightness.HotkeyDown, () => Brightness.Step(-1));
        Hotkeys.Register(L.T("Mantener despierto"), s.Awake.Hotkey, () =>
        {
            Awake.Toggle();
            Osd.ShowMessage("", Awake.IsActive ? L.T("Mantener despierto") + ": " + Awake.Describe() : L.T("Mantener despierto: apagado"));
        });
        foreach (var preset in s.Brightness.Presets)
        {
            var p = preset;
            Hotkeys.Register(L.F("Nivel «{0}»", p.Name), p.Hotkey, () => Brightness.ApplyPreset(p, fromHotkey: true));
        }

        var a = s.Audio;
        Hotkeys.Register(L.T("Siguiente salida de audio"), a.Playback.NextHotkey, () => Audio.Cycle(AudioFlow.Playback, +1));
        Hotkeys.Register(L.T("Siguiente entrada de audio"), a.Recording.NextHotkey, () => Audio.Cycle(AudioFlow.Recording, +1));
        if (a.EnablePrevious)
        {
            Hotkeys.Register(L.T("Salida de audio anterior"), a.Playback.PreviousHotkey, () => Audio.Cycle(AudioFlow.Playback, -1));
            Hotkeys.Register(L.T("Entrada de audio anterior"), a.Recording.PreviousHotkey, () => Audio.Cycle(AudioFlow.Recording, -1));
        }
        if (a.EnableDirectHotkeys)
        {
            foreach (var entry in a.Devices.Where(d => !string.IsNullOrWhiteSpace(d.Hotkey)))
            {
                var id = entry.Id;
                Hotkeys.Register($"Audio: {(string.IsNullOrWhiteSpace(entry.Alias) ? entry.Name : entry.Alias)}", entry.Hotkey,
                    () => Audio.SwitchTo(id, AudioSwitchSource.Hotkey));
            }
        }

        Hotkeys.NotifyChanged();

        var conflicts = string.Join(", ", Hotkeys.Conflicts);
        if (conflicts == _notifiedConflicts) return; // no repetir el aviso en cada guardado
        _notifiedConflicts = conflicts;
        if (Hotkeys.Conflicts.Count > 0)
            Notify(L.T("Atajos en uso"), L.F("No se pudieron registrar: {0}. ¿Sigue abierto PowerToys u otra app?", string.Join(", ", Hotkeys.Conflicts)), TrayIcon.Kind.Warning, () => ShowSettings("general"));
    }

    private void OnAppSettingsChanged()
    {
        RegisterHotkeys();
        AutoStart.Apply(Settings.App.General.StartWithWindows);
        UpdateTooltip();
    }

    // ------------------------------------------------------------------ audio

    private void OnAudioSwitched(AudioSwitchInfo info)
    {
        var a = Settings.App.Audio;
        // Desde el flyout o la configuración el cambio ya se ve en pantalla.
        if (!a.ShowNotification || info.Source is AudioSwitchSource.Flyout or AudioSwitchSource.Settings) return;
        DeviceToast.Show(info, info.Device is null ? "" : Audio.DisplayName(info.Device), a);
    }

    // ------------------------------------------------------------------ tray

    private void OnTrayEvent(int evt, int x, int y)
    {
        switch (evt)
        {
            case TrayIcon.NIN_SELECT:
            case TrayIcon.NIN_KEYSELECT:
                // El segundo clic de un doble clic puede llegar también como NIN_SELECT: no reabrir el panel.
                if (DateTime.UtcNow < _ignoreSelectUntil) break;
                ToggleFlyout(x, y);
                break;
            case Native.WM_LBUTTONDBLCLK:
                // El primer clic ya abrió el panel: se cierra y se abre la configuración.
                _ignoreSelectUntil = DateTime.UtcNow.AddMilliseconds(500);
                _flyout?.HideFlyout();
                ShowSettings();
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
        const int AudioBase = 1000, MuteOut = 1998, MuteIn = 1999, PresetBase = 2000;
        var menu = Native.CreatePopupMenu();
        var audioItems = new List<string>();
        try
        {
            Native.AppendMenu(menu, Native.MF_STRING, (UIntPtr)Open, L.T("Abrir Prisma"));
            Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            var presets = Settings.App.Brightness.Presets.ToList();
            if (presets.Count > 0)
            {
                // Niveles de brillo, con el que coincide con el brillo actual marcado (igual que en el panel).
                var sub = Native.CreatePopupMenu();
                var current = Brightness.CurrentPreset();
                for (var i = 0; i < presets.Count; i++)
                    Native.AppendMenu(sub, Native.MF_STRING | (presets[i] == current ? Native.MF_CHECKED : 0), (UIntPtr)(PresetBase + i),
                        presets[i].Name + (string.IsNullOrWhiteSpace(presets[i].Hotkey) ? "" : "\t" + presets[i].Hotkey));
                Native.AppendMenu(menu, Native.MF_POPUP, (UIntPtr)(ulong)sub, L.T("Brillo"));
                Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            }
            if (Settings.App.Audio.ShowInTray)
            {
                foreach (var (flow, label, muteId) in new[] { (AudioFlow.Playback, L.T("Salida de audio"), MuteOut), (AudioFlow.Recording, L.T("Entrada de audio"), MuteIn) })
                {
                    var sub = Native.CreatePopupMenu();
                    var current = Audio.DefaultId(flow);
                    var muted = Audio.IsMuteStepActive(flow);
                    var before = audioItems.Count;
                    foreach (var d in Audio.QuickList(flow))
                    {
                        var check = !muted && string.Equals(d.Id, current, StringComparison.OrdinalIgnoreCase) ? Native.MF_CHECKED : 0;
                        var gray = Settings.App.Audio.SkipDisconnected && !d.IsActive ? Native.MF_GRAYED : 0;
                        Native.AppendMenu(sub, Native.MF_STRING | check | gray, (UIntPtr)(AudioBase + audioItems.Count),
                            Audio.DisplayName(d) + (d.IsActive ? "" : $"  ({d.StateLabel.ToLowerInvariant()})"));
                        audioItems.Add(d.Id);
                    }
                    if (Settings.App.Audio.For(flow).MuteStep)
                    {
                        Native.AppendMenu(sub, Native.MF_SEPARATOR, UIntPtr.Zero, null);
                        Native.AppendMenu(sub, Native.MF_STRING | (muted ? Native.MF_CHECKED : 0), (UIntPtr)muteId,
                            flow == AudioFlow.Playback ? L.T("Silencio") : L.T("Micrófono silenciado"));
                    }
                    if (audioItems.Count == before && !Settings.App.Audio.For(flow).MuteStep)
                        Native.AppendMenu(sub, Native.MF_STRING | Native.MF_GRAYED, UIntPtr.Zero, L.T("Sin dispositivos"));
                    Native.AppendMenu(menu, Native.MF_POPUP, (UIntPtr)(ulong)sub, label);
                }
                Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            }
            Native.AppendMenu(menu, Native.MF_STRING, (UIntPtr)Color, L.T("Selector de color") + "\t" + Settings.App.ColorPicker.Hotkey);
            Native.AppendMenu(menu, Native.MF_STRING, (UIntPtr)Text, L.T("Extraer texto") + "\t" + Settings.App.TextExtractor.Hotkey);
            Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            Native.AppendMenu(menu, Native.MF_STRING | (Taskbar.IsRunning ? Native.MF_CHECKED : 0), (UIntPtr)Bar, L.T("Barra de tareas personalizada"));
            Native.AppendMenu(menu, Native.MF_STRING | (Awake.IsActive ? Native.MF_CHECKED : 0), (UIntPtr)Awake_, L.T("Mantener despierto"));
            Native.AppendMenu(menu, Native.MF_SEPARATOR, UIntPtr.Zero, null);
            Native.AppendMenu(menu, Native.MF_STRING, (UIntPtr)Exit, L.T("Salir"));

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
                case MuteOut: Audio.Mute(AudioFlow.Playback, AudioSwitchSource.Tray); break;
                case MuteIn: Audio.Mute(AudioFlow.Recording, AudioSwitchSource.Tray); break;
                case >= PresetBase when cmd - PresetBase < presets.Count:
                    Brightness.ApplyPreset(presets[cmd - PresetBase]);
                    break;
                case >= AudioBase when cmd - AudioBase < audioItems.Count:
                    Audio.SwitchTo(audioItems[cmd - AudioBase], AudioSwitchSource.Tray);
                    break;
            }
        }
        finally { Native.DestroyMenu(menu); }
    }

    private void UpdateTooltip()
    {
        var parts = new List<string> { "Prisma" };
        if (Taskbar.IsRunning && Taskbar.Tap.ActiveIssue is not null) parts.Add(L.T("⚠ barra: revisar reporte"));
        if (Awake.IsActive) parts.Add(L.T("despierto") + " " + Awake.Describe().ToLowerInvariant());
        var text = string.Join(" · ", parts);

        if (Settings.App.Audio.ShowInTooltip)
        {
            string Line(AudioFlow flow, string label) =>
                Audio.IsMuteStepActive(flow) ? $"{label}: {L.T("silenciado")}"
                : Audio.Default(flow) is { } d ? $"{label}: {Audio.DisplayName(d)}" : "";
            var lines = new[] { Line(AudioFlow.Playback, L.T("Salida")), Line(AudioFlow.Recording, L.T("Entrada")) }.Where(l => l.Length > 0);
            foreach (var line in lines)
                text += "\n" + (line.Length > 60 ? line[..59] + "…" : line);
        }
        Tray.SetTooltip(text);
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
                L.T("Se generó un reporte para revisar el código. Clic para abrirlo."), kind,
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
        Audio.Dispose();
        Tray.Dispose();
        Settings.Dispose();
        Host.Dispose();
    }
}
