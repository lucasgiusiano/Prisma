using System.Windows.Threading;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;
using Prisma.Core.Taskbar;

namespace Prisma.App.Services;

/// <summary>
/// Dueño de settings.json y taskbar.json. Los objetos son compartidos por referencia:
/// la UI los edita directamente y este servicio detecta cambios, guarda y avisa.
/// taskbar.json además se vigila en disco (para "Editar JSON" a mano, como TranslucentTB).
/// </summary>
public sealed class SettingsService : IDisposable
{
    private const string TaskbarHeader = "// Mismo formato que TranslucentTB: https://TranslucentTB.github.io/config";

    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _reloadDebounce;
    private FileSystemWatcher? _watcher;
    private string _lastAppJson;
    private string _lastTaskbarJson;
    private DateTime _ignoreWatcherUntil;

    public AppSettings App { get; }
    public TaskbarConfig Taskbar { get; private set; }

    /// <summary>Cambió settings.json (desde la UI).</summary>
    public event Action? AppChanged;
    /// <summary>Cambió la config de la barra (UI o archivo externo).</summary>
    public event Action? TaskbarChanged;

    /// <summary>Copias (.broken) de los archivos que estaban dañados al arrancar y se reemplazaron por los valores por defecto.</summary>
    public List<string> BrokenFiles { get; } = new();

    public SettingsService()
    {
        App = JsonStore.LoadOrCreate(AppEnvironment.SettingsPath, () => new AppSettings(), onBroken: BrokenFiles.Add);
        Taskbar = JsonStore.LoadOrCreate(AppEnvironment.TaskbarConfigPath, () => new TaskbarConfig(), TaskbarHeader, BrokenFiles.Add);
        _lastAppJson = JsonStore.Serialize(App);
        _lastTaskbarJson = JsonStore.Serialize(Taskbar);

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _pollTimer.Tick += (_, _) => Flush();

        _reloadDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _reloadDebounce.Tick += (_, _) => { _reloadDebounce.Stop(); ReloadTaskbarFromDisk(); };

        StartWatcher();
    }

    /// <summary>Mientras la ventana de configuración está abierta se compara periódicamente.</summary>
    public void BeginEditing() => _pollTimer.Start();

    public void EndEditing()
    {
        _pollTimer.Stop();
        Flush();
    }

    /// <summary>Guarda si algo cambió y dispara los eventos correspondientes.</summary>
    public void Flush()
    {
        var appJson = JsonStore.Serialize(App);
        if (appJson != _lastAppJson)
        {
            _lastAppJson = appJson;
            Save(AppEnvironment.SettingsPath, App);
            AppChanged?.Invoke();
        }

        var tbJson = JsonStore.Serialize(Taskbar);
        if (tbJson != _lastTaskbarJson)
        {
            _lastTaskbarJson = tbJson;
            if (!Taskbar.DisableSaving)
            {
                _ignoreWatcherUntil = DateTime.UtcNow.AddSeconds(1);
                Save(AppEnvironment.TaskbarConfigPath, Taskbar, TaskbarHeader);
            }
            TaskbarChanged?.Invoke();
        }
    }

    public void ReplaceTaskbar(TaskbarConfig config)
    {
        Taskbar = config;
        _lastTaskbarJson = "";
        Flush();
    }

    private static void Save<T>(string path, T value, string? header = null)
    {
        try { JsonStore.Save(path, value, header); }
        catch (Exception ex) { Log.Error("No se pudo guardar " + path, ex); }
    }

    private void StartWatcher()
    {
        try
        {
            _watcher = new FileSystemWatcher(Path.GetDirectoryName(AppEnvironment.TaskbarConfigPath)!, Path.GetFileName(AppEnvironment.TaskbarConfigPath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += OnFileChanged;
            _watcher.Created += OnFileChanged;
            _watcher.Renamed += OnFileChanged;
        }
        catch (Exception ex) { Log.Error("FileSystemWatcher", ex); }
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (DateTime.UtcNow < _ignoreWatcherUntil) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { _reloadDebounce.Stop(); _reloadDebounce.Start(); });
    }

    private void ReloadTaskbarFromDisk()
    {
        try
        {
            var cfg = JsonStore.TryLoad<TaskbarConfig>(AppEnvironment.TaskbarConfigPath);
            if (cfg is null) return;
            var json = JsonStore.Serialize(cfg);
            if (json == _lastTaskbarJson) return;
            Taskbar = cfg;
            _lastTaskbarJson = json;
            Log.Info("taskbar.json recargado desde disco");
            TaskbarChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Warn("taskbar.json inválido, se mantiene la config anterior: " + ex.Message);
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        Flush();
    }
}
