@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -File "%~dp0native-windows\Build-Windows.ps1" || (pause & exit /b 1)
echo AragoniteLauncher.exe est disponible dans ce dossier.
pause
