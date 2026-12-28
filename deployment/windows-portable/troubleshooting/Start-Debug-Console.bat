@echo off
setlocal
REM Optional troubleshooting launcher: runs Jellyfin Server in a visible console window.
REM For normal daily use, double-click MyJellyfin.Tray.exe in the parent folder instead.
set "SCRIPT_DIR=%~dp0"
set "SERVER_DIR=%SCRIPT_DIR%.."
if not exist "%SERVER_DIR%\jellyfin.exe" (
    echo [ERROR] Could not find jellyfin.exe in "%SERVER_DIR%".
    echo Keep this script inside the troubleshooting\ folder next to jellyfin.exe.
    exit /b 1
)

echo Starting Jellyfin in Portable Mode (debug console) from "%SERVER_DIR%"...
"%SERVER_DIR%\jellyfin.exe" --portable %*
exit /b %ERRORLEVEL%
