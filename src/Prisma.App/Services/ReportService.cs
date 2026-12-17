using System.Diagnostics;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;

namespace Prisma.App.Services;

/// <summary>
/// Crea, guarda y notifica reportes de diagnóstico. Cada problema se notifica una sola vez
/// por build de Windows (después solo se registra en el log y en la página de Diagnóstico).
/// </summary>
public sealed class ReportService
{
    private readonly ReportStore _store;
    private readonly DiagnosticsSettings _settings;

    public event Action<Report, bool>? ReportCreated; // (reporte, esNuevo)

    public ReportService(DiagnosticsSettings settings)
    {
        _settings = settings;
        _store = new ReportStore(AppEnvironment.ReportsDir);
    }

    public string Directory => _store.DirectoryPath;
    public string RepositoryUrl => string.IsNullOrWhiteSpace(_settings.RepositoryUrl) ? AppEnvironment.CompiledRepositoryUrl : _settings.RepositoryUrl!;
    public bool HasRepository => !string.IsNullOrWhiteSpace(RepositoryUrl) && !RepositoryUrl.Contains("/OWNER/");

    public IReadOnlyList<ReportInfo> List() => _store.List();
    public void Delete(ReportInfo r) => _store.Delete(r);
    public void ResetSignatures() => _store.ResetSignatures();

    public Report Create(string kind, string title, string summary, ReportSeverity severity,
        string? hint = null,
        Dictionary<string, string>? details = null,
        Dictionary<string, string>? attachments = null,
        bool includeLog = true)
    {
        var report = new Report
        {
            Kind = kind,
            Title = title,
            Summary = summary,
            Severity = severity,
            Hint = hint,
            Environment = AppEnvironment.Describe(),
            Details = details ?? new(),
            Attachments = attachments ?? new(),
        };
        if (_settings.LastGoodWindowsBuild is { } good && good != AppEnvironment.WindowsBuild)
            report.Details["windows.last_good_build"] = good;
        if (includeLog)
            report.Attachments["Log (últimas líneas)"] = string.Join(Environment.NewLine, Log.GetTail());

        var isNew = _store.Save(report);
        Log.Warn($"Reporte {(isNew ? "nuevo" : "repetido")}: {kind} → {report.FilePath}");
        ReportCreated?.Invoke(report, isNew);
        return report;
    }

    public static void Open(string path)
    {
        // Lo abre un programa de afuera: en la versión de la Store necesita la ruta real (ver ShellPath).
        try { Process.Start(new ProcessStartInfo(AppEnvironment.ShellPath(path)) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("No se pudo abrir " + path, ex); }
    }

    public void OpenIssue(Report report)
    {
        if (!HasRepository) return;
        Open(report.BuildIssueUrl(RepositoryUrl));
    }

    public void OpenIssue(ReportInfo info)
    {
        if (!HasRepository) return;
        var title = Uri.EscapeDataString($"[report] {info.Title}");
        var body = Uri.EscapeDataString($"**Tipo:** `{info.Kind}`\n\n_Adjuntar `{Path.GetFileName(info.Path)}`._");
        Open($"{RepositoryUrl.TrimEnd('/')}/issues/new?labels=report&title={title}&body={body}");
    }
}
