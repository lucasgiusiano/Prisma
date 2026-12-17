---
name: release
description: Saca una versión nueva de Prisma: sube la versión, escribe las notas, etiqueta y publica el release de GitHub, y la manda a la Microsoft Store con la ficha, las novedades y las capturas al día en todos los idiomas. Usar cuando se pida "sacar una versión", "hacer un release", "publicar vX.Y.Z" o "subir a la Store".
argument-hint: "[patch|minor|major|X.Y.Z]"
disable-model-invocation: true
---

# Release de Prisma

Publicar es visible para todos y difícil de deshacer: **antes del `git push` del tag, mostrale al usuario la versión y las notas, y esperá su OK.** Hasta ese punto todo es local y reversible.

La CI (`.github/workflows/build.yml`) hace el trabajo pesado cuando llega un tag `vX.Y.Z`: verifica que coincida con `<Version>` de `Directory.Build.props` y que existan las notas `docs/releases/vX.Y.Z.md`, compila la DLL nativa y la app, corre los tests y publica el release con `Prisma-X.Y.Z-win-x64.zip` y su `.sha256`. Esta skill deja todo listo para que eso no falle.

## 1. Punto de partida

Primero sincronizá los dos repos siguiendo [la skill `sync`](../sync/SKILL.md) (solo traer; el push todavía no). Así el release parte del `main` de GitHub, y el control de fugas confirma que nada local o secreto va a quedar dentro del tag.

```powershell
git switch main
git status --short                      # tiene que estar vacío
git describe --tags --abbrev=0          # última versión publicada
git log "$(git describe --tags --abbrev=0)..HEAD" --oneline
```

Si no hay commits nuevos desde el último tag, no hay nada que publicar: decilo y pará. Si `git status` muestra cambios que no son de esta tarea, preguntá antes de seguir.

## 2. Elegir el número

SemVer. Mientras sea `0.x`: `minor` para funciones nuevas o cambios de formato de la configuración, y `patch` para arreglos. Si el usuario pasó un argumento (`$ARGUMENTS`), usalo; si no, proponé uno a partir del log y confirmalo junto con las notas. Para una versión de prueba se usa `X.Y.Z-beta.N`: la CI la marca como *pre-release*.

## 3. Verificar antes de tocar nada

```powershell
dotnet test tests/Prisma.Core.Tests
.\build.ps1 -Publish        # si cambió native/, desde Developer PowerShell (ver CLAUDE.md)
```

`publish\` tiene que incluir `Prisma.exe`, `PrismaExplorerTap.dll`, `LICENSE.txt` y `THIRD-PARTY-NOTICES.md`. No uses `-Install`: cierra el Prisma del usuario.

Revisá también si alguna dependencia nueva de los `.csproj` o de `native/` tiene que figurar en `THIRD-PARTY-NOTICES.md`.

## 4. Preparar el commit de la versión

1. `Directory.Build.props` → `<Version>X.Y.Z</Version>`.
2. `docs/releases/vX.Y.Z.md`: las notas del release, en español rioplatense y para quien **usa** la app, no para quien la programa. Este es el modelo (copiá la estructura de la versión anterior):
   - Una línea con lo más importante.
   - `## Novedades`, `## Arreglos`: solo lo que el usuario nota. Salen del log, traducidos a efectos visibles. Sin nombres de clases.
   - `## Instalar o actualizar`: el nombre exacto del zip, y si hace falta reiniciar explorer (cuando cambió `native/`) o algún paso extra.
   - `## Limitaciones conocidas`, si cambiaron.

   Estas notas son la base de «Novedades de esta versión» en la Store (sección 7.3).
