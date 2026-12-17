# Arquitectura de Prisma

Guía para empezar a trabajar rápido en el proyecto. Qué hace cada módulo para el usuario está en el [README](../README.md). Las instrucciones para Claude Code y el proceso de release están en `.claude/`.

Última revisión completa: 2026-12-16.

- [Vista general](#vista-general)
- [Mapa: quiero cambiar…](#mapa-quiero-cambiar)
- [Servicios y eventos](#servicios-y-eventos)
- [Flujos](#flujos)
- [Decisiones](#decisiones)
- [Pendientes](#pendientes)

## Vista general

```
Prisma.exe (WPF, un proceso, casi todo en el hilo de la UI)
│
├─ App.xaml.cs ── instancia única, captura de errores
│   └─ AppServices ── crea y conecta todo; bandeja, atajos, avisos
│       ├─ SettingsService ── settings.json + taskbar.json
│       ├─ ReportService ──── reportes Markdown de diagnóstico
│       ├─ HostWindow ─────── ventana oculta que recibe los mensajes de Windows
│       │   ├─ HotkeyManager ─ atajos globales
│       │   └─ TrayIcon ────── ícono de la bandeja
│       ├─ TaskbarService ─── estado de la barra ── TapClient ─┐
│       ├─ BrightnessService  DDC/CI + WMI, niveles, horarios  │ PostMessage /
│       ├─ AudioService ───── dispositivo predeterminado       │ WM_COPYDATA
│       ├─ MixerService ───── volumen por app                  │
│       └─ ColorPicker · TextExtractor · Awake                 │
│                                                              ▼
│                              explorer.exe ── PrismaExplorerTap.dll (C++/WinRT)
│
└─ Prisma.Core.dll ── lógica pura, sin Windows: la única parte con tests
```

| Proyecto | Qué contiene |
|---|---|
| `src/Prisma.Core` | Modelos de configuración y cálculos puros |
| `src/Prisma.App` | Servicios, interop y UI |
| `native/ExplorerTap` | DLL que se inyecta en explorer para modificar el XAML de la barra |
| `tests/Prisma.Core.Tests` | xUnit, todo en `CoreTests.cs` |
| `packaging` | Paquete MSIX de la Store: plantilla del manifiesto, identidad (`identity.json`) y `build-msix.ps1` |
| `docs/releases` | Notas de cada versión (`vX.Y.Z.md`): son el texto del release de GitHub |
| `.claude/` | Instrucciones para Claude Code (`CLAUDE.md`), su `settings.json` y las skills `/release` (incluida la publicación en la Store) y `/sync`. `settings.local.json` está ignorado |
| Repo `Prisma-Page` (aparte) | El sitio <https://prisma.lucasgiusiano.uy> y su política de privacidad, publicados por Netlify |

| Datos en disco | Contenido |
|---|---|
| `%APPDATA%\Prisma\settings.json` | Toda la configuración menos la barra |
| `%APPDATA%\Prisma\taskbar.json` | La barra, con el formato de TranslucentTB. Se recarga solo si se edita a mano |
| `%LOCALAPPDATA%\Prisma\logs`, `reports`, `tap` | Log, reportes y copia de la DLL que se inyecta (`tap` solo en la versión zip) |

En la versión de la Store, Windows guarda los archivos **nuevos** de AppData en `%LOCALAPPDATA%\Packages\<familia>\LocalCache\Roaming|Local\Prisma`, y modifica en su lugar los que ya existían (los de una versión zip anterior). La app ve las dos cosas juntas, pero los programas de afuera no: por eso lo que se abre con el shell pasa por `AppEnvironment.ShellPath`.

## Mapa: quiero cambiar…

Rutas relativas a `src/Prisma.App`, salvo las que empiezan con `Core/` (`src/Prisma.Core`) o `native/`, y las marcadas como de la raíz.

| Quiero cambiar… | Archivo |
|---|---|
| **General** | |
| Arranque, instancia única, errores no controlados | `App.xaml.cs` |
| Qué servicio se conecta con cuál, registro de atajos, clics en el ícono (doble clic → configuración), menú de clic derecho (dispositivos y niveles de brillo), tooltip | `Services/AppServices.cs` |
| Una opción de configuración | `Core/Settings/AppSettings.cs` (audio: `AudioSettings.cs`) y su página en `UI/Pages/` |
| Cómo se guarda o se detectan cambios | `Services/SettingsService.cs`, `Core/Settings/JsonStore.cs` |
| Inicio con Windows | `Services/AutoStart.cs` (clave `Run` o, en la Store, `StartupTask`) |
| Paquete de la Store (manifiesto, logos, identidad) | `packaging/` (raíz) |
| Publicar e instalar en esta PC | `build.ps1` (raíz del repo) |
| Sacar una versión pública | `/release` (en `.claude/`); la CI en `.github/workflows/build.yml` (raíz) |
| El sitio o la política de privacidad | Repo `Prisma-Page`: `index.html`, `privacidad.html` |
| Licencia y créditos | `LICENSE`, `THIRD-PARTY-NOTICES.md` (raíz; se copian junto al exe) |
| Idiomas: textos, traducciones, idioma en uso | `Core/Localization/L.cs` y `Core/Localization/*.json`; en XAML, `Localization/T.cs` (`{l:T '…'}`); selector en `UI/Pages/GeneralPage` |
| Parseo de atajos y conflictos | `Interop/HotkeyManager.cs`, `Interop/KnownShortcuts.cs`, `UI/Controls/HotkeyBox.cs` |
| P/Invoke de Win32 | `Interop/Native.cs` |
| **Panel rápido (clic izquierdo)** | |
| Diseño, pestañas, posición, botones, rueda del mouse en los sliders, menú de duración de «Mantener despierto» (clic derecho) | `UI/FlyoutWindow.xaml` y `.xaml.cs` |
| Qué monitores se ven en el panel | `BrightnessSettings.HiddenMonitors`, casilla «En el panel» de `UI/Pages/BrightnessPage` |
| Nivel resaltado y texto del horario | `FlyoutWindow.RefreshBrightness` → `BrightnessService.CurrentPreset` → `BrightnessSchedule.MatchPreset` |
| Filas del mezclador | `UI/Mixer/MixerController.cs`, `MixerViewModels.cs` |
| **Configuración** | |
| Ventana y navegación | `UI/SettingsWindow.xaml.cs` (diccionario `_pages`) |
| Estilos, colores, plantillas | `UI/Theme.xaml` |
| Fila de ajuste (ícono + título + control) | `UI/Controls/SettingRow.cs` |
| **Avisos en pantalla** | |
| Píldora de brillo / «copiado» | `UI/OsdWindow.cs` |
| Aviso de cambio de dispositivo | `UI/DeviceToastWindow.cs` |
| **Brillo** | |
| Detección, lectura y escritura | `Brightness/BrightnessService.cs`, `DisplayMonitor.cs`, `DisplayConfig.cs` (nombres) |
| Qué horario toca y cuál sigue (hora fija, amanecer o atardecer) | `Core/Brightness/BrightnessSchedule.cs` |
| Hora del amanecer y del atardecer | `Core/Brightness/SunTimes.cs`; la ubicación, en `BrightnessPage` («Ubicación») |
| Transición gradual entre horarios | `BrightnessService.StartTransition` / `TransitionStep` |
| Editores de nivel y horario | `UI/PresetEditorWindow`, `UI/ScheduleEditorWindow`, `UI/Controls/LevelEditor` |
| **Audio** | |
| Listar y cambiar dispositivos, paso «Silencio» | `Audio/AudioService.cs` |
| Orden de la rotación | `Core/Audio/AudioRotation.cs` |
| Volumen por app, mover apps | `Audio/MixerService.cs` |
| Apps fijadas, identidad de una app | `Core/Audio/MixerArrangement.cs` |
| Interfaces COM | `Audio/CoreAudio.cs` |
| **Barra de tareas** | |
| Qué estado corresponde (prioridades y reglas) | `Core/Taskbar/TaskbarStateResolver.cs` |
| Qué ventanas cuentan | `Taskbar/WindowTracker.cs` |
| Aplicar el efecto | `Taskbar/TaskbarService.cs` |
| Editar estados y reglas por app desde la UI | `UI/Pages/AppearanceEditor` (lista de reglas) y `UI/RuleEditorWindow` |
| Inyección, salud, modo seguro | `Taskbar/TapClient.cs` |
| Elementos XAML dentro de explorer | `native/ExplorerTap/ExplorerTap.cpp` |
| **Herramientas** | |
| Captura, lupa y selección (flechas: un píxel; Enter: tomar el color) | `Capture/ScreenCapture.cs`, `Capture/OverlaySession.cs` |
| Color, OCR, mantener despierto (duraciones y aviso al terminar: `AwakeService.Durations`, `Expired`) | `Tools/*Service.cs` |
| Formatos de color | `Core/Colors/ColorFormats.cs` |
| **Diagnóstico** | `Services/ReportService.cs`, `Core/Diagnostics/Report.cs` |

### Agregar un módulo nuevo

1. Configuración en `Core/Settings`, colgada de `AppSettings` y con valores por defecto.
2. Servicio en su carpeta. Se crea en el constructor de `AppServices`, se conecta en `StartAsync` y se libera en `Dispose`.
3. Atajos en `AppServices.RegisterHotkeys`.
4. Página en `UI/Pages`, registrada en `_pages` y en la lista `Nav` de `SettingsWindow.xaml`.
5. Si corresponde: sección en el panel, opción en el menú de la bandeja y tarjeta en `HomePage`.

## Servicios y eventos

Los avisos entre partes son eventos de C# comunes. Quien muestra estado en pantalla se suscribe a estos:

| Servicio | Evento | Cuándo |
|---|---|---|
| `SettingsService` | `AppChanged` / `TaskbarChanged` | Se guardó un cambio / cambió la barra (también desde el disco) |
| `BrightnessService` | `StateChanged` | Cambió el brillo, los monitores o el horario vigente |
| | `MonitorsChanged` | Se volvió a detectar la lista |
| | `HotkeyChanged` | Un atajo cambió el brillo (para el aviso en pantalla) |
| `AudioService` | `DevicesChanged` / `DefaultChanged` | Cambió la lista / el predeterminado o el paso «Silencio» |
| | `Switched` / `Failed` | Prisma cambió de dispositivo / no pudo |
| `TaskbarService` | `StateChanged` | Cambió el estado de la barra o del TAP |
| `AwakeService` | `Changed` | Se activó, se apagó, o cada 30 s mientras está activo |
| `HotkeyManager` | `Changed` | Se volvieron a registrar los atajos |
| `ReportService` | `ReportCreated` | Reporte nuevo o repetido |

`MixerService` no tiene eventos: `MixerController` lo consulta cada 1,5 s y solo con el panel abierto.

## Flujos

**Guardar configuración.** La UI edita los objetos directamente por binding. `Flush()` serializa, compara con el último JSON y, si cambió, guarda y dispara `AppChanged`, que vuelve a registrar los atajos. Con la ventana de configuración abierta se llama cada 700 ms; también al cerrar el panel y al salir.

**Brillo.** El slider cambia `DisplayMonitor.Brightness` → `Request` → un escritor por monitor en segundo plano. Si llegan varios valores seguidos solo se manda el último, porque DDC/CI es lento. Al volver a detectar los monitores, los escritores en curso pasan al monitor nuevo, porque el handle anterior se libera.

**Horarios.** Un timer de 30 s busca el último horario que ya pasó (hasta una semana atrás). Un horario de amanecer o atardecer calcula su hora de cada día con `SunTimes` y la ubicación guardada (más el desfase en minutos); sin ubicación, no se ejecuta. Si el timer encuentra un horario nuevo y hay `TransitionSeconds`, el brillo va del valor actual al nuevo en pasos (entre 0,5 y 10 s cada uno); un monitor que se mueve a mano durante la transición sale de ella. Cada ejecución tiene una clave (id + fecha) y se aplica **una sola vez**. Por eso un ajuste manual dura hasta el próximo horario, y por eso al reiniciar Prisma se aplica de nuevo el vigente. `_scheduleByMonitor` recuerda qué horario recibió cada monitor: si uno se conecta después, o no aceptó el cambio, `CatchUpSchedule` lo pone al día en la siguiente detección sin tocar a los demás.

**Nivel resaltado en el panel.** Se deduce del brillo real, con 1 punto de tolerancia. No indica el último botón tocado. Si dos niveles coinciden, gana el último aplicado y después el del horario.

**Instalar.** `build.ps1 -Install` publica, le pide a Prisma que se cierre (`Prisma.exe --exit` → `WM_EXIT` a la ventana oculta; si no responde en 5 s, lo termina), reemplaza la carpeta instalada y lo abre. Si la copia falla, vuelve la versión anterior.

**Paquete de la Store.** `packaging/build-msix.ps1` publica la app *self-contained* en `build/msix/layout`, genera los logos desde `assets/prisma-1024.png` (cinco escalas, y el ícono de la barra en tamaños exactos con y sin placa), arma `resources.pri` con `makepri` para que Windows elija el tamaño, completa `packaging/AppxManifest.xml` con `identity.json` y la versión (`X.Y.Z.0`) y arma `build/msix/Prisma-X.Y.Z.0-x64.msix` con `makeappx`. Con `-Sign` lo firma con un certificado de prueba para instalarlo en local. Empaquetada, la app se detecta con `AppEnvironment.IsPackaged` y cambia tres cosas: el inicio con Windows usa la `StartupTask` del manifiesto (`AutoStart`), el TAP se carga desde la carpeta del paquete sin copiarlo (`TapClient`) y las rutas que se abren con el shell se traducen (`ShellPath`).

**Idioma.** Al crear `AppServices`, antes de cualquier ventana o menú, `L.Load(L.Resolve(General.Language, cultura de Windows))` carga el JSON embebido del idioma. Cada texto de la UI pasa por `L.T("…")` / `L.F("… {0}", x)` en C# o `{l:T '…'}` en XAML, con el texto en español como clave; lo que falte en un idioma se ve en español. Cambiar el idioma en General guarda la opción y ofrece «Reiniciar ahora» (`App.Restart`): los textos se traducen al crearse, así que no cambian en caliente. El test `LocalizationTests.EveryTextIsTranslated` lee el código y falla si un texto no está en todos los JSON o si una traducción cambia los `{0}`.

**Release.** Se sube `<Version>` en `Directory.Build.props`, se escribe `docs/releases/vX.Y.Z.md` y se empuja el tag `vX.Y.Z`. La CI verifica que el tag, la versión y las notas coincidan antes de compilar, y publica el release con `Prisma-X.Y.Z-win-x64.zip`, su `.sha256` y las notas como texto. Los pasos, incluida la Store, están en la skill `release`.

**Barra de tareas.** Hooks de eventos de ventanas → espera de 40 ms → `Evaluate` arma la lista de ventanas por monitor → `TaskbarStateResolver` elige la apariencia de cada barra → se aplica el acento a esa ventana y se le manda al TAP su estado (`WM_SET_TASKBAR`, con el HWND de la barra). Además, el de la principal va como estado por defecto (`SET_FLAGS` + `SET_BACKDROP`): es el único que entiende un TAP v1/v2. Cada 1,5 s se reaplica, porque explorer a veces lo resetea.

**TAP.** `TapClient` copia la DLL a `%LOCALAPPDATA%\Prisma\tap` y la carga en explorer con `InitializeXamlDiagnosticsEx`. La DLL responde HELLO por `WM_COPYDATA` y después informa cuántos elementos encontró. Cada elemento se asocia a su barra subiendo por el árbol hasta el `DesktopWindowXamlSource` de su isla XAML, cuya ventana raíz es `Shell_TrayWnd` o `Shell_SecondaryTrayWnd`; si no lo encuentra, usa el estado por defecto y el status lo muestra (`bound` < `fill`). Si falta alguno, se genera un reporte con el árbol XAML. Si Prisma se cierra, la DLL lo detecta y restaura la barra.

**Audio.** Core Audio avisa en un hilo del sistema; se pasa al de la UI con una espera de 400 ms. El cambio de predeterminado usa `IPolicyConfig`.

## Decisiones

| Decisión | Por qué |
|---|---|
| Un solo exe con todo, sin plugins | Reemplazar varias apps residentes por una, con una única configuración |
| `Prisma.Core` separado y sin dependencias de Windows | Es lo que se puede testear sin hardware ni sesión gráfica |
| Sin DI ni MVVM: `AppServices` a mano y code-behind | La app es chica; alcanza con un punto de composición |
| Configuración editada por referencia y comparada por JSON | Evita notificaciones de cambio en cada propiedad |
| `Shell_NotifyIcon` directo | No sumar WinForms solo por el ícono |
| `taskbar.json` idéntico al de TranslucentTB | Importar la configuración existente y seguir usando su documentación |
| TAP dentro de explorer | En Windows 11 el fondo XAML de la barra tapa el efecto de `SetWindowCompositionAttribute`; hay que ocultarlo desde adentro |
| Desenfoque y acrílico como pincel del fondo XAML (TAP v2) | Los acentos Blur y Acrylic de Win32 se ven negros sobre la barra (verificado en el build 26300) |
| Desenfoque con un `GaussianBlur` propio de Composition (TAP v3); acrílico sigue con `AcrylicBrush` | El `AcrylicBrush` tiene el radio fijo (~30 px) y con tinte 0 casi no deja ver. El efecto se describe a mano (`D2DEffect`) para no meter Win2D en explorer. Si Composition lo rechaza, vuelve al acrílico sin luminosidad |
| Estado del TAP por barra (TAP v3) | Con un estado global, el secundario recibía el fondo de la principal mezclado con su propio acento |
| Inyectar una copia de la DLL, con hash en el nombre | explorer la deja bloqueada; así se puede actualizar la app |
| Modo seguro tras 3 caídas de explorer en 2 minutos | No dejar inutilizable el escritorio si Windows cambia |
| Reportes que se notifican una vez por build de Windows | La parte frágil depende de detalles internos de Windows; avisa sin molestar en cada arranque |
| Interfaces no documentadas para el audio (`IPolicyConfig`, `AudioPolicyConfig`) | No hay API pública. Si falta la segunda, solo se oculta «Reproducir en» |
| El mezclador consulta en vez de suscribirse | Sin costo con el panel cerrado y sin callbacks COM por sesión |
| Apps identificadas por exe o familia de paquete | La ruta cambia con cada versión (Discord, apps de la Store) |
| Los horarios apuntan a niveles por nombre | Es legible en el JSON; al renombrar un nivel se actualizan, y al borrarlo pasan a brillo propio |
| El ajuste manual no pausa la programación | El próximo horario siempre manda. Confirmado por el usuario el 2026-12-16 |
| El panel resalta el nivel según el brillo real | Marcar «Tarde» con otro brillo en pantalla sería engañoso |
| Un monitor que reaparece solo recibe el horario si se lo perdió | Reaplicarlo siempre pisaría un ajuste manual en cada reconexión breve |
| Traducción estilo gettext: el texto en español es la clave, en JSON embebidos en `Prisma.Core` | Los `.resx` obligan a inventar un identificador por texto y separan el texto del código; con la clave en español el código se sigue leyendo igual y lo que falte se ve en español. Va en `Prisma.Core` para que los textos de ahí (días, horarios) también se traduzcan y se puedan testear |
| Logs, reportes de diagnóstico y textos de los issues quedan en español | Son para el desarrollador, no para el usuario |
| Idiomas: es, en, pt-BR, fr, de, it, zh-Hans, ja, ru. «Automático» cae en inglés si Windows está en otro idioma; cualquier chino cae en zh-Hans | Los más usados en Windows. Inglés es el más probable de entender |
| Amanecer y atardecer con ubicación escrita a mano, calculados sin red | Pedir la ubicación a Windows exige un permiso y consultar un servicio contradiría la política de privacidad. La ecuación de salida del sol da ±2 min, de sobra para el brillo |
| La transición gradual solo corre cuando cambia el horario con Prisma abierto | Al arrancar o al volver de la suspensión se quiere el brillo correcto ya, no una rampa desde un valor viejo |
| Ocultar un monitor solo lo saca del panel | Los atajos y los horarios lo siguen cambiando; para no tocarlo está la casilla de cada horario |
| El idioma se aplica al reiniciar | Traducir en caliente exigiría bindings en cada texto; cambiar de idioma es raro |
| El paso «Silencio» se guarda en la configuración (`MutedDevice`) | Si Prisma se cierra en silencio, al volver lo retoma y el siguiente atajo lo desactiva. Quitar el silencio al salir subiría el volumen de golpe |
| Una versión de desarrollo (exe dentro de una carpeta con `Prisma.sln`) no toca el inicio con Windows | Antes, probarla dejaba a Windows arrancando esa copia en vez de la instalada |
| Un archivo dañado no frena el arranque: se aparta como `.broken` y se avisa | La configuración vuelve a los valores por defecto con una notificación; el índice de reportes, sin aviso, porque lo peor es repetir uno. Si el arranque falla igual, Prisma muestra el error y se cierra en vez de quedar vivo sin ícono |
| Solo tema oscuro | Un único juego de estilos |
| Licencia MIT | El 2026-12-17 se comparó el código con TranslucentTB y SoundSwitch (GPL-3.0), EarTrumpet, Twinkle Tray y PowerToys (MIT): solo coinciden técnicas, APIs de Windows y código repetitivo, sin código copiado. Sin obra derivada de GPL, se eligió la licencia más simple y compatible con la Store. **Antes de copiar o traducir código de un proyecto GPL, consultar: obligaría a cambiar la licencia de todo Prisma** |
| MSIX *self-contained*, armado con `makeappx` y no con un proyecto de empaquetado | La Store no instala el runtime de .NET de escritorio. Un script no depende de Visual Studio y se puede correr en la CI |
| Sin la capacidad restringida `unvirtualizedResources` | Necesita aprobación de Microsoft. Alcanza con cargar el TAP desde el paquete y traducir las rutas que se abren con el shell |
| Si Windows abre una segunda copia al iniciar sesión, se cierra sin abrir nada | Con la versión zip y la de la Store instaladas, arrancan las dos: la segunda no tiene que abrir la configuración. Una clave `Run` de la versión zip no se puede borrar desde el paquete, porque Windows aísla sus escrituras en el registro |
| Distribución en zip *framework-dependent*, sin instalador | Primera versión: lo mínimo que funciona. Si falta el runtime de .NET, Windows ofrece instalarlo. El instalador real va a ser el MSIX de la Store |
| El tag manda y la CI verifica versión y notas | Un tag que no coincide con `<Version>` publicaría un exe con otro número; se corta antes de compilar |
| La skill `release` solo se lanza a mano | Publicar es visible para todos y no se deshace |
| Archivos de Claude Code en `.claude/`, dentro del repo público | Se probó tenerlos en un repo privado aparte (`Prisma-Dev`) clonado en `.claude/`, y se descartó el 2026-12-17: no tienen nada sensible y el segundo repo solo sumaba pasos (clonarlo en cada PC, commitear y sincronizar por separado). Lo único local, `settings.local.json`, está en `.gitignore` |
| Sitio estático (HTML y CSS, con un script opcional) | No necesita build. La versión y el tamaño de la descarga los lee de la API de GitHub, así que no hay que tocar el sitio en cada release. Sin cookies, estadísticas ni recursos de terceros, para que la política de privacidad sea corta y cierta |

## Pendientes

Relevamiento del 2026-12-16, hecho leyendo el código y el log. Sale de leer el código: nada de esto se reprodujo. Los números no se reutilizan; los que faltan ya se resolvieron.

### Para corregir

| # | Problema | Dónde |
|---|---|---|
| C15 | TAP v3 verificado el 2026-12-17 (build 26300): cada fondo se asocia a su barra y el desenfoque con radio funciona en la principal. Falta ver el secundario en estado de desenfoque. Si `bound` < `fill` en el log, no se encontró el `DesktopWindowXamlSource` en el árbol | `ExplorerTap.cpp` → `ResolveTaskbar`, `MakeBlurBrush` |

### Para agregar

| # | Idea |
|---|---|
| A11 | Revisión de las traducciones por hablantes nativos: todas las hizo Claude, y las de zh-Hans, ja y ru son las menos probadas |

### Para la Store

Lo que falta para que la Store quede al día. Cada versión sale también por la Store con la sección 7 de la skill `release` (paquete, ficha y novedades en cada idioma, capturas y mockups, envío).

| # | Qué | Por qué |
|---|---|---|
| S1 | Probar el MSIX instalado: que la barra se vuelva transparente con el TAP cargado desde `WindowsApps`, que el inicio con Windows funcione, que tome la configuración de una versión zip anterior y que «Abrir carpeta» muestre los archivos. Después, pasar el Windows App Certification Kit (`appcert.exe`, como administrador) | El código ya está (`packaging/`, `AutoStart`, `TapClient`, `ShellPath`), pero sin instalarlo no se probó |
| S2 | Primer envío en certificación (Store ID `9PP3V7G8XRQS`), con publicación automática al aprobarse: paquete con identidad real, gratis, IARC (Todos / PEGI 3) y la ficha en español (`packaging/store/es/`) | La reserva del nombre vence el 2027-03-17 |
| S3 | Segundo envío, con el paquete en nueve idiomas: la Store pide una ficha por idioma del manifiesto (en, pt-BR, fr, de, it, zh-Hans, ja, ru), con su texto, capturas de la app en ese idioma y mockups (`packaging/store/<idioma>/`, como `es/`; los textos de los mockups van en `<idioma>/textos.json`) | El primer envío se mandó solo en español, antes de traducir la app |

### Distribución

| # | Problema |
|---|---|
| D1 | El zip no está firmado: Windows muestra SmartScreen la primera vez. Se resuelve con la Store (S1) o con un certificado (por ejemplo, Azure Trusted Signing) |
