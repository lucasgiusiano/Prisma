# Prisma

App de bandeja para Windows 11 (WPF, .NET 10, x64) que reemplaza a TranslucentTB, Twinkle Tray, SoundSwitch, EarTrumpet y tres PowerToys. El repo se llamaba UnifyApp: la carpeta local puede conservar ese nombre.

**Antes de tocar código, leé [docs/ARQUITECTURA.md](../docs/ARQUITECTURA.md)**: tiene el mapa «quiero cambiar X → archivo Y», los flujos, las decisiones con su porqué y los pendientes conocidos.

## Dos repos

| Repo | Visibilidad | Dónde está | Qué tiene |
|---|---|---|---|
| `lucasgiusiano/Prisma` | Público | La raíz | El código, los documentos, la CI y, en `.claude/`, este archivo, las skills y `settings.json` de Claude Code |
| `lucasgiusiano/Prisma-Page` | Privado | `..\Prisma-Page` | El sitio <https://prisma.lucasgiusiano.uy> (Netlify publica `main`), con la política de privacidad |

- `.claude/` es público como el resto del repo: no escribas ahí secretos ni datos personales. `.claude/settings.local.json` está ignorado.
- `/sync` (skill en `skills/sync`) trae y sube los dos repos y controla que no se suba nada local o secreto. Conviene correrlo al empezar y al terminar de trabajar; `/release` lo usa al principio y al final.
- Si un cambio afecta lo que dice el sitio (funciones, requisitos, instalación, qué datos se guardan), actualizá también `Prisma-Page`. La política de privacidad (`privacidad.html`) **tiene que seguir siendo cierta**: si la app empieza a guardar o enviar algo nuevo, se corrige antes de publicar.

## Mantener estos documentos (obligatorio)

Este archivo y `docs/ARQUITECTURA.md` se actualizan **en el mismo cambio** que el código, sin que haga falta pedirlo. Antes de dar una tarea por terminada, revisá si cambió algo de esto:

| Si cambió… | Actualizá |
|---|---|
| Un archivo, servicio, página o evento (nuevo, movido o borrado) | Mapa y flujos de `ARQUITECTURA.md` |
| Una decisión de diseño, o se descartó una alternativa | «Decisiones», con el porqué |
| Se resolvió o apareció un problema | «Pendientes»: borrar lo resuelto, agregar lo nuevo |
| Comandos, convenciones o trampas | Este archivo |
| Algo visible para el usuario | `README.md` y, si corresponde, el sitio (`Prisma-Page`) |

Este archivo se carga en cada sesión: mantenelo corto. El detalle va en `ARQUITECTURA.md`. Si algo escrito ya no coincide con el código, manda el código: corregí el documento.

## Comandos

```powershell
dotnet build src/Prisma.App              # compilar la app
dotnet test tests/Prisma.Core.Tests      # tests (solo cubren Prisma.Core)
.\build.ps1                              # DLL nativa + app, y la ejecuta (Developer PowerShell for VS 2022)
.\build.ps1 -Publish                     # deja todo en .\publish
.\build.ps1 -Install                     # publica y reemplaza la instalada: cierra el Prisma abierto, pedir permiso antes
.\packaging\build-msix.ps1 [-Sign]       # paquete MSIX de la Store en build\msix (-Sign: firma de prueba para instalarlo en local)
```

Versiones públicas: `/release` (skill en `.claude/skills/release`). La CI publica el release cuando llega un tag `vX.Y.Z`, que tiene que coincidir con `<Version>` de `Directory.Build.props` y tener sus notas en `docs/releases/vX.Y.Z.md`.

Solo hace falta recompilar la DLL nativa si cambia `native/ExplorerTap/`. Fuera de Developer PowerShell: `Enter-VsDevShell` con las Build Tools 2022 (`C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools`), que traen cmake. Si falta `build/native/PrismaExplorerTap.dll`, la app compila igual, pero sin transparencia en Windows 11.

## Probar la app sin romper la instalación del usuario