3. `README.md`, si cambió algo visible (funciones, atajos, requisitos, instalación).
4. `docs/ARQUITECTURA.md`: borrá de «Pendientes» lo que se resolvió y actualizá la fecha de revisión si hiciste una completa.
5. Commit: `Release vX.Y.Z`.
6. **Sitio** (`..\Prisma-Page`, <https://prisma.lucasgiusiano.uy>): la versión y el tamaño los saca solo de la API de GitHub, pero el texto no. Si la versión cambia funciones, atajos, requisitos o instalación, actualizá `index.html`. Si cambia qué guarda o envía la app, actualizá `privacidad.html` y su fecha **antes** de publicar. Esos cambios se pushean a `main` de `Prisma-Page` en la sección 5, junto con el tag.

## 5. Confirmar y publicar

Mostrale al usuario el número y las notas. Con su OK:

```powershell
git tag -a vX.Y.Z -m "Prisma X.Y.Z"
git push origin main
git push origin vX.Y.Z
```

## 6. Seguir la CI y revisar el release

Con GitHub CLI (`winget install GitHub.cli` si falta y el usuario está de acuerdo): `gh run watch`, después `gh release view vX.Y.Z`. Sin `gh`, en `https://github.com/lucasgiusiano/Prisma/actions`.

El release tiene que tener el zip, el `.sha256` y las notas. Bajá el zip y comprobá que el hash coincide y que trae los archivos del paso 3.

**Si la CI falla:**
- Antes de que exista el release (falló la verificación, el build o los tests): corregí en `main` y volvé a crear el tag sobre el commit nuevo. `git tag -d vX.Y.Z; git push origin :refs/tags/vX.Y.Z`, y después el paso 5.
- Si el release ya se publicó y alguien pudo bajarlo, no se reescribe: sacá `X.Y.Z+1`.

## 7. Microsoft Store (Partner Center)

La app está en la Store (ID `9PP3V7G8XRQS`, <https://partner.microsoft.com/dashboard> → *Apps y juegos* → Prisma). Cada versión de GitHub tiene que salir también ahí, con la ficha al día en **todos** los idiomas del paquete. Si en `docs/ARQUITECTURA.md` → «Para la Store» queda algún pendiente (S1–S3), resolvelo en este envío o avisale al usuario qué falta.

Mandar un envío también es publicar: **mostrale al usuario el resumen del envío (versión, idiomas, novedades) y esperá su OK antes de «Enviar a la Store».** El inicio de sesión en Partner Center, las contraseñas y cualquier aceptación de términos los hace el usuario.

### 7.1 Paquete

1. La versión del paquete es `X.Y.Z.0`: la Store exige que el cuarto número sea 0. Sale de `<Version>`; no la cambies a mano en el manifiesto. Las versiones `-beta` no van a la Store.
2. `.\packaging\build-msix.ps1` → `build\msix\Prisma-X.Y.Z.0-x64.msix`. `identity.json` tiene que tener `Pending: false`.
3. Windows App Certification Kit, como administrador: `appcert.exe test -appxpackagepath <msix> -reportoutputpath build\msix\wack.xml`. Tiene que dar *PASSED*; si algo falla, se arregla antes de subir.
4. Si cambió `native/`, `packaging/` o algo que dependa de `AppEnvironment.IsPackaged`, probá el paquete instalado: `.\packaging\build-msix.ps1 -Sign`, instalalo y comprobá que la barra se vuelve transparente, que arranca con Windows y que conserva la configuración al actualizar. Después desinstalá esa copia de prueba: tiene otra firma que la de la Store.

### 7.2 Idiomas del envío

Los idiomas de la ficha son los `<Resource Language="…">` de `packaging/AppxManifest.xml` (hoy: es, en, pt-BR, fr, de, it, zh-Hans, ja, ru). La Store pide una ficha completa por cada uno. Si se agregó un idioma a la app, en este envío se crea su ficha (7.3) y sus imágenes (7.4); en Partner Center aparece solo al subir el paquete, en *Listas de Store*.

### 7.3 Ficha y novedades, en cada idioma

Cada idioma tiene `packaging/store/<idioma>/ficha.md` con la misma estructura que `es/ficha.md`: Descripción, Características, Términos de búsqueda, Otros datos, Notas para la certificación y **Novedades de esta versión**.

1. **Primero el español.** Compará `es/ficha.md` con el README y con el log de la versión: cada función nueva que el usuario nota entra en la descripción y en «Características»; lo que se quitó, sale. Escribí «Novedades de esta versión» a partir de `docs/releases/vX.Y.Z.md`: tres a seis viñetas cortas, sin «Arreglos» internos ni nombres de clases.
2. **Después, cada idioma.** Traducí el español completo a `<idioma>/ficha.md` (si la carpeta no existe, creala copiando `es/`). Usá para cada función el mismo nombre que tiene en la app (`src/Prisma.Core/Localization/<idioma>.json`), así la ficha y la interfaz coinciden. Los términos de búsqueda no se traducen palabra por palabra: elegí lo que alguien buscaría en ese idioma.
3. **Límites de Partner Center:** descripción hasta 10 000 caracteres; hasta 20 características de 200 caracteres; hasta 7 términos de búsqueda de 30 caracteres; novedades hasta 1500 caracteres. Contalos antes de pegar.
4. **Reglas de la ficha:** no uses nombres de otros productos como gancho (TranslucentTB, PowerToys, Twinkle Tray…); una mención aclaratoria como «importa la configuración de TranslucentTB» está bien. Nada de precios, comparaciones ni promesas que la app no cumpla. Las notas para la certificación quedan en inglés en todas las fichas.
5. **Otros datos**, iguales en todos los idiomas: sitio `https://prisma.lucasgiusiano.uy`, política de privacidad `https://prisma.lucasgiusiano.uy/privacidad`, soporte `https://github.com/lucasgiusiano/Prisma/issues`. Si la versión cambia qué guarda la app, la política se corrige antes (sección 4, paso 6).

Las fichas se commitean junto con el resto del release (`packaging/store/` es público: nada personal).

### 7.4 Capturas y mockups, en cada idioma

Hacen falta en los idiomas nuevos y cuando cambió algo visible en las pantallas que aparecen en las capturas. Si no cambió nada, se reutilizan las del envío anterior.

1. **Capturas de la app en ese idioma.** Cambiá el idioma en *General → Idioma → Reiniciar ahora* (es la instalación del usuario: avisale y al terminar volvé a dejar el idioma que tenía). Capturá la ventana de configuración en cada página y el panel rápido, con estos nombres, en una carpeta del scratchpad (no en el repo: las crudas pueden mostrar nombres de monitores, dispositivos o carpetas del usuario; revisalas antes de usarlas):
   `01-inicio.png`, `02-barra-de-tareas.png`, `03-brillo.png`, `04-audio.png`, `05-selector-de-color.png`, `06-extraer-texto.png`, `07-mantener-despierto.png`, `09-panel.png`.
2. **Textos de los mockups.** En `packaging/store/<idioma>/textos.json`, siete pares `[título, texto]` traducidos de los de `make_mockups.py` (mismo orden; el título admite `<br>` y `<span>` para el degradé). Sin ese archivo, salen en español.
3. **Generarlos:** `python packaging/store/make_mockups.py <carpeta_capturas> assets/prisma.svg packaging/store/<idioma>`. Deja `captura-01…07.png` (1920×1080), `hero-16x9.png`, `caja-1x1.png` y `poster-2x3.png`, y una carpeta `_html` que no se commitea. Mirá cada imagen: que ningún texto se corte ni se salga del recuadro (en alemán y ruso los títulos son más largos; acortalos en `textos.json`).

### 7.5 Envío en Partner Center

1. *Prisma → Nuevo envío* (o *Actualizar* sobre el último). Si el anterior sigue en certificación, no se puede abrir otro: esperá o preguntale al usuario si cancelarlo.
2. **Paquetes:** subí el `.msix` nuevo y quitá el anterior. Esperá la validación: si se queja de la versión o de la identidad, revisá `identity.json` y `<Version>`.
3. **Listas de Store**, en cada idioma: pegá la descripción, las características, los términos y las novedades de su `ficha.md`; reemplazá las capturas y las imágenes si cambiaron. Los idiomas del paquete sin ficha bloquean el envío.
4. **Propiedades, Disponibilidad y Clasificación por edades:** no cambian salvo que la versión lo pida (categoría Utilidades y herramientas; gratis; IARC ya respondido). Si una función nueva cambia las respuestas del cuestionario de privacidad o de edades, avisale al usuario.
5. **Opciones de envío → Notas para la certificación:** las de la ficha. Si cambió algo del TAP o de los permisos, actualizalas.
6. **Publicación:** automática al aprobarse, como en los envíos anteriores.
7. Mostrale al usuario el resumen y, con su OK, *Enviar a la Store*. La certificación tarda de horas a días: no hace falta esperarla para cerrar el release. Dejale el estado del envío.

## 8. Cierre

Volvé a correr [la skill `sync`](../sync/SKILL.md): confirma que los dos repos quedaron iguales a GitHub (y ofrece subir lo que haya cambiado durante el release, por ejemplo esta misma skill).

Contale al usuario el link del release, qué se publicó, el estado del envío a la Store (en qué idiomas, si quedó en certificación) y cualquier paso que haya quedado pendiente.
