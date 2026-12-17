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

    /// <summary>
    /// True si corre como paquete MSIX (versión de la Store). Ahí Windows guarda los archivos nuevos de
    /// AppData en una carpeta privada del paquete: los programas de afuera (explorer, el Bloc de notas)
    /// no los ven en la ruta de siempre. Ver <see cref="ShellPath"/>.
    /// </summary>
    public static bool IsPackaged { get; } = CheckPackaged();

    /// <summary>
    /// True si el exe está dentro de una copia del repo (bin/ o publish/ de una versión de desarrollo):
    /// alguna carpeta de arriba tiene Prisma.sln.
    /// </summary>
    public static bool IsDevBuild { get; } = CheckDevBuild();

    private static bool CheckDevBuild()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Prisma.sln"))) return true;
        return false;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);

    private static bool CheckPackaged()
    {
        const int APPMODEL_ERROR_NO_PACKAGE = 15700;
        try { var len = 0; return GetCurrentPackageFullName(ref len, null) != APPMODEL_ERROR_NO_PACKAGE; }
        catch { return false; }
    }

    /// <summary>
    /// La ruta que ve un programa de afuera del paquete para <paramref name="path"/> (una carpeta o un archivo
    /// de AppData). Sin paquete, o si no está redirigida, devuelve la misma ruta.
    /// </summary>
    public static string ShellPath(string path)
    {
        if (!IsPackaged || !Path.IsPathRooted(path)) return path;
        try
        {
            var cache = Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path;
            foreach (var (folder, name) in new[] { (Environment.SpecialFolder.ApplicationData, "Roaming"), (Environment.SpecialFolder.LocalApplicationData, "Local") })
            {
                var root = Environment.GetFolderPath(folder).TrimEnd('\\') + "\\";
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                var redirected = Path.Combine(cache, name, path[root.Length..]);
                return File.Exists(redirected) || Directory.Exists(redirected) ? redirected : path;
            }
        }
        catch { }
        return path;
    }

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
