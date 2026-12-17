#pragma once
// Protocolo entre Prisma.exe y PrismaExplorerTap.dll (que vive dentro de explorer.exe).
// Mantener sincronizado con src/Prisma.App/Taskbar/TapProtocol.cs

#define PRISMA_TAP_WINDOW_CLASS  L"PrismaTapWindow"   // ventana message-only dentro de explorer
#define PRISMA_HOST_WINDOW_TITLE L"PrismaHost"        // ventana oculta de Prisma.exe

// App -> TAP (PostMessage a la ventana del TAP)
#define PRISMA_WM_SET_FLAGS      (WM_APP + 1)  // wParam = flags
#define PRISMA_WM_REQUEST_DUMP   (WM_APP + 2)
#define PRISMA_WM_ATTACH         (WM_APP + 3)  // wParam = pid del host
#define PRISMA_WM_REQUEST_STATUS (WM_APP + 4)
#define PRISMA_WM_SET_BACKDROP   (WM_APP + 5)  // wParam = PRISMA_BACKDROP_*, lParam = tinte 0xAARRGGBB (desde v2)
// Estado de una barra en particular (desde v3). wParam = HWND de Shell_TrayWnd / Shell_SecondaryTrayWnd
// (0 = olvidar todos). lParam (64 bits) = PRISMA_PACK_LOOK(...). Las barras sin estado propio, o
// cuyo elemento no se pudo asociar a una ventana, usan lo de SET_FLAGS + SET_BACKDROP.
#define PRISMA_WM_SET_TASKBAR    (WM_APP + 6)

// bits 0-31: tinte 0xAARRGGBB · 32-39: flags · 40-47: PRISMA_BACKDROP_* · 48-55: radio del desenfoque en px
// Radio PRISMA_RADIUS_LEGACY = AcrylicBrush sin luminosidad (desenfoque fijo de XAML, como en v2).
#define PRISMA_RADIUS_MAX        250
#define PRISMA_RADIUS_LEGACY     0xFF
#define PRISMA_PACK_LOOK(argb, flags, mode, radius) \
    ((unsigned long long)(unsigned int)(argb) | ((unsigned long long)((flags) & 0xFF) << 32) | \
     ((unsigned long long)((mode) & 0xFF) << 40) | ((unsigned long long)((radius) & 0xFF) << 48))

// Fondo XAML de la barra. En Windows 11 el acento BlurBehind/Acrylic de SetWindowCompositionAttribute
// se pinta negro, así que el desenfoque lo hace el propio BackgroundFill con un pincel del TAP.
#define PRISMA_BACKDROP_NONE     0  // pincel original de Windows
#define PRISMA_BACKDROP_BLUR     1  // desenfoque gaussiano propio con radio + tinte (v2: AcrylicBrush sin luminosidad)
#define PRISMA_BACKDROP_ACRYLIC  2  // AcrylicBrush con luminosidad (acrílico clásico)

#define PRISMA_FLAG_HIDE_FILL    0x1  // oculta el fondo XAML de la barra (necesario para clear/blur/acrylic)
#define PRISMA_FLAG_HIDE_STROKE  0x2  // oculta la línea superior (show_line = false)
#define PRISMA_FLAG_HIDE_PEEK    0x4  // oculta el botón "mostrar escritorio" (show_peek = false)

// TAP -> App (WM_COPYDATA, COPYDATASTRUCT.dwData). Payload: texto UTF-16.
#define PRISMA_CD_HELLO   1  // "version=..;pid=.."
#define PRISMA_CD_STATUS  2  // "frames=N;fill=N;stroke=N;peek=N;flags=N;backdrop=N;bound=N" (bound: elementos asociados a su barra)
#define PRISMA_CD_DUMP    3  // árbol XAML de la primera barra (para reportes)
#define PRISMA_CD_ERROR   4  // "codigo|mensaje"
#define PRISMA_CD_LOG     5

#define PRISMA_TAP_VERSION L"3"
