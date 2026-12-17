using Microsoft.Win32;
using Prisma.Core.Diagnostics;
using Windows.ApplicationModel;

namespace Prisma.App.Services;

/// <summary>
/// Inicio con Windows. La versión zip usa la clave Run con la ruta del exe. La de la Store no puede:
/// la ruta cambia con cada actualización y Windows aísla sus escrituras en el registro, así que usa
/// la StartupTask que declara el manifiesto del paquete (packaging/AppxManifest.xml).
/// </summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Prisma";
    /// <summary>Igual a TaskId en packaging/AppxManifest.xml.</summary>
    public const string StartupTaskId = "PrismaStartup";

    public static void Apply(bool enabled)
    {
        if (AppEnvironment.IsPackaged) { _ = ApplyPackagedAsync(enabled); return; }
        // Una versión de desarrollo no toca la clave Run: si no, Windows arrancaría esa copia en vez de la instalada.
        if (AppEnvironment.IsDevBuild) { Log.Info("AutoStart: versión de desarrollo, no se toca el inicio con Windows"); return; }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
                key.SetValue(Name, $"\"{Environment.ProcessPath}\" --tray");
            else if (key.GetValue(Name) is not null)
                key.DeleteValue(Name);
        }
        catch (Exception ex) { Log.Error("AutoStart", ex); }
    }

    private static async Task ApplyPackagedAsync(bool enabled)
    {
        try
        {
            var task = await StartupTask.GetAsync(StartupTaskId);
            if (enabled && task.State == StartupTaskState.Disabled)
            {
                var state = await task.RequestEnableAsync();
                if (state != StartupTaskState.Enabled) Log.Warn($"AutoStart: Windows dejó la tarea de inicio en {state}");
            }
            else if (!enabled && task.State is StartupTaskState.Enabled)
                task.Disable();
            else if (enabled && task.State is StartupTaskState.DisabledByUser or StartupTaskState.DisabledByPolicy)
                // Solo el usuario puede volver a activarla: Configuración → Aplicaciones → Inicio, o el Administrador de tareas.
                Log.Warn($"AutoStart: la tarea de inicio está en {task.State}; Prisma no puede activarla");
        }
        catch (Exception ex) { Log.Error("AutoStart (StartupTask)", ex); }
    }

    /// <summary>True si Windows abrió la app al iniciar sesión (StartupTask de la versión de la Store).</summary>
    public static bool LaunchedByStartupTask()
    {
        if (!AppEnvironment.IsPackaged) return false;
        try { return AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask; }
        catch { return false; }
    }
}
