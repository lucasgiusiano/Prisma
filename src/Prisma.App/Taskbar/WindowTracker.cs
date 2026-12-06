using Prisma.App.Interop;
using Prisma.Core.Taskbar;

namespace Prisma.App.Taskbar;

public sealed record TrackedWindow(IntPtr Hwnd, IntPtr Monitor, WindowSnapshot Snapshot);

/// <summary>Enumera las ventanas "de usuario" visibles, con el criterio de TranslucentTB.</summary>
internal sealed class WindowTracker
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow", "ForegroundStaging", "MultitaskingViewFrame", "Windows.Internal.Shell.TabProxyWindow",
    };

    private readonly Dictionary<uint, string> _processNames = new();
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    public string ProcessName(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        return ProcessName(pid);
    }

    public string ProcessName(uint pid)
    {
        if (_processNames.TryGetValue(pid, out var name)) return name;
        if (_processNames.Count > 512) _processNames.Clear();
        name = Path.GetFileName(Native.GetProcessPath(pid) ?? "") ?? "";
        _processNames[pid] = name;
        return name;
    }

    public List<TrackedWindow> Snapshot(IntPtr foreground)
    {
        var result = new List<TrackedWindow>();
        Native.EnumWindows((hwnd, _) =>
        {
            try
            {
                if (IsUserWindow(hwnd, out var cls, out var pid))
                {
                    var monitor = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
                    var snap = new WindowSnapshot(cls, Native.GetWindowText(hwnd), ProcessName(pid),
                        IsMaximizedOrFullscreen(hwnd, monitor), hwnd == foreground);
                    result.Add(new TrackedWindow(hwnd, monitor, snap));
                }
            }
            catch { /* ventanas que desaparecen durante la enumeración */ }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private bool IsUserWindow(IntPtr hwnd, out string cls, out uint pid)
    {
        cls = "";
        pid = 0;
        if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd) || Native.IsCloaked(hwnd)) return false;

        var ex = Native.GetExStyle(hwnd);
        var isAppWindow = (ex & Native.WS_EX_APPWINDOW) != 0;
        if ((ex & Native.WS_EX_TOOLWINDOW) != 0 && !isAppWindow) return false;
        if (Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero && !isAppWindow) return false;

        cls = Native.GetClassName(hwnd);
        if (ShellClasses.Contains(cls)) return false;

        Native.GetWindowThreadProcessId(hwnd, out pid);
        if (pid == _ownPid) return false;

        return Native.GetWindowRect(hwnd, out var r) && r.Width > 0 && r.Height > 0;
    }

    private static bool IsMaximizedOrFullscreen(IntPtr hwnd, IntPtr monitor)
    {
        if (Native.IsZoomed(hwnd)) return true;
        if (!Native.GetWindowRect(hwnd, out var r)) return false;
        var mi = Native.GetMonitorInfo(monitor);
        // Ventanas borderless a pantalla completa (juegos, videos) también cuentan como maximizadas.
        return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
               r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
    }

    public ShellOverlay DetectOverlay(IntPtr foreground)
    {
        if (foreground == IntPtr.Zero) return ShellOverlay.None;
        var cls = Native.GetClassName(foreground);

        if (cls == "Windows.UI.Core.CoreWindow")
        {
            var proc = ProcessName(foreground);
            if (proc.Equals("StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase)) return ShellOverlay.Start;
            if (proc.Equals("SearchHost.exe", StringComparison.OrdinalIgnoreCase) ||
                proc.Equals("SearchApp.exe", StringComparison.OrdinalIgnoreCase) ||
                proc.Equals("SearchUI.exe", StringComparison.OrdinalIgnoreCase)) return ShellOverlay.Search;
        }

        if (cls is "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame")
            return ShellOverlay.TaskView;

        return ShellOverlay.None;
    }
}
