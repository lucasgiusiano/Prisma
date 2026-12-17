<p align="center"><img src="assets/prisma-256.png" width="96" /></p>
<h1 align="center">Prisma</h1>
<p align="center">Barra de tareas transparente, brillo de monitores, audio y herramientas de pantalla en una sola app de bandeja para Windows 11.</p>
<p align="center">
  <a href="https://prisma.lucasgiusiano.uy">Sitio</a> ·
  <a href="https://github.com/lucasgiusiano/Prisma/releases/latest">Descargar</a> ·
  <a href="#instalación">Instalar</a> ·
  <a href="#problemas">Problemas</a> ·
  <a href="LICENSE">Licencia MIT</a>
</p>

Prisma reúne en un solo proceso cosas para las que normalmente hacen falta varias apps residentes: TranslucentTB, Twinkle Tray, SoundSwitch, EarTrumpet y algunas herramientas de PowerToys. Tiene una configuración única, un solo ícono en la bandeja y atajos que no se pisan entre sí.

## Qué hace

| Módulo | Para qué sirve |
|---|---|
| **Barra de tareas** | Transparente, con desenfoque, acrílico o color sólido. Cambia sola según lo que haya en pantalla (escritorio, ventana maximizada, menú Inicio, búsqueda, vista de tareas, ahorro de batería), por separado en cada monitor. Tiene reglas por app, que se editan desde la configuración, y puede ocultar la línea superior y el botón «Mostrar escritorio». Importa la configuración de TranslucentTB. |
| **Brillo** | Controla monitores externos por DDC/CI y la pantalla de la notebook. Podés guardar niveles («Noche», «Trabajo»…) con atajo, aplicarlos desde el menú del ícono y programarlos a una hora fija o al amanecer y al atardecer, con transición gradual. Al cambiar el brillo con un atajo aparece un aviso en pantalla. Los monitores que no uses se pueden ocultar del panel. |
| **Audio** | Pasa al siguiente dispositivo de salida o de entrada con un atajo, entre los que marques. Puede cambiar de dispositivo solo cuando se conecta uno, y tiene alias y un paso «Silencio». El panel incluye un mezclador por app: volumen, silencio, medidor y cambio de la salida de cada app. |
| **Selector de color** | Congela la pantalla y muestra una lupa con zoom. Copia el color en HEX, RGB, HSL, HSV, CMYK, XAML y otros formatos, y guarda un historial. Atajo: `Win+Shift+C`. |
| **Extraer texto** | Seleccionás un rectángulo y copia el texto que contiene. El OCR es el de Windows y corre en tu equipo. Atajo: `Win+Shift+E`. |
| **Mantener despierto** | Evita que la PC se suspenda, con duración (también desde el panel, con clic derecho), atajo y aviso al terminar. |
| **Diagnóstico** | Si una actualización de Windows rompe la barra, Prisma lo detecta, se protege y arma un reporte listo para mandar. |

Está en español, inglés, portugués (Brasil), francés, alemán, italiano, chino simplificado, japonés y ruso. Usa el idioma de Windows, o el que elijas en **General → Idioma**.

## Instalación

**Requisitos:** Windows 11 x64. En Windows 10 (2004 o posterior) funciona casi todo, pero la barra tiene menos opciones.

