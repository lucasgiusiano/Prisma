using System.Runtime.InteropServices;
using Prisma.Core.Diagnostics;

namespace Prisma.App.Interop;

/// <summary>Ícono de bandeja con Shell_NotifyIcon directo (sin WinForms).</summary>
public sealed class TrayIcon : IDisposable
{
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const int NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const int NIIF_INFO = 0x1, NIIF_WARNING = 0x2, NIIF_ERROR = 0x3, NIIF_USER = 0x4, NIIF_LARGE_ICON = 0x20;

    public const int NIN_SELECT = Native.WM_USER;
    public const int NIN_KEYSELECT = Native.WM_USER + 1;
    public const int NIN_BALLOONUSERCLICK = Native.WM_USER + 5;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATAW data);

    private readonly IntPtr _hwnd;
    private readonly IntPtr _icon;
    private string _tooltip;
    private bool _added;

    /// <summary>Acción a ejecutar si el usuario hace clic en la última notificación.</summary>
    public Action? BalloonClickAction { get; set; }

    public TrayIcon(IntPtr hwnd, string iconPath, string tooltip)
    {
        _hwnd = hwnd;
        _tooltip = tooltip;
        var cx = Native.GetSystemMetrics(Native.SM_CXSMICON);
        var cy = Native.GetSystemMetrics(Native.SM_CYSMICON);
        _icon = Native.LoadImage(IntPtr.Zero, iconPath, Native.IMAGE_ICON, cx, cy, Native.LR_LOADFROMFILE);
        if (_icon == IntPtr.Zero) Log.Warn($"No se pudo cargar el ícono del tray: {iconPath}");
    }

    private NOTIFYICONDATAW Base() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = 1,
        szTip = _tooltip,
        szInfo = "",
        szInfoTitle = "",
    };

    /// <summary>Agrega (o vuelve a agregar tras reiniciarse explorer) el ícono.</summary>
    public void Show()
    {
        if (_added)
        {
            var del = Base();
            Shell_NotifyIcon(NIM_DELETE, ref del);
        }
        var d = Base();
        d.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
        d.uCallbackMessage = HostWindow.WM_TRAY;
        d.hIcon = _icon;
        _added = Shell_NotifyIcon(NIM_ADD, ref d);
        d.uTimeoutOrVersion = 4; // NOTIFYICON_VERSION_4
        Shell_NotifyIcon(NIM_SETVERSION, ref d);
    }

    public void SetTooltip(string text)
    {
        _tooltip = text.Length > 127 ? text[..127] : text;
        var d = Base();
        d.uFlags = NIF_TIP | NIF_SHOWTIP;
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    public enum Kind { Info, Warning, Error }

    public void Notify(string title, string message, Kind kind = Kind.Info, Action? onClick = null)
    {
        BalloonClickAction = onClick;
        var d = Base();
        d.uFlags = NIF_INFO;
        d.szInfoTitle = title.Length > 63 ? title[..63] : title;
        d.szInfo = message.Length > 255 ? message[..255] : message;
        d.dwInfoFlags = kind switch
        {
            Kind.Warning => NIIF_WARNING,
            Kind.Error => NIIF_ERROR,
            _ => NIIF_USER | NIIF_LARGE_ICON,
        };
        d.hBalloonIcon = _icon;
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    public void Dispose()
    {
        if (_added)
        {
            var d = Base();
            Shell_NotifyIcon(NIM_DELETE, ref d);
            _added = false;
        }
        if (_icon != IntPtr.Zero) Native.DestroyIcon(_icon);
    }
}
