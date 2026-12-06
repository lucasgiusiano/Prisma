using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;
using Prisma.App.Interop;

namespace Prisma.App.Services;

public static class AppEnvironment
{
    public static string AppVersion { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    public static string CompiledRepositoryUrl { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "RepositoryUrl")?.Value ?? "";

    public static string DataDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Prisma");
    public static string LocalDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Prisma");
    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string TaskbarConfigPath => Path.Combine(DataDir, "taskbar.json");
    public static string LogsDir => Path.Combine(LocalDir, "logs");
    public static string ReportsDir => Path.Combine(LocalDir, "reports");

    public static int WindowsBuildNumber { get; } = GetBuild();
    public static bool IsWindows11 => WindowsBuildNumber >= 22000;

    /// <summary>Ej: "26100.2605" (build.UBR).</summary>
    public static string WindowsBuild { get; } = $"{WindowsBuildNumber}.{ReadNtValue("UBR") ?? "0"}";

    public static string WindowsDisplay { get; } =
        $"{(IsWindows11 ? "Windows 11" : "Windows 10")} {ReadNtValue("DisplayVersion") ?? ""} ({WindowsBuild})".Trim();

    private static int GetBuild()
    {
        var v = new Native.OSVERSIONINFOEX { dwOSVersionInfoSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.OSVERSIONINFOEX>(), szCSDVersion = "" };
        return Native.RtlGetVersion(ref v) == 0 ? v.dwBuildNumber : Environment.OSVersion.Version.Build;
    }

    private static string? ReadNtValue(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return key?.GetValue(name)?.ToString();
    }

    public static string ExplorerVersion
    {
        get
        {
            try
            {
                var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                return FileVersionInfo.GetVersionInfo(path).ProductVersion ?? "?";
            }
            catch { return "?"; }
        }
    }

    public static Dictionary<string, string> Describe() => new()
    {
        ["app.version"] = AppVersion,
        ["windows"] = WindowsDisplay,
        ["windows.build"] = WindowsBuild,
        ["explorer.version"] = ExplorerVersion,
        ["runtime"] = Environment.Version.ToString(),
        ["arch"] = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
    };
}
