namespace Prisma.Core.Settings;

public sealed class AppSettings
{
    public GeneralSettings General { get; set; } = new();
    public TaskbarModuleSettings Taskbar { get; set; } = new();
    public BrightnessSettings Brightness { get; set; } = new();
    public ColorPickerSettings ColorPicker { get; set; } = new();
    public TextExtractorSettings TextExtractor { get; set; } = new();
    public AwakeSettings Awake { get; set; } = new();
    public AudioSettings Audio { get; set; } = new();
    public DiagnosticsSettings Diagnostics { get; set; } = new();
}

public sealed class GeneralSettings
{
    public bool StartWithWindows { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool FirstRunCompleted { get; set; }
    /// <summary>Panel rápido: todo junto o con pestañas.</summary>
    public FlyoutLayout FlyoutLayout { get; set; } = FlyoutLayout.Combined;
    /// <summary>Última pestaña abierta del panel (brightness, audio, tools).</summary>
    public string FlyoutTab { get; set; } = "brightness";
    /// <summary>Idioma de la interfaz (es, en, pt-BR…). Vacío: el de Windows. Se aplica al reiniciar.</summary>
    public string Language { get; set; } = "";
}

public enum FlyoutLayout
{
    Combined,
    Tabs,
}

public sealed class TaskbarModuleSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Inyectar ExplorerTAP en Windows 11 (necesario para transparencia real).</summary>
    public bool UseExplorerTap { get; set; } = true;
    /// <summary>Re-aplicación periódica de seguridad, en ms.</summary>
    public int ReapplyIntervalMs { get; set; } = 1500;
}

public sealed class BrightnessSettings
{
    public int Step { get; set; } = 10;
    public string? HotkeyUp { get; set; }
    public string? HotkeyDown { get; set; }
    public List<BrightnessPreset> Presets { get; set; } =
    [
        new() { Name = "Día", Global = 80 },
        new() { Name = "Noche", Global = 25 },
    ];
    public bool ScheduleEnabled { get; set; }
    public List<BrightnessScheduleEntry> Schedule { get; set; } =
    [
        new() { Time = "08:00", Preset = "Día" },
        new() { Time = "20:30", Preset = "Noche" },
    ];
    /// <summary>Monitores ocultos en el flyout (por Id).</summary>
    public List<string> HiddenMonitors { get; set; } = new();
}

/// <summary>Brillo a aplicar: el mismo para todos (Global) o por monitor (PerMonitor tiene prioridad).</summary>
public interface IBrightnessValues
{
    int? Global { get; set; }
    Dictionary<string, int> PerMonitor { get; set; }
}

public static class BrightnessValuesExtensions
{
    public static int? ValueFor(this IBrightnessValues v, string monitorId) =>
        v.PerMonitor.TryGetValue(monitorId, out var x) ? x : v.Global;

    public static bool HasValues(this IBrightnessValues v) => v.Global is not null || v.PerMonitor.Count > 0;

    public static void CopyValuesFrom(this IBrightnessValues target, IBrightnessValues source)
    {
        target.Global = source.Global;
        target.PerMonitor = new Dictionary<string, int>(source.PerMonitor);
    }
}

public sealed class BrightnessPreset : IBrightnessValues
{
    public string Name { get; set; } = "Preset";
    /// <summary>Valor para todos los monitores que no tengan valor propio.</summary>
    public int? Global { get; set; }
    /// <summary>Valores por monitor (Id → 0-100).</summary>
    public Dictionary<string, int> PerMonitor { get; set; } = new();
    public string? Hotkey { get; set; }

    public int? ValueFor(string monitorId) => BrightnessValuesExtensions.ValueFor(this, monitorId);
}

public enum ScheduleTarget
{
    /// <summary>Aplica un nivel guardado (por nombre).</summary>
    Preset,
    /// <summary>Aplica el brillo guardado en el propio horario.</summary>
    Custom,
}

public sealed class BrightnessScheduleEntry : IBrightnessValues
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    /// <summary>HH:mm</summary>
    public string Time { get; set; } = "08:00";
    /// <summary>Días en que corre. Vacío = todos los días.</summary>
    public List<DayOfWeek> Days { get; set; } = new();
    public ScheduleTarget Target { get; set; } = ScheduleTarget.Preset;
    /// <summary>Nombre del nivel (si Target = Preset).</summary>
    public string Preset { get; set; } = "";
    /// <summary>Si Target = Custom.</summary>
    public int? Global { get; set; }
    /// <summary>Si Target = Custom.</summary>
    public Dictionary<string, int> PerMonitor { get; set; } = new();

    public bool RunsOn(DayOfWeek day) => Days.Count == 0 || Days.Contains(day);
}

public sealed class ColorPickerSettings
{
    public string Hotkey { get; set; } = "Win+Shift+C";
    public string DefaultFormat { get; set; } = "HEX";
    public int HistorySize { get; set; } = 16;
    public List<string> History { get; set; } = new();
}

public sealed class TextExtractorSettings
{
    public string Hotkey { get; set; } = "Win+Shift+E";
    /// <summary>Tag BCP-47 (ej. "es-UY") o null para usar los idiomas del perfil.</summary>
    public string? Language { get; set; }
    public bool ShowNotification { get; set; } = true;
}

public sealed class AwakeSettings
{
    public string? Hotkey { get; set; }
    public bool KeepDisplayOn { get; set; } = true;
    /// <summary>0 = indefinido.</summary>
    public int DefaultMinutes { get; set; }
}

public sealed class DiagnosticsSettings
{
    /// <summary>Si está vacío se usa la URL compilada en el ensamblado.</summary>
    public string? RepositoryUrl { get; set; }
    public bool NotifyOnReport { get; set; } = true;
    /// <summary>Último build de Windows en el que la barra funcionó bien.</summary>
    public string? LastGoodWindowsBuild { get; set; }
}