- La copia en uso está en `%LOCALAPPDATA%\Programs\Prisma` y suele estar abierta. Hay una sola instancia (mutex): si ya corre una, la segunda le pide abrir la configuración y se cierra. **No cierres la del usuario sin preguntar.**
- Una versión de desarrollo usa la misma configuración (`%APPDATA%\Prisma`) y actúa de verdad sobre los monitores, el audio y explorer.
- Al arrancar, `AutoStart.Apply` reescribe la clave `Run` con la ruta del exe actual. Después de probar una versión de desarrollo, hay que volver a abrir la instalada para que Windows no arranque la otra.
- Log: `%LOCALAPPDATA%\Prisma\logs\prisma.log`. Es lo primero que conviene mirar ante un problema.

## Convenciones

- Comentarios, logs, textos de la UI y documentos en español rioplatense («Elegí», «Activalo»). Identificadores y mensajes de commit en inglés.
- **Todo texto visible se traduce:** `L.T("…")` o `L.F("… {0}", x)` en C#, `{l:T '…'}` en XAML (con `xmlns:l="clr-namespace:Prisma.App.Localization"`). La clave es el texto en español. Al agregar o cambiar uno, sumalo a los cinco `src/Prisma.Core/Localization/*.json`: si falta, `dotnet test` falla. Logs y reportes no se traducen.
- La lógica sin Win32, COM ni WPF va en `Prisma.Core`, con test. `Prisma.App` no tiene tests.
- Los servicios se crean y conectan en `AppServices` y la UI llega a ellos con `App.Services` (en cada archivo, `S`). No hay contenedor de DI ni MVVM: es code-behind.
- Todo corre en el hilo de la UI. Los avisos que llegan de otros hilos pasan por `Dispatcher.BeginInvoke`.
- Si una página o ventana muestra estado que puede cambiar mientras está abierta, se suscribe al evento del servicio. En las páginas: alta en `Loaded` y baja en `Unloaded`.
- Colores y estilos: recursos de `UI/Theme.xaml`, sin valores sueltos en las pantallas.

## Trampas

- **Íconos invisibles:** varios `.cs` tienen caracteres de Segoe Fluent Icons (U+E000–U+F8FF) escritos tal cual. En la terminal se ven como `""`. Si reescribís esas líneas se pierden: editá alrededor, y en código nuevo usá `""` (C#) o `&#xE7BA;` (XAML).
- **Configuración:** los objetos de `AppSettings` se editan por referencia y `SettingsService.Flush()` guarda y avisa. Las propiedades nuevas necesitan un valor por defecto, para que los `settings.json` viejos sigan cargando.
- **`taskbar.json`** usa el esquema de TranslucentTB (snake_case). No renombrar claves ni perder las desconocidas (`JsonExtensionData`).
- **Protocolo del TAP:** `native/ExplorerTap/Protocol.h` y `Taskbar/TapProtocol.cs` son espejo. Si cambia uno, cambia el otro; si cambia la capacidad, sube `PRISMA_TAP_VERSION`.
- **El TAP queda cargado en explorer** hasta que explorer se reinicia: una DLL nueva no se usa antes.
- **Portapapeles:** `ClipboardHelper.SetText` puede fallar. Mirá lo que devuelve antes de avisar «copiado».
- **`build.ps1` y `packaging/build-msix.ps1`** van en UTF-8 con BOM: sin BOM, PowerShell 5.1 lee mal los acentos.
- **COM:** lo que se abre en `Audio/` se libera con `CoreAudio.Release`. Los `MixerSnapshot` se cierran con `Dispose`.
- **Licencia MIT:** no copies ni traduzcas código de TranslucentTB ni de SoundSwitch (GPL-3.0): obligaría a pasar todo Prisma a GPL. Se pueden mirar para entender una técnica y escribirla de nuevo. Una dependencia nueva va a `THIRD-PARTY-NOTICES.md`.
- **Versión de la Store (MSIX):** Windows redirige los archivos nuevos de AppData y las escrituras en HKCU a una zona privada del paquete. Una ruta que se abre con el shell pasa por `AppEnvironment.ShellPath`, y lo que dependa del registro o de rutas fijas se separa con `AppEnvironment.IsPackaged`.
- **Botones marcables (`ToggleButton`) enlazados:** el clic cambia `IsChecked` y pisa el binding `OneWay`. Después del clic hay que reasignar `ItemsSource`.
