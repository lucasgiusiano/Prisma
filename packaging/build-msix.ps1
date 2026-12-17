# Arma el paquete MSIX de Prisma para la Microsoft Store.
#   .\packaging\build-msix.ps1         -> build\msix\Prisma-X.Y.Z.0-x64.msix, sin firmar (la Store lo firma al publicarlo)
#   .\packaging\build-msix.ps1 -Sign   -> además lo firma con un certificado de prueba, para instalarlo en esta PC
# Necesita build\native\PrismaExplorerTap.dll (.\build.ps1 la genera) y el Windows SDK (makeappx, signtool).
param([switch]$Sign)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

function Assert-LastExit([string]$What) {
    if ($LASTEXITCODE -ne 0) { throw "$What falló (código $LASTEXITCODE)" }
}

function Find-SdkTool([string]$Name) {
    $tool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\$Name" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (-not $tool) { throw "No se encontró $Name. Instalá el Windows SDK." }
    $tool.FullName
}

# Versión: la de Directory.Build.props, con el cuarto número en 0 (la Store lo exige). Sin sufijo -beta.
$semver = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$version = (($semver -split '-')[0]) + '.0'
$id = Get-Content packaging\identity.json -Raw -Encoding UTF8 | ConvertFrom-Json
if ($id.Pending) { Write-Warning "identity.json tiene la identidad provisoria: el paquete sirve para probar, no para la Store." }

$out = 'build\msix'
$layout = "$out\layout"
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
New-Item -ItemType Directory -Force "$layout\Images" | Out-Null

Write-Host "== Publicando Prisma $semver (self-contained)" -ForegroundColor Cyan
# Self-contained: la Store no instala el runtime de .NET de escritorio.
dotnet publish src/Prisma.App -c Release -r win-x64 --self-contained true -o $layout -p:DebugType=none
Assert-LastExit 'dotnet publish'
foreach ($f in 'Prisma.exe', 'PrismaExplorerTap.dll', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.md') {
    if (-not (Test-Path "$layout\$f")) { throw "Falta $f en el paquete" }
}

Write-Host "== Imágenes" -ForegroundColor Cyan
# Cada logo en las cinco escalas de Windows y el ícono de la barra en tamaños exactos (targetsize), con y sin
# placa de fondo (altform-unplated). resources.pri, más abajo, le dice a Windows cuál usar en cada lugar.
Add-Type -AssemblyName System.Drawing
$src = [System.Drawing.Image]::FromFile((Resolve-Path 'assets\prisma-1024.png'))
$images = (Resolve-Path "$layout\Images").Path
function Save-Logo([string]$Name, [int]$W, [int]$H, [double]$Scale) {
    $bmp = New-Object System.Drawing.Bitmap $W, $H
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $side = [int][Math]::Round([Math]::Min($W, $H) * $Scale)
    $g.DrawImage($src, [int](($W - $side) / 2), [int](($H - $side) / 2), $side, $side)
    $g.Dispose()
    $bmp.Save((Join-Path $images $Name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}
foreach ($sc in 100, 125, 150, 200, 400) {
    $f = $sc / 100
    Save-Logo "StoreLogo.scale-$sc.png" ([int](50 * $f)) ([int](50 * $f)) 1
    Save-Logo "Square44x44Logo.scale-$sc.png" ([int](44 * $f)) ([int](44 * $f)) 1
    Save-Logo "Square150x150Logo.scale-$sc.png" ([int](150 * $f)) ([int](150 * $f)) 0.66
    Save-Logo "Wide310x150Logo.scale-$sc.png" ([int](310 * $f)) ([int](150 * $f)) 0.66
}
foreach ($t in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
    Save-Logo "Square44x44Logo.targetsize-$t.png" $t $t 1
    Save-Logo "Square44x44Logo.targetsize-${t}_altform-unplated.png" $t $t 1
    Save-Logo "Square44x44Logo.targetsize-${t}_altform-lightunplated.png" $t $t 1
}
$src.Dispose()

Write-Host "== Manifiesto ($version)" -ForegroundColor Cyan
$esc = { param($v) [System.Security.SecurityElement]::Escape($v) }
$manifest = (Get-Content packaging\AppxManifest.xml -Raw -Encoding UTF8).
    Replace('$IdentityName$', (& $esc $id.IdentityName)).
    Replace('$Publisher$', (& $esc $id.Publisher)).
    Replace('$PublisherDisplayName$', (& $esc $id.PublisherDisplayName)).
    Replace('$DisplayName$', (& $esc $id.DisplayName)).
    Replace('$Version$', $version)
[IO.File]::WriteAllText((Join-Path (Resolve-Path $layout) 'AppxManifest.xml'), $manifest, (New-Object Text.UTF8Encoding $false))

Write-Host "== Recursos (resources.pri)" -ForegroundColor Cyan
$makepri = Find-SdkTool makepri.exe
$langs = ([xml]$manifest).Package.Resources.Resource | ForEach-Object Language
$priConfig = "$out\priconfig.xml"
& $makepri createconfig /cf $priConfig /dq ($langs -join '_') /pv 10.0.0 /o | Out-Null
Assert-LastExit 'makepri createconfig'
& $makepri new /pr $layout /cf $priConfig /mn "$layout\AppxManifest.xml" /of "$layout\resources.pri" /o | Out-Null
Assert-LastExit 'makepri new'

Write-Host "== Empaquetando" -ForegroundColor Cyan
$msix = "$out\Prisma-$version-x64.msix"
& (Find-SdkTool makeappx.exe) pack /d $layout /p $msix /o /h SHA256 | Out-Null
Assert-LastExit 'makeappx'

if ($Sign) {
    Write-Host "== Firmando con un certificado de prueba" -ForegroundColor Cyan
    # El Subject tiene que ser igual al Publisher del manifiesto.
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object Subject -eq $id.Publisher | Select-Object -First 1
    if (-not $cert) {
        $cert = New-SelfSignedCertificate -Type Custom -Subject $id.Publisher -KeyUsage DigitalSignature `
            -FriendlyName 'Prisma (prueba local de MSIX)' -CertStoreLocation Cert:\CurrentUser\My `
            -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    }
    Export-Certificate -Cert $cert -FilePath "$out\Prisma-prueba.cer" | Out-Null
    & (Find-SdkTool signtool.exe) sign /fd SHA256 /sha1 $cert.Thumbprint $msix | Out-Null
    Assert-LastExit 'signtool'
    Write-Host "Para instalarlo, Windows tiene que confiar en $out\Prisma-prueba.cer (Personas de confianza del equipo, requiere administrador)." -ForegroundColor Yellow
}

$mb = [Math]::Round((Get-Item $msix).Length / 1MB, 1)
Write-Host "Listo: $msix ($mb MB)" -ForegroundColor Green
