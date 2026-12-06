@echo off
rem Build ZaxLet into artifacts\dev\ZaxLet.exe (needs the .NET 8 SDK to build, the .NET 8 Desktop Runtime to run).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
