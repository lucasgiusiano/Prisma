using System.Runtime.InteropServices;

namespace Prisma.App.Brightness;

/// <summary>Nombres "amigables" de monitores (los de Configuración de Windows) vía QueryDisplayConfig.</summary>
internal static class DisplayConfig
{
    private const uint QDC_ONLY_ACTIVE_PATHS = 2;
    private const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    private const int DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
    public const uint OUTPUT_TECHNOLOGY_INTERNAL = 0x80000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RATIONAL { public uint Numerator, Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id, modeInfoIdx, outputTechnology, rotation, scaling;
        public RATIONAL refreshRate;
        public uint scanLineOrdering;
        public int targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_INFO { public PATH_SOURCE_INFO sourceInfo; public PATH_TARGET_INFO targetInfo; public uint flags; }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct MODE_INFO { public uint infoType; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_INFO_HEADER { public int type; public int size; public LUID adapterId; public uint id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SOURCE_DEVICE_NAME
    {
        public DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TARGET_DEVICE_NAME
    {
        public DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId, edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
    }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PATH_INFO[] pathArray, ref uint modes, [Out] MODE_INFO[] modeArray, IntPtr topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref SOURCE_DEVICE_NAME info);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref TARGET_DEVICE_NAME info);

    public sealed record Target(string GdiName, string FriendlyName, string DevicePath, bool IsInternal);

    /// <summary>Clave: nombre GDI ("\\.\DISPLAY1").</summary>
    public static Dictionary<string, Target> Query()
    {
        var result = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out var pc, out var mc) != 0) return result;
            var paths = new PATH_INFO[pc];
            var modes = new MODE_INFO[mc];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pc, paths, ref mc, modes, IntPtr.Zero) != 0) return result;

            foreach (var p in paths.Take((int)pc))
            {
                var src = new SOURCE_DEVICE_NAME
                {
                    header = new() { type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, size = Marshal.SizeOf<SOURCE_DEVICE_NAME>(), adapterId = p.sourceInfo.adapterId, id = p.sourceInfo.id },
                    viewGdiDeviceName = "",
                };
                var tgt = new TARGET_DEVICE_NAME
                {
                    header = new() { type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME, size = Marshal.SizeOf<TARGET_DEVICE_NAME>(), adapterId = p.targetInfo.adapterId, id = p.targetInfo.id },
                    monitorFriendlyDeviceName = "",
                    monitorDevicePath = "",
                };
                if (DisplayConfigGetDeviceInfo(ref src) != 0 || DisplayConfigGetDeviceInfo(ref tgt) != 0) continue;

                var isInternal = p.targetInfo.outputTechnology == OUTPUT_TECHNOLOGY_INTERNAL ||
                                 p.targetInfo.outputTechnology is 11 /*DISPLAYPORT_EMBEDDED*/ or 13 /*UDI_EMBEDDED*/;
                result[src.viewGdiDeviceName] = new Target(src.viewGdiDeviceName, tgt.monitorFriendlyDeviceName,
                    tgt.monitorDevicePath, isInternal);
            }
        }
        catch { /* sin nombres amigables, se usa el genérico */ }
        return result;
    }
}
