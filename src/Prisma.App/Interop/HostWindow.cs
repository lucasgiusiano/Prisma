using System.Runtime.InteropServices;
using System.Windows.Interop;
using Prisma.Core.Diagnostics;

namespace Prisma.App.Interop;

/// <summary>
/// Ventana top-level oculta que recibe todo lo que llega por mensajes: hotkeys, tray,
/// TaskbarCreated (reinicio de explorer), WM_COPYDATA del TAP, cambios de pantalla, etc.
/// </summary>
public sealed class HostWindow : IDisposable
{
    public const string Title = "PrismaHost";
    public const int WM_TRAY = Native.WM_APP + 100;
    public const int WM_SHOW_SETTINGS = Native.WM_APP + 200;
    public const int WM_EXIT = Native.WM_APP + 201;

    private readonly HwndSource _source;
    private readonly uint _taskbarCreatedMsg;

    public IntPtr Handle => _source.Handle;

    public event Action? TaskbarCreated;
    public event Action<int>? HotkeyPressed;
    public event Action<int, string>? CopyDataReceived;
    public event Action<int, int, int>? TrayEvent; // evento, x, y
    public event Action? DisplayChanged;
    public event Action? PowerChanged;
    public event Action? SettingChanged;
    public event Action? ShowSettingsRequested;
    public event Action? ExitRequested;

    public HostWindow()
    {
        var p = new HwndSourceParameters(Title)
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)Native.WS_POPUP),
            ExtendedWindowStyle = (int)Native.WS_EX_TOOLWINDOW,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);

        _taskbarCreatedMsg = Native.RegisterWindowMessage("TaskbarCreated");
        // Por si Prisma corre elevado: permitir mensajes desde explorer (integridad media).
        const uint MSGFLT_ALLOW = 1;
        Native.ChangeWindowMessageFilterEx(Handle, Native.WM_COPYDATA, MSGFLT_ALLOW, IntPtr.Zero);
        Native.ChangeWindowMessageFilterEx(Handle, _taskbarCreatedMsg, MSGFLT_ALLOW, IntPtr.Zero);
        Native.ChangeWindowMessageFilterEx(Handle, WM_SHOW_SETTINGS, MSGFLT_ALLOW, IntPtr.Zero);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        try
        {
            if (msg == (int)_taskbarCreatedMsg && _taskbarCreatedMsg != 0)
            {
                Log.Info("TaskbarCreated: explorer se reinició");
                TaskbarCreated?.Invoke();
                return IntPtr.Zero;
            }

            switch (msg)
            {
                case Native.WM_HOTKEY:
                    HotkeyPressed?.Invoke(wParam.ToInt32());
                    handled = true;
                    break;
                case Native.WM_COPYDATA:
                    var cds = Marshal.PtrToStructure<Native.COPYDATASTRUCT>(lParam);
                    var text = cds.cbData > 0 ? Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2).TrimEnd('\0') : "";
                    CopyDataReceived?.Invoke(cds.dwData.ToInt32(), text);
                    handled = true;
                    return new IntPtr(1);
                case WM_TRAY:
                    // NOTIFYICON_VERSION_4: LOWORD(lParam) = evento, wParam = coordenadas
                    var evt = (int)(lParam.ToInt64() & 0xFFFF);
                    var x = (short)(wParam.ToInt64() & 0xFFFF);
                    var y = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                    TrayEvent?.Invoke(evt, x, y);
                    handled = true;
                    break;
                case WM_SHOW_SETTINGS:
                    ShowSettingsRequested?.Invoke();
                    handled = true;
                    break;
                case WM_EXIT:
                    ExitRequested?.Invoke();
                    handled = true;
                    break;
                case Native.WM_DISPLAYCHANGE:
                    DisplayChanged?.Invoke();
                    break;
                case Native.WM_POWERBROADCAST:
                    PowerChanged?.Invoke();
                    break;
                case Native.WM_SETTINGCHANGE:
                case Native.WM_DWMCOMPOSITIONCHANGED:
                    SettingChanged?.Invoke();
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"HostWindow msg 0x{msg:X}", ex);
        }
        return IntPtr.Zero;
    }

    public void Dispose() => _source.Dispose();
}
