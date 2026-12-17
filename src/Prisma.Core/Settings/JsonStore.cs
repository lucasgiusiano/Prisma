using System.Text.Json;
using System.Text.Json.Serialization;

namespace Prisma.Core.Settings;

public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <param name="onBroken">Si el archivo estaba dañado: recibe la ruta de la copia (.broken), para avisar.</param>
    public static T LoadOrCreate<T>(string path, Func<T> factory, string? header = null, Action<string>? onBroken = null) where T : class
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? factory();
        }
        catch (JsonException)
        {
            // Archivo corrupto: se guarda una copia y se arranca con valores por defecto.
            File.Copy(path, path + ".broken", overwrite: true);
            onBroken?.Invoke(path + ".broken");
        }

        var value = factory();
        Save(path, value, header);
        return value;
    }

    public static T? TryLoad<T>(string path) where T : class =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static void Save<T>(string path, T value, string? header = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = Serialize(value);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, header is null ? json : header + Environment.NewLine + json);
        File.Move(tmp, path, overwrite: true);
    }
}
