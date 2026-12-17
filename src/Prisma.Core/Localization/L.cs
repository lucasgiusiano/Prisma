using System.Globalization;
using System.Text.Json;

namespace Prisma.Core.Localization;

/// <summary>Un idioma de la interfaz: código (el del archivo de traducción) y nombre en ese idioma.</summary>
public sealed record UiLanguage(string Code, string NativeName);

/// <summary>
/// Traducción de la interfaz al estilo gettext: el texto en español es la clave. Cada idioma tiene un
/// JSON embebido (<c>Localization/xx.json</c>) que asocia el texto en español con su traducción.
/// Lo que falta en un idioma se muestra en español. Logs y reportes no se traducen: son para el desarrollador.
/// </summary>
public static class L
{
    public const string Base = "es";

    /// <summary>Idiomas disponibles, el de base primero.</summary>
    public static IReadOnlyList<UiLanguage> Languages { get; } =
    [
        new("es", "Español"),
        new("en", "English"),
        new("pt-BR", "Português (Brasil)"),
        new("fr", "Français"),
        new("de", "Deutsch"),
        new("it", "Italiano"),
        new("zh-Hans", "中文（简体）"),
        new("ja", "日本語"),
        new("ru", "Русский"),
    ];

    private static IReadOnlyDictionary<string, string> _catalog = new Dictionary<string, string>();

    /// <summary>Código del idioma en uso.</summary>
    public static string Current { get; private set; } = Base;

    /// <summary>Cultura del idioma en uso, para fechas y números.</summary>
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Current);

    /// <summary>
    /// Elige el idioma: el de la configuración si es uno disponible; si está vacío («Automático»), el de
    /// Windows si se parece a uno disponible; si no, inglés (es más probable que se entienda que el español).
    /// </summary>
    public static string Resolve(string? setting, string uiCulture)
    {
        if (!string.IsNullOrWhiteSpace(setting))
        {
            var fixedLang = Languages.FirstOrDefault(l => l.Code.Equals(setting, StringComparison.OrdinalIgnoreCase));
            if (fixedLang is not null) return fixedLang.Code;
        }
        var exact = Languages.FirstOrDefault(l => l.Code.Equals(uiCulture, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact.Code;
        var neutral = uiCulture.Split('-')[0];
        // pt-PT y otras variantes de portugués usan el de Brasil: es mejor que caer en inglés.
        var byPrefix = Languages.FirstOrDefault(l => l.Code.Split('-')[0].Equals(neutral, StringComparison.OrdinalIgnoreCase));
        return byPrefix?.Code ?? "en";
    }

    /// <summary>Carga el idioma desde los recursos embebidos de Prisma.Core.</summary>
    public static void Load(string code)
    {
        Current = code;
        if (code == Base) { _catalog = new Dictionary<string, string>(); return; }
        var asm = typeof(L).Assembly;
        using var stream = asm.GetManifestResourceStream($"Prisma.Core.Localization.{code}.json");
        _catalog = stream is null ? new Dictionary<string, string>() : Parse(stream);
    }

    /// <summary>Carga un catálogo ya armado (para los tests).</summary>
    public static void Load(string code, IReadOnlyDictionary<string, string> catalog)
    {
        Current = code;
        _catalog = catalog;
    }

    public static Dictionary<string, string> Parse(Stream json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();

    /// <summary>Traduce un texto. Sin traducción, devuelve el texto en español.</summary>
    public static string T(string text) =>
        _catalog.TryGetValue(text, out var tr) && !string.IsNullOrEmpty(tr) ? tr : text;

    /// <summary>Traduce un formato (<c>{0}</c>, <c>{1}</c>…) y lo completa. Si la traducción está mal formada, usa el español.</summary>
    public static string F(string format, params object?[] args)
    {
        var culture = CultureInfo.CurrentCulture;
        try { return string.Format(culture, T(format), args); }
        catch (FormatException) { return string.Format(culture, format, args); }
    }
}
