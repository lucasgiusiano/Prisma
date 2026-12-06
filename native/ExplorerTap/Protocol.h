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

#define PRISMA_FLAG_HIDE_FILL    0x1  // oculta el fondo XAML de la barra (necesario para clear/blur/acrylic)
#define PRISMA_FLAG_HIDE_STROKE  0x2  // oculta la línea superior (show_line = false)
#define PRISMA_FLAG_HIDE_PEEK    0x4  // oculta el botón "mostrar escritorio" (show_peek = false)

// TAP -> App (WM_COPYDATA, COPYDATASTRUCT.dwData). Payload: texto UTF-16.
#define PRISMA_CD_HELLO   1  // "version=..;pid=.."
#define PRISMA_CD_STATUS  2  // "frames=N;fill=N;stroke=N;peek=N;flags=N"
#define PRISMA_CD_DUMP    3  // árbol XAML de la primera barra (para reportes)
#define PRISMA_CD_ERROR   4  // "codigo|mensaje"
#define PRISMA_CD_LOG     5

#define PRISMA_TAP_VERSION L"1"
