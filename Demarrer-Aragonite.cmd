@echo off
setlocal
cd /d "%~dp0"
if not exist AragoniteLauncher.exe powershell.exe -NoProfile -File "%~dp0native-windows\Build-Windows.ps1" || (pause & exit /b 1)
start "" "%~dp0AragoniteLauncher.exe"
