using System.Windows.Threading;
using Prisma.App.Interop;
using Prisma.Core.Diagnostics;
using Prisma.Core.Settings;

namespace Prisma.App.Tools;

/// <summary>Extra: mantener la PC despierta (como "Activo"/Awake de PowerToys).</summary>
public sealed class AwakeService : IDisposable
{
    private readonly AwakeSettings _settings;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };

    public bool IsActive { get; private set; }
    public DateTime? Until { get; private set; }

    public event Action? Changed;
    /// <summary>Terminó solo, porque se cumplió la duración (no cuando lo apaga el usuario).</summary>
    public event Action? Expired;

    /// <summary>Duraciones que se ofrecen en la configuración y en el panel (0 = indefinido).</summary>
    public static IReadOnlyList<(string Label, int Minutes)> Durations =>
    [
        (L.T("Indefinido"), 0), (L.T("30 minutos"), 30), (L.T("1 hora"), 60),
        (L.T("2 horas"), 120), (L.T("4 horas"), 240), (L.T("8 horas"), 480),
    ];

    public AwakeService(AwakeSettings settings)
    {
        _settings = settings;
        _timer.Tick += (_, _) =>
        {
            if (Until is { } u && DateTime.Now >= u) { Stop(); Expired?.Invoke(); }
            else Changed?.Invoke();
        };
    }

    public void Toggle()
    {
        if (IsActive) Stop();
        else Start(_settings.DefaultMinutes);
    }

    /// <param name="minutes">0 = indefinido</param>
    public void Start(int minutes)
    {
        IsActive = true;
        ApplyExecutionState();
        Until = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null;
        _timer.Start();
        Log.Info(Until is null ? "Mantener despierto: indefinido" : $"Mantener despierto hasta {Until:HH:mm}");
        Changed?.Invoke();
    }

    /// <summary>Vuelve a pedirle a Windows lo que corresponde, por ejemplo si cambió «Mantener la pantalla encendida» con la sesión activa.</summary>
    public void ApplyExecutionState()
    {
        if (!IsActive) return;
        var flags = Native.ExecutionState.Continuous | Native.ExecutionState.SystemRequired;
        if (_settings.KeepDisplayOn) flags |= Native.ExecutionState.DisplayRequired;
        Native.SetThreadExecutionState(flags);
    }

    public void Stop()
    {
        Native.SetThreadExecutionState(Native.ExecutionState.Continuous);
        IsActive = false;
        Until = null;
        _timer.Stop();
        Log.Info("Mantener despierto: apagado");
        Changed?.Invoke();
    }

    public string Describe() =>
        !IsActive ? L.T("Apagado") : Until is { } u ? L.F("Hasta las {0:HH:mm}", u) : L.T("Indefinido");

    public void Dispose()
    {
        if (IsActive) Native.SetThreadExecutionState(Native.ExecutionState.Continuous);
        _timer.Stop();
    }
}
