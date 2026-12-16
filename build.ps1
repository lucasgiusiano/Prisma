# Compila todo en Windows. Correr desde "Developer PowerShell for VS 2022".
#   .\build.ps1          -> compila la DLL nativa y la app (Debug) y la ejecuta
#   .\build.ps1 -Publish -> genera publish\ listo para usar
#   .\build.ps1 -Install -> publica y reemplaza la copia instalada (cierra Prisma y lo vuelve a abrir)
param([switch]$Publish, [switch]$Install)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Los .exe que fallan no cortan el script solos.
function Assert-LastExit([string]$What) {
    if ($LASTEXITCODE -ne 0) { throw "$What falló (código $LASTEXITCODE)" }
}

Write-Host "== TAP nativo (C++)" -ForegroundColor Cyan
$nativeDll = 'build/native/PrismaExplorerTap.dll'
if (Get-Command cmake -ErrorAction SilentlyContinue) {
    cmake -S native/ExplorerTap -B build/native-obj -A x64 | Out-Null
    Assert-LastExit 'cmake (configurar)'
    cmake --build build/native-obj --config Release
    Assert-LastExit 'cmake (compilar)'
    New-Item -ItemType Directory -Force build/native | Out-Null
    Copy-Item build/native-obj/Release/PrismaExplorerTap.dll build/native/ -Force
} elseif (Test-Path $nativeDll) {
    Write-Warning "No se encontró cmake: se usa la DLL ya compilada. Si cambiaste native/, corré esto desde Developer PowerShell for VS 2022."
} else {
    throw "Falta $nativeDll y no se encontró cmake. Corré esto desde Developer PowerShell for VS 2022."
}

if (-not ($Publish -or $Install)) {
    Write-Host "== App" -ForegroundColor Cyan
    dotnet run --project src/Prisma.App
    return
}

Write-Host "== Publicando" -ForegroundColor Cyan
dotnet publish src/Prisma.App -c Release -r win-x64 --self-contained false -o publish
Assert-LastExit 'dotnet publish'
foreach ($f in 'Prisma.exe', 'PrismaExplorerTap.dll') {
    if (-not (Test-Path "publish/$f")) { throw "Falta publish\$f" }
}
Write-Host "Listo: publish\Prisma.exe" -ForegroundColor Green
if (-not $Install) { return }

Write-Host "== Instalando" -ForegroundColor Cyan
$target = Join-Path $env:LOCALAPPDATA 'Programs\Prisma'
$backup = "$target.anterior"

# Solo los Prisma de la carpeta instalada o de este repo.
function Get-PrismaProcess {
    Get-Process Prisma -ErrorAction SilentlyContinue | Where-Object {
        $_.Path -and ($_.Path.StartsWith("$target\", 'OrdinalIgnoreCase') -or $_.Path.StartsWith("$PSScriptRoot\", 'OrdinalIgnoreCase'))
    }
}

if (Get-PrismaProcess) {
    # Cierre ordenado: guarda la configuración y restaura la barra. Las versiones viejas no conocen --exit.
    Start-Process publish\Prisma.exe -ArgumentList '--exit' -Wait
    for ($i = 0; $i -lt 20 -and (Get-PrismaProcess); $i++) { Start-Sleep -Milliseconds 250 }
    Get-PrismaProcess | Stop-Process -Force
    for ($i = 0; $i -lt 20 -and (Get-PrismaProcess); $i++) { Start-Sleep -Milliseconds 250 }
}

# La copia anterior se conserva hasta que la nueva esté completa.
if ((Test-Path $backup) -and (Test-Path $target)) { Remove-Item $backup -Recurse -Force }
try {
    if (Test-Path $target) { Move-Item $target $backup }
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item publish\* $target -Recurse -Force
} catch {
    if (Test-Path $backup) {
        if (Test-Path $target) { Remove-Item $target -Recurse -Force }
        Move-Item $backup $target
    }
    if (Test-Path "$target\Prisma.exe") { Start-Process "$target\Prisma.exe" -ArgumentList '--tray' }
    throw "No se pudo instalar; quedó la versión anterior. $_"
}
if (Test-Path $backup) { Remove-Item $backup -Recurse -Force }

Start-Process "$target\Prisma.exe" -ArgumentList '--tray'
Write-Host "Instalado en $target" -ForegroundColor Green
