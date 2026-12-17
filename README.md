<p align="center"><img src="assets/prisma-256.png" width="96" /></p>
<h1 align="center">Prisma</h1>
<p align="center">TranslucentTB + Twinkle Tray + SoundSwitch + EarTrumpet + Color Picker + Text Extractor en una sola app de bandeja para Windows 11.</p>

## Qué hace

| Módulo | Reemplaza a | Cómo funciona |
|---|---|---|
| **Barra de tareas** | TranslucentTB | Estados por monitor (escritorio, ventana visible, maximizada, Inicio, búsqueda, vista de tareas, ahorro de batería) con `SetWindowCompositionAttribute`. En Windows 11 un TAP nativo (`PrismaExplorerTap.dll`) reemplaza el fondo XAML de cada barra por separado; el desenfoque tiene intensidad ajustable (`blur_radius`). **Usa el mismo `settings.json` que TranslucentTB** (reglas por app incluidas). |
| **Brillo** | Twinkle Tray | DDC/CI (`dxva2`) para monitores externos y WMI para la pantalla de notebook. Niveles guardados con atajo, programación por horario y un OSD al usar atajos. El panel marca el nivel que coincide con el brillo actual y muestra el horario vigente y el próximo. |
| **Audio** | SoundSwitch | Atajo para rotar el dispositivo predeterminado de salida y de entrada entre los que marques (Core Audio + `IPolicyConfig`). Opcional: cambiar también Comunicaciones, saltear desconectados, paso "Silencio", atajo de anterior, atajos directos por dispositivo, cambio automático al conectar, alias, sonido de confirmación, selección desde la bandeja y notificación con íconos Fluent o de Windows. Mezclador por app en el panel (como EarTrumpet): volumen, silencio y medidor de pico por app, mover apps a otro dispositivo y elegir hasta 5 apps fijas. |
| **Selector de color** | PowerToys Color Picker | Congela la pantalla, lupa con zoom (rueda), copia en HEX/RGB/HSL/HSV/CMYK/Float/Decimal/XAML, historial. |
| **Extraer texto** | PowerToys Text Extractor | Selección rectangular + `Windows.Media.Ocr` (local). Shift al soltar = una sola línea. |
| **Mantener despierto** | PowerToys Awake | `SetThreadExecutionState`, con duración y atajo. |
| **Diagnóstico** | — | Reportes automáticos cuando una actualización de Windows rompe algo (ver abajo). |

Atajos por defecto: `Win+Shift+C` (color) y `Win+Shift+E` (texto). Clic izquierdo en el ícono abre el panel rápido; doble clic, la configuración; clic derecho, el menú.

## Compilar

Requisitos: Windows 10/11 x64, **.NET 10 SDK**, **Visual Studio 2022** con "Desarrollo para escritorio con C++" (MSVC + Windows SDK) y CMake.

```powershell
# Desde "Developer PowerShell for VS 2022", en la raíz del repo:
.\build.ps1            # compila la DLL nativa y ejecuta la app
.\build.ps1 -Publish   # deja todo en .\publish
.\build.ps1 -Install   # publica y reemplaza la copia de %LOCALAPPDATA%\Programs\Prisma
```

La CI (`.github/workflows/build.yml`) hace lo mismo en `windows-latest`, corre los tests y sube el artefacto `Prisma-win-x64`. Con un tag `v*` crea un release con el zip.

> Antes de usarla: cerrá TranslucentTB, Twinkle Tray, SoundSwitch y PowerToys (o desactivá Color Picker / Text Extractor), si no, los atajos y la barra se pisan.

## Estructura

Detalle, decisiones y pendientes: [docs/ARQUITECTURA.md](docs/ARQUITECTURA.md).

```
src/Prisma.Core/        Lógica pura y testeable (config compatible con TranslucentTB, resolución de estados, reportes, colores)
src/Prisma.App/         App WPF (.NET 10)
  Interop/              P/Invoke, ventana host oculta, ícono de bandeja, atajos globales
  Taskbar/              TaskbarService (estados + acento), TapClient (inyección + salud), WindowTracker
  Brightness/           DDC/CI + WMI, nombres de monitores (QueryDisplayConfig)
  Audio/                Core Audio (MMDevice, IPolicyConfig), rotación de dispositivos, íconos
  Capture/              Captura congelada + overlay por monitor (lupa / selección)
  Tools/                Color picker, OCR, mantener despierto
  UI/                   Ventana de configuración, panel rápido, OSD, tema
native/ExplorerTap/     TAP de XAML Diagnostics en C++/WinRT que vive dentro de explorer.exe
tests/Prisma.Core.Tests xUnit
```

Configuración: `%APPDATA%\Prisma\settings.json` y `%APPDATA%\Prisma\taskbar.json` (este último se recarga solo al guardarlo).
Logs y reportes: `%LOCALAPPDATA%\Prisma\logs` y `%LOCALAPPDATA%\Prisma\reports`.

## Reportes cuando Windows rompe la barra

La parte frágil es el TAP: depende de nombres internos del XAML de la barra (`Taskbar.TaskbarFrame`, `BackgroundFill`, `BackgroundStroke`, `ShowDesktopStack`). Prisma vigila la salud y genera un reporte Markdown en estos casos:

| Tipo | Cuándo |
|---|---|
| `taskbar.tap_missing` | No está `PrismaExplorerTap.dll` junto al exe |
| `taskbar.tap_inject_failed` | `InitializeXamlDiagnosticsEx` falla (incluye el HRESULT y qué significa) |
| `taskbar.tap_no_response` | La DLL cargó pero no respondió |
| `taskbar.frame_not_found` | No aparece ningún `Taskbar.TaskbarFrame` (cambió la estructura) |
| `taskbar.background_not_found` / `stroke_not_found` / `peek_not_found` | No se encuentra el elemento a ocultar |
| `taskbar.explorer_crash_loop` | explorer se reinicia 3+ veces en 2 min después de inyectar → **modo seguro** (deja de inyectar) |
| `taskbar.accent_failed` | `SetWindowCompositionAttribute` devuelve error |
| `taskbar.tap_error.*` | Excepción dentro del TAP |
| `app.crash` | Excepción no controlada en la app |

Cada reporte trae build de Windows (+ el último build donde funcionó), versión de explorer, estado del TAP, las últimas líneas del log, **el volcado del árbol XAML de la barra** (para ver el nombre nuevo del elemento) y una sección "Dónde mirar" con el archivo y la función a tocar. Se notifica **una vez por build de Windows**. Desde *Diagnóstico* se pueden abrir, copiar o convertir en un issue de GitHub (la URL sale de `RepositoryUrl` en `Directory.Build.props` y se puede cambiar en la app).

## Limitaciones conocidas

- `blur_radius` solo se aplica en Windows 11 con el TAP v3 o posterior. El acrílico usa siempre el radio fijo de Windows.
- Una DLL del TAP nueva recién se usa después de reiniciar explorer. Con una DLL anterior a la v3, todas las barras usan el estado de la principal.
- En Windows 10 la barra funciona sin TAP, pero `show_peek` / `show_line` no tienen efecto.
- La app usa siempre el tema oscuro.
