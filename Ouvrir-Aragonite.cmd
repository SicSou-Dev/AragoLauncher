@echo off
setlocal
cd /d "%~dp0"
if exist AragoniteLauncher.exe (
  start "" "%~dp0AragoniteLauncher.exe"
) else if exist node_modules\electron\dist\electron.exe (
  call npm start
) else (
  call Apercu-Aragonite.cmd
)
