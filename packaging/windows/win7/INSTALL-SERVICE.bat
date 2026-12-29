@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-service.ps1" %*
set RC=%ERRORLEVEL%
echo.
if not "%RC%"=="0" echo INSTALL FAILED (exit %RC%). Run this file as Administrator.
pause
exit /b %RC%
