@echo off
setlocal
cd /d "%~dp0"
where node >nul 2>nul || (start "" "%~dp0src\ui\index.html" & exit /b 0)
node scripts\preview-windows.cjs
