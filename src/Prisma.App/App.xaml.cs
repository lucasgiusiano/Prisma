using System.Windows;
using System.Windows.Threading;
using Prisma.App.Interop;
using Prisma.App.Services;
using Prisma.Core.Diagnostics;

namespace Prisma.App;

public partial class App : Application
{
    private const string MutexName = "Prisma.SingleInstance.eedf8256";
    private Mutex? _mutex;
    private bool _crashReported;
    private bool _restart;

    /// <summary>Cierra Prisma y lo vuelve a abrir.</summary>
    public static void Restart()
    {
        ((App)Current)._restart = true;
        Current.Shutdown();
    }

    public static AppServices Services { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, MutexName, out var isFirst);
        var exitOnly = e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase); // lo usa build.ps1 -Install
        // --tray: la clave Run de la versión zip. StartupTask: la de la Store. En los dos casos lo abrió Windows, no el usuario.
        var trayOnly = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase) || AutoStart.LaunchedByStartupTask();
        if (!isFirst || exitOnly)
        {
            // Ya hay una instancia: pedirle que muestre la configuración (o que se cierre) y salir.
            // Si la abrió Windows al iniciar sesión (por ejemplo, la versión zip y la de la Store
            // instaladas a la vez), se sale sin abrir nada: la que ya corre se queda.
            var host = Native.FindWindow(null, HostWindow.Title);
            if (host != IntPtr.Zero && (exitOnly || !trayOnly))
                Native.PostMessage(host, exitOnly ? HostWindow.WM_EXIT : HostWindow.WM_SHOW_SETTINGS, IntPtr.Zero, IntPtr.Zero);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Log.Initialize(AppEnvironment.LogsDir);
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => OnCrash(a.ExceptionObject as Exception, fatal: true);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Task no observada", a.Exception); a.SetObserved(); };

        try { Native.SetPreferredAppMode(2); Native.FlushMenuThemes(); } catch { /* menús en modo claro, no es grave */ }

        try
        {
            Services = new AppServices();
            await Services.StartAsync();
        }
        catch (Exception ex)
        {
            // Sin esto, el error quedaba atrapado por OnDispatcherException y el proceso seguía vivo sin ícono,
            // con el mutex tomado: cada intento de abrir Prisma terminaba en esa instancia muda.
            Log.Error("No se pudo iniciar Prisma", ex);
            try { Services?.Dispose(); } catch { }
            MessageBox.Show(L.F("Prisma no pudo iniciar: {0}", ex.Message) + "\n\n" + L.F("Los detalles están en {0}", AppEnvironment.LogsDir),
                "Prisma", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (!trayOnly || !Services.Settings.App.General.FirstRunCompleted)
        {
            Services.ShowSettings();
            Services.Settings.App.General.FirstRunCompleted = true;
            Services.Settings.Flush();
        }
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        OnCrash(e.Exception, fatal: false);
        e.Handled = true; // una app de bandeja no debería morir por un error de UI
    }

    private void OnCrash(Exception? ex, bool fatal)
    {
        Log.Error(fatal ? "Excepción fatal" : "Excepción no controlada", ex);
        if (_crashReported) return;
        _crashReported = true;
        try
        {
            Services?.Reports.Create("app.crash", fatal ? "Prisma se cerró por un error" : "Error no controlado en Prisma",
                ex?.Message ?? "Excepción desconocida", ReportSeverity.Error,
                hint: "Ver el stack trace adjunto.",
                attachments: new() { ["Excepción"] = ex?.ToString() ?? "(null)" });
        }
        catch { }
        if (fatal)
        {
            try { Services?.Dispose(); } catch { } // restaurar la barra antes de morir
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Services?.Dispose(); }
        catch (Exception ex) { Log.Error("Dispose", ex); }
        _mutex?.Dispose();
        // Reinicio pedido (por ejemplo, al cambiar el idioma): con el mutex ya cerrado, la nueva instancia es la primera.
        if (_restart && Environment.ProcessPath is { } exe)
        {
            // Empaquetada, se abre por su AUMID: así arranca con la identidad del paquete.
            try
            {
                if (AppEnvironment.IsPackaged)
                    System.Diagnostics.Process.Start("explorer.exe", @"shell:AppsFolder\" + global::Windows.ApplicationModel.Package.Current.Id.FamilyName + "!Prisma");
                else
                    System.Diagnostics.Process.Start(exe);
            }
            catch (Exception ex) { Log.Error("No se pudo reiniciar", ex); }
        }
        base.OnExit(e);
    }
}
