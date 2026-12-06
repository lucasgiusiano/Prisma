using System.Text.Json;
using System.Text.Json.Serialization;

namespace Prisma.Core.Taskbar;

/// <summary>Mismos valores que TranslucentTB.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AccentType>))]
public enum AccentType
{
    [JsonStringEnumMemberName("normal")] Normal,
    [JsonStringEnumMemberName("opaque")] Opaque,
    [JsonStringEnumMemberName("clear")] Clear,
    [JsonStringEnumMemberName("blur")] Blur,
    [JsonStringEnumMemberName("acrylic")] Acrylic,
}

public class TaskbarAppearance
{
    [JsonPropertyName("accent")] public AccentType Accent { get; set; } = AccentType.Clear;
    [JsonPropertyName("color")] public string Color { get; set; } = "#00000000";
    [JsonPropertyName("show_peek")] public bool ShowPeek { get; set; } = true;
    [JsonPropertyName("show_line")] public bool ShowLine { get; set; }
    [JsonPropertyName("blur_radius")] public double BlurRadius { get; set; } = 9.0;

    /// <summary>Propiedades desconocidas: se conservan al guardar.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public TaskbarAppearance Clone() => (TaskbarAppearance)MemberwiseClone();
}

public class OptionalTaskbarAppearance : TaskbarAppearance
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
}

public sealed class RuleSet : OptionalTaskbarAppearance
{
    /// <summary>Apariencia cuando la ventana que matchea no está en primer plano.</summary>
    [JsonPropertyName("inactive")] public TaskbarAppearance? Inactive { get; set; }
}

public sealed class RuleCollection
{
    [JsonPropertyName("window_class")] public Dictionary<string, RuleSet> WindowClass { get; set; } = new();
    [JsonPropertyName("window_title")] public Dictionary<string, RuleSet> WindowTitle { get; set; } = new();
    [JsonPropertyName("process_name")] public Dictionary<string, RuleSet> ProcessName { get; set; } = new();

    [JsonIgnore] public bool IsEmpty => WindowClass.Count == 0 && WindowTitle.Count == 0 && ProcessName.Count == 0;
}

public sealed class WindowStateAppearance : OptionalTaskbarAppearance
{
    [JsonPropertyName("rules")] public RuleCollection Rules { get; set; } = new();
}

public sealed class WindowFilter
{
    [JsonPropertyName("window_class")] public List<string> WindowClass { get; set; } = new();
    [JsonPropertyName("window_title")] public List<string> WindowTitle { get; set; } = new();
    [JsonPropertyName("process_name")] public List<string> ProcessName { get; set; } = new();
}

/// <summary>
/// Configuración de la barra de tareas. Usa exactamente el esquema de TranslucentTB,
/// así se puede pegar/importar un settings.json de TranslucentTB tal cual.
/// </summary>
public sealed class TaskbarConfig
{
    [JsonPropertyName("$schema")] public string? Schema { get; set; } = "https://TranslucentTB.github.io/settings.schema.json";

    [JsonPropertyName("desktop_appearance")]
    public TaskbarAppearance DesktopAppearance { get; set; } = new() { Accent = AccentType.Clear, ShowPeek = false };

    [JsonPropertyName("visible_window_appearance")]
    public WindowStateAppearance VisibleWindowAppearance { get; set; } = new() { Accent = AccentType.Clear };

    [JsonPropertyName("maximized_window_appearance")]
    public WindowStateAppearance MaximizedWindowAppearance { get; set; } = new() { Accent = AccentType.Blur };

    [JsonPropertyName("start_opened_appearance")]
    public OptionalTaskbarAppearance StartOpenedAppearance { get; set; } = new() { Accent = AccentType.Blur };

    [JsonPropertyName("search_opened_appearance")]
    public OptionalTaskbarAppearance SearchOpenedAppearance { get; set; } = new() { Accent = AccentType.Blur };

    [JsonPropertyName("task_view_opened_appearance")]
    public OptionalTaskbarAppearance TaskViewOpenedAppearance { get; set; } = new() { Accent = AccentType.Blur, ShowPeek = false };

    [JsonPropertyName("battery_saver_appearance")]
    public OptionalTaskbarAppearance BatterySaverAppearance { get; set; } = new() { Enabled = false, Accent = AccentType.Opaque };

    [JsonPropertyName("ignored_windows")]
    public WindowFilter IgnoredWindows { get; set; } = new();

    [JsonPropertyName("disable_saving")] public bool DisableSaving { get; set; }
    [JsonPropertyName("verbosity")] public string Verbosity { get; set; } = "warn";

    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
