using Prisma.App.Interop;

namespace Prisma.App.Taskbar;

/// <summary>Espejo de native/ExplorerTap/Protocol.h. Mantener sincronizado.</summary>
internal static class TapProtocol
{
    public static readonly Guid Clsid = new("eedf8256-52e6-4739-825d-00dca7bf7eae");
    public const string DllName = "PrismaExplorerTap.dll";
    public const string TapWindowClass = "PrismaTapWindow";

    public const int WM_SET_FLAGS = Native.WM_APP + 1;
    public const int WM_REQUEST_DUMP = Native.WM_APP + 2;
    public const int WM_ATTACH = Native.WM_APP + 3;
    public const int WM_REQUEST_STATUS = Native.WM_APP + 4;
    public const int WM_SET_BACKDROP = Native.WM_APP + 5; // desde TAP v2

    /// <summary>Versión de TAP a partir de la cual existe WM_SET_BACKDROP.</summary>
    public const int BackdropMinVersion = 2;
    public const int BACKDROP_NONE = 0;
    public const int BACKDROP_BLUR = 1;
    public const int BACKDROP_ACRYLIC = 2;

    public const uint FLAG_HIDE_FILL = 0x1;
    public const uint FLAG_HIDE_STROKE = 0x2;
    public const uint FLAG_HIDE_PEEK = 0x4;

    public const int CD_HELLO = 1;
    public const int CD_STATUS = 2;
    public const int CD_DUMP = 3;
    public const int CD_ERROR = 4;
    public const int CD_LOG = 5;
}
