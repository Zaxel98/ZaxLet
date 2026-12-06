# Dev build: publishes ZaxLet to artifacts\dev (the folder you run from), adds the phone APK when it was built,
# and refreshes the "ZaxLet (dev).lnk" shortcut in the repo root. Needs the .NET 8 SDK (the portable one in .dotnet is used when present).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $root '.dotnet\dotnet.exe'; if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$out = Join-Path $root 'artifacts\dev'
$flags = @(); if (Test-Path (Join-Path $root 'dev\telemetry')) { $flags += '-p:Telemetry=true' }   # private usage counters, only when dev\ exists
& $dotnet publish (Join-Path $root 'src\ZaxLet\ZaxLet.csproj') -c Release -o $out --no-self-contained @flags
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$apk = Join-Path $root 'android\ZaxLet.apk'; if (Test-Path $apk) { Copy-Item $apk $out -Force }
$lnk = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $root 'ZaxLet (dev).lnk'))
$lnk.TargetPath = Join-Path $out 'ZaxLet.exe'; $lnk.WorkingDirectory = $out; $lnk.Save()
"$out\ZaxLet.exe"