1. Descargá `Prisma-<versión>-win-x64.zip` desde la [última versión](https://github.com/lucasgiusiano/Prisma/releases/latest).
2. Descomprimilo en una carpeta fija, por ejemplo `%LOCALAPPDATA%\Programs\Prisma`. No lo ejecutes desde Descargas: Windows lo va a iniciar desde la carpeta donde lo abras por primera vez.
3. Abrí `Prisma.exe`.
   - Si Windows muestra «Windows protegió su PC», tocá **Más información → Ejecutar de todas formas**. Aparece porque la app todavía no está firmada.
   - Si falta el **.NET 10 Desktop Runtime**, Windows ofrece descargarlo. Instalalo y volvé a abrir Prisma.
4. La primera vez se abre la configuración. Prisma queda en la bandeja y arranca con Windows; eso se puede desactivar en *General*.

> Cerrá TranslucentTB, Twinkle Tray, SoundSwitch y PowerToys (o al menos Color Picker y Text Extractor) antes de usar Prisma: si no, se pelean por la barra y por los atajos. Para traer tu configuración de TranslucentTB, andá a *Barra de tareas → Importar desde TranslucentTB*.

Si querés verificar la descarga, cada versión trae el SHA-256 del zip:

```powershell
Get-FileHash .\Prisma-*-win-x64.zip -Algorithm SHA256
```

### Uso

- **Clic izquierdo** en el ícono: panel rápido con brillo, audio y herramientas.
- **Doble clic**: configuración.
- **Clic derecho**: menú con dispositivos de audio, herramientas y *Salir*.

### Actualizar

Elegí *Salir* en el menú del ícono, reemplazá los archivos de la carpeta por los del zip nuevo y volvé a abrir `Prisma.exe`. La configuración no se pierde. Si la versión nueva cambia el componente de la barra, Windows lo empieza a usar después de reiniciar explorer o la sesión.

### Desinstalar

1. En *General*, desactivá **Iniciar con Windows**.
2. Elegí *Salir* en el menú del ícono. La barra vuelve a la normalidad.
3. Borrá la carpeta de Prisma y, si no querés conservar la configuración, también `%APPDATA%\Prisma` y `%LOCALAPPDATA%\Prisma`.

### Privacidad

Prisma no se conecta a internet ni envía datos. La configuración, los logs y los reportes quedan en tu equipo. Un reporte solo sale de tu PC si vos lo copiás o abrís un issue con él. El detalle está en la [política de privacidad](https://prisma.lucasgiusiano.uy/privacidad).

## Problemas

Lo primero que conviene mirar es *Diagnóstico* en la configuración, o el log en `%LOCALAPPDATA%\Prisma\logs\prisma.log`.

Para la barra transparente en Windows 11, Prisma carga un componente propio (`PrismaExplorerTap.dll`) dentro de explorer. Ese componente depende de detalles internos de Windows que pueden cambiar con una actualización. Prisma vigila que siga funcionando y genera un reporte cuando algo falla:

| Reporte | Cuándo aparece |
|---|---|
| `taskbar.tap_missing` | Falta `PrismaExplorerTap.dll` junto a `Prisma.exe` |
| `taskbar.tap_inject_failed` | Windows no dejó cargar el componente (el reporte explica el código de error) |
| `taskbar.tap_no_response` | El componente se cargó pero no respondió |
| `taskbar.frame_not_found` | No se encontró la barra: Windows cambió su estructura |
| `taskbar.background_not_found` / `stroke_not_found` / `peek_not_found` | No se encontró el fondo, la línea o el botón a ocultar |
| `taskbar.explorer_crash_loop` | explorer se reinició 3 veces en 2 minutos: Prisma entra en **modo seguro** y deja de tocar la barra |
| `taskbar.accent_failed` | Windows rechazó el efecto de la barra |
| `taskbar.tap_error.*` | Error dentro del componente |
| `app.crash` | Error inesperado en Prisma |

Cada reporte incluye la versión de Windows, la última en la que funcionó, el log y la estructura actual de la barra. Se avisa una sola vez por versión de Windows. Desde *Diagnóstico* se puede abrir, copiar o convertir en un [issue](https://github.com/lucasgiusiano/Prisma/issues).

### Limitaciones conocidas

- La intensidad del desenfoque (`blur_radius`) solo se aplica en Windows 11. El acrílico usa siempre el radio de Windows.
- En Windows 10 la barra funciona, pero no se pueden ocultar la línea ni el botón «Mostrar escritorio».
- La app usa siempre el tema oscuro.

## Desarrollo

Requisitos: **.NET 10 SDK** y **Visual Studio 2022** (o las Build Tools) con «Desarrollo para escritorio con C++», que trae MSVC, el Windows SDK y CMake.

```powershell
# Desde "Developer PowerShell for VS 2022", en la raíz del repo:
.\build.ps1            # compila la DLL nativa y ejecuta la app
.\build.ps1 -Publish   # deja todo en .\publish
.\build.ps1 -Install   # publica y reemplaza la copia de %LOCALAPPDATA%\Programs\Prisma
dotnet test tests/Prisma.Core.Tests
```

La CI (`.github/workflows/build.yml`) compila en `windows-latest`, corre los tests y sube el artefacto `Prisma-win-x64`. Con un tag `vX.Y.Z` que coincida con `<Version>` de `Directory.Build.props` publica el release con el zip y las notas de `docs/releases/vX.Y.Z.md`.

El sitio <https://prisma.lucasgiusiano.uy> está en un repo aparte.

```
src/Prisma.Core/        Lógica pura y testeable (configuración, estados de la barra, reportes, colores)
src/Prisma.App/         App WPF (.NET 10)
  Interop/              P/Invoke, ventana host oculta, ícono de bandeja, atajos globales
  Taskbar/              Estados de la barra, inyección del TAP y su salud, seguimiento de ventanas
  Brightness/           DDC/CI + WMI, nombres de monitores
  Audio/                Core Audio, rotación de dispositivos, mezclador
  Capture/              Captura congelada y overlay por monitor (lupa / selección)
  Tools/                Color, OCR, mantener despierto
  UI/                   Configuración, panel rápido, avisos en pantalla, tema
native/ExplorerTap/     TAP de XAML Diagnostics en C++/WinRT que vive dentro de explorer.exe
tests/Prisma.Core.Tests xUnit
docs/                   Arquitectura y notas de cada versión
```

La arquitectura, las decisiones y los pendientes están en [docs/ARQUITECTURA.md](docs/ARQUITECTURA.md).

Configuración: `%APPDATA%\Prisma\settings.json` y `%APPDATA%\Prisma\taskbar.json`. Este último usa el formato de TranslucentTB y se recarga solo al guardarlo. Logs y reportes: `%LOCALAPPDATA%\Prisma\logs` y `%LOCALAPPDATA%\Prisma\reports`.

## Licencia

[MIT](LICENSE). Componentes de terceros y créditos: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Prisma no está afiliado a TranslucentTB, Twinkle Tray, SoundSwitch, EarTrumpet ni Microsoft.
