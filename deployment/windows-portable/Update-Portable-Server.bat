@echo off
setlocal

REM MyJellyfin Portable Server Updater Launcher (v1.0.2)
REM - Safe with spaces, parentheses, trailing backslashes, and double-nested folders.
REM - Runs from a temporary copy so the updater can safely replace itself.
REM - Always pauses at the end (unless MJF_NO_PAUSE=1 is set for automation).

set "RAW_ARG=%~1"
set "SCRIPT_DIR=%~dp0"

:trim_script_dir
if "%SCRIPT_DIR:~-1%"=="\" set "SCRIPT_DIR=%SCRIPT_DIR:~0,-1%"
if "%SCRIPT_DIR:~-1%"=="\" goto trim_script_dir

if defined MJF_RUNNING_FROM_TEMP goto run_updater

REM First launch: copy updater files to %TEMP% so live files can be replaced safely.
if not exist "%SCRIPT_DIR%\Update-Portable-Server.ps1" goto missing_ps1

set "MJF_TARGET_DIR=%SCRIPT_DIR%"
set "MJF_SRC_DIR=%RAW_ARG%"
set "MJF_TEMP_DIR=%TEMP%\MyJellyfin-Updater-%RANDOM%%RANDOM%"

mkdir "%MJF_TEMP_DIR%" >nul 2>&1
if errorlevel 1 goto temp_fail

copy /y "%SCRIPT_DIR%\Update-Portable-Server.bat" "%MJF_TEMP_DIR%\Update-Portable-Server.bat" >nul
copy /y "%SCRIPT_DIR%\Update-Portable-Server.ps1" "%MJF_TEMP_DIR%\Update-Portable-Server.ps1" >nul
if errorlevel 1 goto copy_fail

set "MJF_RUNNING_FROM_TEMP=1"
cd /d "%TEMP%"
call "%MJF_TEMP_DIR%\Update-Portable-Server.bat"
set "EXIT_CODE=%ERRORLEVEL%"

rmdir /s /q "%MJF_TEMP_DIR%" >nul 2>&1
exit /b %EXIT_CODE%

:run_updater
set "UPDATER_PS1=%SCRIPT_DIR%\Update-Portable-Server.ps1"
if not exist "%UPDATER_PS1%" goto missing_ps1

echo === MyJellyfin Portable Server Updater ===
echo.

REM Remove Mark-of-the-Web (Zone.Identifier) from the temp copy if present.
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "try { Unblock-File -LiteralPath $env:UPDATER_PS1 -ErrorAction SilentlyContinue } catch {}" >nul 2>&1

REM Pass paths via environment variables (MJF_SRC_DIR / MJF_TARGET_DIR) to prevent
REM Windows trailing-backslash quoting bugs and parentheses parsing errors.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%UPDATER_PS1%"
set "EXIT_CODE=%ERRORLEVEL%"

echo.
if not "%EXIT_CODE%"=="0" goto failed_summary

echo [SUCCESS] Update finished! You can safely close this window.
goto maybe_pause

:failed_summary
echo [ERROR] Update did not complete (exit code %EXIT_CODE%).
echo Your existing portable\data and portable\config backups were kept safe.
echo If Windows blocked downloaded files, right-click the .zip, choose Properties, then Unblock,
echo then re-extract and try again.
goto maybe_pause

:missing_ps1
echo [ERROR] Could not find Update-Portable-Server.ps1 next to this script.
echo Expected in: %SCRIPT_DIR%
set "EXIT_CODE=1"
goto maybe_pause

:temp_fail
echo [ERROR] Could not create a temporary updater folder in %TEMP%.
set "EXIT_CODE=1"
goto maybe_pause

:copy_fail
echo [ERROR] Could not copy updater scripts to %MJF_TEMP_DIR%.
set "EXIT_CODE=1"
goto maybe_pause

:maybe_pause
if "%MJF_NO_PAUSE%"=="1" exit /b %EXIT_CODE%
echo.
pause
exit /b %EXIT_CODE%
