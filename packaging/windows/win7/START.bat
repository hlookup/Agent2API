@echo off
setlocal
cd /d "%~dp0"
if "%AGENT2API_PROXY_PORT%"=="" set AGENT2API_PROXY_PORT=3065
if "%AGENT2API_PROXY_HOME%"=="" set AGENT2API_PROXY_HOME=%~dp0data
if "%AGENT2API_UI_DIR%"=="" set AGENT2API_UI_DIR=%~dp0ui
echo ============================================================
echo  Agent2API v5.0.0 for Windows 7 SP1 (Headless Server)
echo  Tip: run Agent2API.exe for embedded WebView2 desktop window.
echo  Panel: http://127.0.0.1:%AGENT2API_PROXY_PORT%/
echo  Data : %AGENT2API_PROXY_HOME%
echo  Press Ctrl+C or close this window to stop.
echo ============================================================
"%~dp0agent2api-server.exe" %*
echo.
echo Server exited with code %ERRORLEVEL%
pause
