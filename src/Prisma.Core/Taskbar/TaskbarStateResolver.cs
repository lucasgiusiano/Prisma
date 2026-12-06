namespace Prisma.Core.Taskbar;

public sealed record WindowSnapshot(
    string ClassName,
    string Title,
    string ProcessName,
    bool IsMaximized,
    bool IsForeground);

public enum ShellOverlay { None, Start, Search, TaskView }

public enum TaskbarState { Desktop, VisibleWindow, MaximizedWindow, StartOpened, SearchOpened, TaskViewOpened, BatterySaver }

public sealed record ResolvedAppearance(TaskbarState State, TaskbarAppearance Appearance, string? MatchedRule);

/// <summary>
/// Lógica pura (sin Win32) que decide qué apariencia corresponde a una barra de tareas.
/// Prioridad: overlays del shell → ahorro de batería → maximizada → visible → escritorio.
/// </summary>
public static class TaskbarStateResolver
{
    public static ResolvedAppearance Resolve(
        TaskbarConfig cfg,
        IReadOnlyList<WindowSnapshot> windowsOnMonitor,
        ShellOverlay overlay,
        bool batterySaver)
    {
        switch (overlay)
        {
            case ShellOverlay.Start when cfg.StartOpenedAppearance.Enabled:
                return new(TaskbarState.StartOpened, cfg.StartOpenedAppearance, null);
            case ShellOverlay.Search when cfg.SearchOpenedAppearance.Enabled:
                return new(TaskbarState.SearchOpened, cfg.SearchOpenedAppearance, null);
            case ShellOverlay.TaskView when cfg.TaskViewOpenedAppearance.Enabled:
                return new(TaskbarState.TaskViewOpened, cfg.TaskViewOpenedAppearance, null);
        }

        if (batterySaver && cfg.BatterySaverAppearance.Enabled)
            return new(TaskbarState.BatterySaver, cfg.BatterySaverAppearance, null);

        var windows = windowsOnMonitor.Where(w => !IsIgnored(cfg.IgnoredWindows, w)).ToList();

        if (cfg.MaximizedWindowAppearance.Enabled)
        {
            var maximized = windows.Where(w => w.IsMaximized).ToList();
            if (maximized.Count > 0)
            {
                var rule = MatchRule(cfg.MaximizedWindowAppearance.Rules, maximized);
                return rule ?? new(TaskbarState.MaximizedWindow, cfg.MaximizedWindowAppearance, null);
            }
        }

        if (cfg.VisibleWindowAppearance.Enabled && windows.Count > 0)
        {
            var rule = MatchRule(cfg.VisibleWindowAppearance.Rules, windows);
            return rule ?? new(TaskbarState.VisibleWindow, cfg.VisibleWindowAppearance, null);
        }

        return new(TaskbarState.Desktop, cfg.DesktopAppearance, null);
    }

    public static bool IsIgnored(WindowFilter filter, WindowSnapshot w) =>
        filter.WindowClass.Any(c => string.Equals(c, w.ClassName, StringComparison.OrdinalIgnoreCase)) ||
        filter.ProcessName.Any(p => string.Equals(p, w.ProcessName, StringComparison.OrdinalIgnoreCase)) ||
        filter.WindowTitle.Any(t => !string.IsNullOrEmpty(t) && w.Title.Contains(t, StringComparison.OrdinalIgnoreCase));

    private static ResolvedAppearance? MatchRule(RuleCollection rules, IReadOnlyList<WindowSnapshot> candidates)
    {
        if (rules.IsEmpty) return null;

        // Primero la ventana en primer plano, después el resto en orden Z.
        foreach (var w in candidates.OrderByDescending(w => w.IsForeground))
        {
            RuleSet? rule = null;
            string? key = null;

            if (rules.ProcessName.FirstOrDefault(kv => string.Equals(kv.Key, w.ProcessName, StringComparison.OrdinalIgnoreCase)) is { Value: not null } p)
                (rule, key) = (p.Value, $"process_name:{p.Key}");
            else if (rules.WindowClass.FirstOrDefault(kv => string.Equals(kv.Key, w.ClassName, StringComparison.OrdinalIgnoreCase)) is { Value: not null } c)
                (rule, key) = (c.Value, $"window_class:{c.Key}");
            else if (rules.WindowTitle.FirstOrDefault(kv => !string.IsNullOrEmpty(kv.Key) && w.Title.Contains(kv.Key, StringComparison.OrdinalIgnoreCase)) is { Value: not null } t)
                (rule, key) = (t.Value, $"window_title:{t.Key}");

            if (rule is null || !rule.Enabled) continue;

            var appearance = !w.IsForeground && rule.Inactive is not null ? rule.Inactive : rule;
            return new(w.IsMaximized ? TaskbarState.MaximizedWindow : TaskbarState.VisibleWindow, appearance, key);
        }
        return null;
    }
}
