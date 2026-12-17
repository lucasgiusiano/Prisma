---
name: sync
description: Sincroniza los dos repos de Prisma (el de la app y Prisma-Page) con GitHub. Trae lo nuevo, ofrece subir lo pendiente y avisa si algo local o secreto quedó en seguimiento. Usar al empezar o terminar de trabajar, al cambiar de PC, o cuando se pida "sincronizar" o "sync".
argument-hint: "[pull|push]  (sin argumento: las dos cosas)"
disable-model-invocation: true
---

# Sincronizar los repos de Prisma

Prisma se trabaja en dos repos, cada uno en su carpeta y con su propio `git`:

| Repo | Carpeta (desde la raíz de la app) | Visibilidad | Push |
|---|---|---|---|
| `lucasgiusiano/Prisma` | `.` | Público (incluye `.claude/`) | Pedir OK: es publicar |
| `lucasgiusiano/Prisma-Page` | `..\Prisma-Page` | Privado, pero Netlify publica `main` en el sitio | Pedir OK: es publicar |

Los comandos van con `git -C <carpeta>`, desde la raíz de la app. Todo en `main`. Si un repo está en otra rama, avisá y no lo toques.

`$ARGUMENTS`: `pull` solo trae, `push` solo sube, vacío hace las dos cosas.

## 1. Que estén los dos

Si falta `..\Prisma-Page`, avisá y seguí con el otro. Solo clonalo si el usuario quiere tocar el sitio.

## 2. Estado

```powershell
foreach ($d in '.', '..\Prisma-Page') {
  if (Test-Path "$d\.git") {
    git -C $d fetch --quiet origin
    "== $d"; git -C $d status --short --branch
  }
}
```

`status --branch` muestra `[ahead N]`, `[behind N]` o los dos. Resumile al usuario en una tabla: repo, cambios sin commitear, commits para subir, commits para traer.

## 3. Control de fugas (siempre)

Todo lo que está en seguimiento en el repo de la app es público, `.claude/` incluido:

```powershell
git ls-files | Select-String -Pattern '(^|/)(settings\.local\.json|\.env[^/]*|.*\.pfx|.*\.pem)$'
git check-ignore -q .claude/settings.local.json; $?    # tiene que dar True
```

Si el primero devuelve algo, o el segundo da `False`, pará y avisá: hay que sacarlo del seguimiento (`git rm --cached`) y revisar `.gitignore` antes de cualquier push. Antes de subir cambios en `.claude/`, mirá el diff: ahí no van tokens, rutas con datos personales ni correos.

## 4. Traer (`pull`)

Por repo:
- Sin cambios locales: `git -C <d> pull --ff-only`.
- Con cambios locales: `git -C <d> pull --rebase --autostash`. Son trabajo del usuario: no los commitees por tu cuenta.
- Si hay conflicto: `git -C <d> rebase --abort` (o `git stash pop` si quedó el autostash), mostrá qué archivos chocan y preguntá. Nunca resuelvas descartando cambios de un lado.

Si llegó algo nuevo en `.claude/CLAUDE.md` o en las skills, decilo: cambia cómo se trabaja desde esta sesión.

## 5. Subir (`push`)

Si algún repo tiene commits para subir (`ahead`), mostrá cuáles (`git -C <d> log origin/main..HEAD --oneline`) y pedí OK antes del `push`. El push de Prisma-Page publica el sitio en el momento. Los cambios sin commitear no los commitees solo: listalos y preguntá.

## 6. Cierre

Repetí el paso 2 y mostrá el estado final: lo ideal es los dos en `## main...origin/main` sin cambios. Nombrá lo que haya quedado pendiente y por qué.
