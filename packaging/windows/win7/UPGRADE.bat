@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0upgrade-win7.ps1" %*
set RC=%ERRORLEVEL%
echo.
if not "%RC%"=="0" echo UPGRADE FAILED (exit %RC%). Please close the old server first.
pause
exit /b %RC%
