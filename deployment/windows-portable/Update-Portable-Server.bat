@echo off
setlocal
set "SCRIPT_DIR=%~dp0"
if "%~1"=="" (
    echo Drag and drop the EXTRACTED new MyJellyfin-Portable-win-x64 folder onto this file,
    echo OR run: Update-Portable-Server.bat "C:\Path\To\New\MyJellyfin-Portable-win-x64"
    echo.
    set /p "SRC_DIR=Enter path to extracted new release folder: "
) else (
    set "SRC_DIR=%~1"
)
if "%SRC_DIR%"=="" (
    echo [ERROR] No source folder provided.
    exit /b 1
)
powershell -ExecutionPolicy Bypass -File "%SCRIPT_DIR%Update-Portable-Server.ps1" -SourcePackageDir "%SRC_DIR%" -TargetDir "%SCRIPT_DIR%"
exit /b %ERRORLEVEL%
