@echo off
setlocal
REM Launches Jellyfin Server in native Windows Portable Mode using the directory containing this script.
set "SCRIPT_DIR=%~dp0"
if not exist "%SCRIPT_DIR%jellyfin.exe" (
    echo [ERROR] Could not find jellyfin.exe in "%SCRIPT_DIR%".
    echo Place this launcher next to jellyfin.exe and run it again.
    exit /b 1
)

echo Starting Jellyfin in Portable Mode from "%SCRIPT_DIR%"...
"%SCRIPT_DIR%jellyfin.exe" --portable %*
exit /b %ERRORLEVEL%
