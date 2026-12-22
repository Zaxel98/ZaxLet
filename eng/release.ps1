# Release build: clean publish (no private usage counters) into artifacts\release\app, then the installer and the signed
# update archive next to it (see installer\build.ps1). Nothing here touches artifacts\dev.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $root '.dotnet\dotnet.exe'; if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$app = Join-Path $root 'artifacts\release\app'
Remove-Item $app -Recurse -Force -ErrorAction SilentlyContinue
& $dotnet publish (Join-Path $root 'src\ZaxLet\ZaxLet.csproj') -c Release -o $app --no-self-contained -p:LocalParts=false
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$apk = Join-Path $root 'android\ZaxLet.apk'
if (Test-Path $apk) { Copy-Item $apk $app -Force } else { Write-Warning 'android\ZaxLet.apk missing: run android\build.ps1 first, the phone QR download will not work.' }
& (Join-Path $root 'installer\build.ps1') -Dist $app
