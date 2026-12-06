# Compila todo en Windows. Correr desde "Developer PowerShell for VS 2022".
#   .\build.ps1          → compila la DLL nativa y la app (Debug) y la ejecuta
#   .\build.ps1 -Publish → genera publish\ listo para usar
param([switch]$Publish)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

Write-Host "== TAP nativo (C++)" -ForegroundColor Cyan
cmake -S native/ExplorerTap -B build/native-obj -A x64 | Out-Null
cmake --build build/native-obj --config Release
New-Item -ItemType Directory -Force build/native | Out-Null
Copy-Item build/native-obj/Release/PrismaExplorerTap.dll build/native/ -Force

if ($Publish) {
    Write-Host "== Publicando" -ForegroundColor Cyan
    dotnet publish src/Prisma.App -c Release -r win-x64 --self-contained false -o publish
    Write-Host "Listo: publish\Prisma.exe" -ForegroundColor Green
} else {
    Write-Host "== App" -ForegroundColor Cyan
    dotnet run --project src/Prisma.App
}
