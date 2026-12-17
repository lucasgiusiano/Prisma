---
name: release
description: Saca una versión nueva de Prisma (sube la versión, escribe las notas, etiqueta y publica el release de GitHub) y, cuando esté habilitado, la manda a la Microsoft Store. Usar cuando se pida "sacar una versión", "hacer un release", "publicar vX.Y.Z" o "subir a la Store".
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

## 7. Microsoft Store

> **Todavía no está habilitado.** El paquete MSIX ya se arma (`packaging/`), pero faltan los pendientes de la tabla «Para la Store» en `docs/ARQUITECTURA.md` (S1–S4): probarlo instalado, la identidad real y la ficha. Hasta que estén hechos, saltá esta sección y avisale al usuario que la Store queda pendiente. **La reserva del nombre vence el 2027-03-17** si no se envía antes.

Cuando esté habilitada, en cada versión:

1. La versión del paquete es `X.Y.Z.0`: la Store exige que el cuarto número sea 0. Sale de `<Version>`; no la cambies a mano en el manifiesto.
2. Generá el paquete con `.\packaging\build-msix.ps1` (sale `build\msix\Prisma-X.Y.Z.0-x64.msix`; `identity.json` tiene que tener `Pending: false`) y verificalo con el Windows App Certification Kit antes de subirlo: `appcert.exe test -appxpackagepath <msix> -reportoutputpath build\msix\wack.xml`, como administrador.
3. Instalá el MSIX en limpio y probá lo que cambia respecto del zip: que la barra se vuelva transparente (que explorer cargue la DLL desde el paquete), que arranque con Windows (StartupTask) y que la configuración se conserve al actualizar.
4. Subilo desde Partner Center (*Apps y juegos → Prisma → Nuevo envío*), o con la Microsoft Store Developer CLI (`msstore publish`). Reutilizá la ficha del envío anterior y actualizá «Novedades de esta versión» con un resumen de `docs/releases/vX.Y.Z.md`.
5. URL de la política de privacidad para la ficha: `https://prisma.lucasgiusiano.uy/privacidad` (también responde `/privacy`). Sitio web: `https://prisma.lucasgiusiano.uy`.
6. En la ficha no uses nombres de otros productos como gancho (TranslucentTB, PowerToys…): una mención aclaratoria como «importa la configuración de TranslucentTB» está bien. En las notas para el revisor, explicá que Prisma carga una DLL en explorer con `InitializeXamlDiagnosticsEx` para modificar la barra y por qué declara `runFullTrust`.
7. La certificación tarda de horas a días. No hace falta esperarla para cerrar el release de GitHub: dejale al usuario el estado del envío.

Mandar un envío a la Store también es publicar: pedí confirmación antes, como en el paso 5.

## 8. Cierre

Volvé a correr [la skill `sync`](../sync/SKILL.md): confirma que los dos repos quedaron iguales a GitHub (y ofrece subir lo que haya cambiado durante el release, por ejemplo esta misma skill).

Contale al usuario el link del release, qué se publicó y cualquier paso que haya quedado pendiente (por ejemplo, la Store).
