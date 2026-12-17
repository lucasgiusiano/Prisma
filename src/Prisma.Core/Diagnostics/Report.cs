using System.Text;
using System.Text.Json;

namespace Prisma.Core.Diagnostics;

public enum ReportSeverity { Info, Warning, Error }

/// <summary>
/// Reporte de diagnóstico. Se genera cuando algo que depende de detalles internos de Windows
/// deja de funcionar (típicamente después de una actualización), para revisar el código.
/// </summary>
public sealed class Report
{
    public string Id { get; init; } = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6];
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public ReportSeverity Severity { get; init; } = ReportSeverity.Warning;
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    /// <summary>Qué revisar en el código para arreglarlo.</summary>
    public string? Hint { get; init; }
    public Dictionary<string, string> Environment { get; init; } = new();
    public Dictionary<string, string> Details { get; init; } = new();
    public Dictionary<string, string> Attachments { get; init; } = new();
    public string? FilePath { get; set; }

    /// <summary>Un mismo problema se notifica una sola vez por build de Windows.</summary>
    public string Signature => $"{Kind}|{Environment.GetValueOrDefault("windows.build", "?")}";

    public string ToMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# [{Severity}] {Title}");
        sb.AppendLine();
        sb.AppendLine($"- **Tipo:** `{Kind}`");
        sb.AppendLine($"- **Fecha:** {CreatedAt:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- **Id:** `{Id}`");
        sb.AppendLine();
        sb.AppendLine("## Resumen");
        sb.AppendLine(Summary);
        if (!string.IsNullOrWhiteSpace(Hint))
        {
            sb.AppendLine();
            sb.AppendLine("## Dónde mirar");
            sb.AppendLine(Hint);
        }
        AppendTable(sb, "Entorno", Environment);
        AppendTable(sb, "Detalles", Details);
        foreach (var (name, content) in Attachments)
        {
            sb.AppendLine();
            sb.AppendLine($"## {name}");
            sb.AppendLine("```");
            sb.AppendLine(content.TrimEnd());
            sb.AppendLine("```");
        }
        return sb.ToString();
    }

    private static void AppendTable(StringBuilder sb, string title, Dictionary<string, string> data)
    {
        if (data.Count == 0) return;
        sb.AppendLine();
        sb.AppendLine($"## {title}");
        sb.AppendLine("| Clave | Valor |");
        sb.AppendLine("|---|---|");
        foreach (var (k, v) in data)
            sb.AppendLine($"| {k} | `{v.Replace("|", "\\|").Replace("\n", " ")}` |");
    }

    /// <summary>URL de "nuevo issue" con título y cuerpo pre-cargados (sin adjuntos largos).</summary>
    public string BuildIssueUrl(string repositoryUrl)
    {
        var body = new StringBuilder();
        body.AppendLine($"**Tipo:** `{Kind}`  ");
        body.AppendLine($"**Severidad:** {Severity}  ");
        body.AppendLine();
        body.AppendLine(Summary);
        body.AppendLine();
        foreach (var (k, v) in Environment) body.AppendLine($"- {k}: `{v}`");
        foreach (var (k, v) in Details) body.AppendLine($"- {k}: `{v}`");
        body.AppendLine();
        body.AppendLine($"_Adjuntar el archivo `{Path.GetFileName(FilePath ?? Id + ".md")}` (tiene el volcado completo)._");

        var text = body.ToString();
        if (text.Length > 5000) text = text[..5000];
        return $"{repositoryUrl.TrimEnd('/')}/issues/new?labels=report&title={Uri.EscapeDataString($"[report] {Title}")}&body={Uri.EscapeDataString(text)}";
    }
}

public sealed record ReportInfo(string Path, string Title, ReportSeverity Severity, DateTime CreatedAt, string Kind);

public sealed class ReportStore
{
    private readonly string _dir;
    private readonly string _indexPath;
    private readonly HashSet<string> _signatures;
    private readonly object _gate = new();

    public ReportStore(string directory)
    {
        _dir = directory;
        Directory.CreateDirectory(_dir);
        _indexPath = System.IO.Path.Combine(_dir, ".signatures.json");
        _signatures = LoadSignatures(_indexPath);
    }

    /// <summary>
    /// Firmas de los problemas ya notificados. Si el archivo está dañado se aparta (.broken) y se empieza de
    /// cero: lo peor que pasa es volver a avisar una vez. Antes, la excepción frenaba el arranque de Prisma.
    /// </summary>
    private static HashSet<string> LoadSignatures(string path)
    {
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(path)) ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Reportes: {System.IO.Path.GetFileName(path)} no se pudo leer ({ex.Message}); se empieza de cero");
            try { File.Move(path, path + ".broken", overwrite: true); } catch { }
            return new();
        }
    }

    public string DirectoryPath => _dir;

    /// <summary>Guarda el reporte. Devuelve true si es nuevo para este build (hay que notificar).</summary>
    public bool Save(Report report)
    {
        lock (_gate)
        {
            var name = $"{report.CreatedAt:yyyy-MM-dd_HHmmss}_{report.Kind.Replace('.', '-')}.md";
            report.FilePath = System.IO.Path.Combine(_dir, name);
            File.WriteAllText(report.FilePath, report.ToMarkdown());
            var meta = new ReportMeta(report.Title, report.Severity, report.CreatedAt, report.Kind);
            File.WriteAllText(report.FilePath + ".meta", JsonSerializer.Serialize(meta));

            var isNew = _signatures.Add(report.Signature);
            if (isNew) File.WriteAllText(_indexPath, JsonSerializer.Serialize(_signatures));
            return isNew;
        }
    }

    public IReadOnlyList<ReportInfo> List()
    {
        var list = new List<ReportInfo>();
        foreach (var meta in System.IO.Directory.EnumerateFiles(_dir, "*.md.meta"))
        {
            try
            {
                var m = JsonSerializer.Deserialize<ReportMeta>(File.ReadAllText(meta));
                var md = meta[..^5];
                if (m is not null && File.Exists(md))
                    list.Add(new ReportInfo(md, m.Title, m.Severity, m.CreatedAt, m.Kind));
            }
            catch (JsonException) { }
        }
        return list.OrderByDescending(r => r.CreatedAt).ToList();
    }

    public void Delete(ReportInfo info)
    {
        File.Delete(info.Path);
        File.Delete(info.Path + ".meta");
    }

    /// <summary>Permite volver a notificar problemas ya vistos (por ejemplo, después de arreglarlos).</summary>
    public void ResetSignatures()
    {
        lock (_gate)
        {
            _signatures.Clear();
            File.Delete(_indexPath);
        }
    }

    private sealed record ReportMeta(string Title, ReportSeverity Severity, DateTime CreatedAt, string Kind);
}
