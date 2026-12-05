# Packs the built exe into an MSIX for the Microsoft Store.
# The Store re-signs the package with Microsoft's certificate, so the .msix is uploaded unsigned.
#
#   pwsh packaging/build-msix.ps1 -ExeDir publish -Out publish/BetterRedragonKing4KPro.msix
#
# Identity values come from Partner Center > your app > Product identity. Pass them as parameters
# or set MSIX_IDENTITY_NAME / MSIX_PUBLISHER / MSIX_PUBLISHER_DISPLAY (GitHub repository variables in CI).
param(
    [Parameter(Mandatory)] [string] $ExeDir,
    [Parameter(Mandatory)] [string] $Out,
    [string] $IdentityName = $(if ($env:MSIX_IDENTITY_NAME) { $env:MSIX_IDENTITY_NAME } else { 'rpradocamargo.BetterRedragonKingPro4K' }),
    [string] $Publisher = $(if ($env:MSIX_PUBLISHER) { $env:MSIX_PUBLISHER } else { 'CN=8BA606C9-3A23-4E80-B2BB-2011EB575C55' }),
    [string] $PublisherDisplay = $(if ($env:MSIX_PUBLISHER_DISPLAY) { $env:MSIX_PUBLISHER_DISPLAY } else { 'rpradocamargo' }),
    [string] $MakeAppx
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Split-Path $here -Parent

# Version from the csproj (X.Y.Z -> X.Y.Z.0; the Store requires the last part to be 0).
[xml]$proj = Get-Content (Join-Path $root 'src/BetterRedragonKing4KPro/BetterRedragonKing4KPro.csproj')
$ver = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$version = "$ver.0"

if (-not $MakeAppx) {
    $MakeAppx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $MakeAppx) { throw 'makeappx.exe not found. Install the Windows SDK or pass -MakeAppx.' }

$layout = Join-Path ([IO.Path]::GetTempPath()) ("msix-" + [guid]::NewGuid())
New-Item -ItemType Directory $layout | Out-Null
try {
    Copy-Item (Join-Path $ExeDir 'BetterRedragonKing4KPro.exe') $layout
    $cfg = Join-Path $ExeDir 'BetterRedragonKing4KPro.exe.config'
    if (Test-Path $cfg) { Copy-Item $cfg $layout }
    Copy-Item (Join-Path $here 'Assets') (Join-Path $layout 'Assets') -Recurse

    $m = Get-Content (Join-Path $here 'AppxManifest.xml') -Raw
    $m = $m.Replace('$IDENTITY_NAME$', $IdentityName).Replace('$PUBLISHER$', [Security.SecurityElement]::Escape($Publisher)).
            Replace('$PUBLISHER_DISPLAY$', [Security.SecurityElement]::Escape($PublisherDisplay)).Replace('$VERSION$', $version)
    Set-Content (Join-Path $layout 'AppxManifest.xml') $m -Encoding utf8

    New-Item -ItemType Directory -Force (Split-Path $Out -Parent) | Out-Null
    & $MakeAppx pack /o /d $layout /p $Out
    if ($LASTEXITCODE -ne 0) { throw "makeappx failed ($LASTEXITCODE)" }
    Write-Host "MSIX $version -> $Out"
}
finally { Remove-Item $layout -Recurse -Force -ErrorAction SilentlyContinue }
