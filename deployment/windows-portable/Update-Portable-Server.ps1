<#
.SYNOPSIS
    Safely updates a Portable Windows MyJellyfin server without touching user data.
.DESCRIPTION
    1. Accepts a dropped folder (or MJF_SRC_DIR / -SourcePackageDir), OR opens a standard
       Windows folder picker when double-clicked with no folder argument.
    2. Safely trims quotes/trailing backslashes and auto-detects double-nested folders
       created by Windows "Extract All..." (verifying jellyfin.exe exists before touching anything).
    3. Cleanly stops MyJellyfin.Tray.exe (via --shutdown) and any jellyfin.exe from TargetDir.
    4. Creates a dated backup of ONLY portable\data\ and portable\config\ inside a separate
       backups folder OUTSIDE the app root (never copies external Movies/TV/Books folders).
    5. Replaces ONLY program files (MyJellyfin.Tray.exe, server binaries, jellyfin-web\,
       ffmpeg\, launchers, READMEs) while leaving portable\ untouched.
    6. Restarts MyJellyfin.Tray.exe (falling back to jellyfin.exe --portable if missing)
       and checks http://127.0.0.1:<Port>/System/Info/Public.
    7. ONLY after the health check passes, deletes older dated backups keeping -KeepBackups
       most recent backups (default 1; pass -KeepBackups 0 to remove all old backups).
       If the health check fails, ALL backups are kept intact and a rollback warning is printed.
#>
[CmdletBinding()]
param(
    [string]$SourcePackageDir = '',

    [string]$TargetDir = '',

    [int]$KeepBackups = 1,

    [int]$Port = 0,

    [string]$BackupRoot = '',

    [string]$LogFile = '',

    [switch]$NoStart,

    [switch]$NoPrompt
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Normalize-FolderPath {
    param([string]$PathValue)
    if ([string]::IsNullOrWhiteSpace($PathValue)) {
        return ''
    }
    $cleaned = $PathValue.Trim().Trim('"').TrimEnd('\', '/')
    # Preserve drive roots like C: -> C:\
    if ($cleaned -match '^[A-Za-z]:$') {
        $cleaned = $cleaned + '\'
    }
    return $cleaned
}

function Select-FolderDialog {
    try {
        Add-Type -AssemblyName System.Windows.Forms | Out-Null
        $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
        $dialog.Description = 'Select the EXTRACTED new MyJellyfin-Portable-win-x64 folder'
        $dialog.ShowNewFolderButton = $false
        $dialog.UseDescriptionForTitle = $true
        $result = $dialog.ShowDialog()
        if ($result -eq [System.Windows.Forms.DialogResult]::OK -and -not [string]::IsNullOrWhiteSpace($dialog.SelectedPath)) {
            return $dialog.SelectedPath
        }
        return ''
    } catch {
        # Headless or non-interactive fallback: prompt in console.
        Write-Host 'Could not open the folder picker dialog.'
        $typed = Read-Host 'Paste the full path to the extracted new MyJellyfin-Portable-win-x64 folder'
        return $typed
    }
}

function Resolve-PortableSourceRoot {
    param([string]$CandidateDir)

    if (-not (Test-Path -LiteralPath $CandidateDir -PathType Container)) {
        throw "Source folder not found: '$CandidateDir'"
    }

    $resolved = (Resolve-Path -LiteralPath $CandidateDir).Path.TrimEnd('\', '/')

    # Level 0: direct match
    if (Test-Path -LiteralPath (Join-Path $resolved 'jellyfin.exe') -PathType Leaf) {
        return $resolved
    }

    # Level 1: Windows "Extract All..." often nests one folder deeper.
    $level1Dirs = @(Get-ChildItem -LiteralPath $resolved -Directory -ErrorAction SilentlyContinue)
    foreach ($d1 in $level1Dirs) {
        if (Test-Path -LiteralPath (Join-Path $d1.FullName 'jellyfin.exe') -PathType Leaf) {
            Write-Host "Detected nested portable folder: $($d1.FullName)"
            return $d1.FullName.TrimEnd('\', '/')
        }
    }

    # Level 2: double-nested edge case.
    foreach ($d1 in $level1Dirs) {
        $level2Dirs = @(Get-ChildItem -LiteralPath $d1.FullName -Directory -ErrorAction SilentlyContinue)
        foreach ($d2 in $level2Dirs) {
            if (Test-Path -LiteralPath (Join-Path $d2.FullName 'jellyfin.exe') -PathType Leaf) {
                Write-Host "Detected double-nested portable folder: $($d2.FullName)"
                return $d2.FullName.TrimEnd('\', '/')
            }
        }
    }

    throw "Could not find 'jellyfin.exe' inside '$resolved' (or nested subfolders). Make sure you extracted the .zip first and selected the new MyJellyfin release folder."
}

function Get-InternalHttpPortFromConfig {
    param([string]$RootDir)
    $netXml = Join-Path $RootDir 'portable\config\network.xml'
    if (Test-Path -LiteralPath $netXml) {
        try {
            [xml]$doc = Get-Content -LiteralPath $netXml -Raw
            $node = $doc.SelectSingleNode('//*[local-name()="InternalHttpPort"]')
            if ($node -and $node.InnerText) {
                $parsed = 0
                if ([int]::TryParse($node.InnerText.Trim(), [ref]$parsed) -and $parsed -gt 0 -and $parsed -le 65535) {
                    return $parsed
                }
            }
        } catch {
            # Fall back to default port.
        }
    }
    return 8096
}

# Read environment variable fallbacks passed safely by Update-Portable-Server.bat
if ([string]::IsNullOrWhiteSpace($SourcePackageDir) -and -not [string]::IsNullOrWhiteSpace($env:MJF_SRC_DIR)) {
    $SourcePackageDir = $env:MJF_SRC_DIR
}
if ([string]::IsNullOrWhiteSpace($TargetDir) -and -not [string]::IsNullOrWhiteSpace($env:MJF_TARGET_DIR)) {
    $TargetDir = $env:MJF_TARGET_DIR
}
if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Split-Path -Parent $MyInvocation.MyCommand.Path
}

$targetRootRaw = Normalize-FolderPath -PathValue $TargetDir
if (-not (Test-Path -LiteralPath $targetRootRaw -PathType Container)) {
    throw "Target portable folder not found: '$targetRootRaw'"
}
$targetRoot = (Resolve-Path -LiteralPath $targetRootRaw).Path.TrimEnd('\', '/')

if ([string]::IsNullOrWhiteSpace($BackupRoot)) {
    $parentOfTarget = Split-Path -Parent $targetRoot
    $BackupRoot = Join-Path $parentOfTarget 'MyJellyfin-Backups'
} else {
    $BackupRoot = Normalize-FolderPath -PathValue $BackupRoot
}

New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null
$timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'

if ([string]::IsNullOrWhiteSpace($LogFile)) {
    $LogFile = Join-Path $BackupRoot "update-$timestamp.log"
}

$transcriptStarted = $false
try {
    Start-Transcript -Path $LogFile -Append -Force | Out-Null
    $transcriptStarted = $true
} catch {
    Write-Warning "Could not start update log at '$LogFile': $($_.Exception.Message)"
}

$exitCode = 0
try {
    $SourcePackageDir = Normalize-FolderPath -PathValue $SourcePackageDir

    if ([string]::IsNullOrWhiteSpace($SourcePackageDir)) {
        if ($NoPrompt) {
            throw 'No source folder provided (and -NoPrompt was specified).'
        }
        Write-Host 'No folder was dropped onto Update-Portable-Server.bat.'
        Write-Host 'Opening folder picker so you can select the extracted new release folder...'
        $picked = Select-FolderDialog
        $SourcePackageDir = Normalize-FolderPath -PathValue $picked
        if ([string]::IsNullOrWhiteSpace($SourcePackageDir)) {
            throw 'No source folder selected. Update cancelled without modifying any files.'
        }
    }

    # Resolve nested folders safely BEFORE touching the live installation
    $sourceRoot = Resolve-PortableSourceRoot -CandidateDir $SourcePackageDir

    # Sanity-check expected companion assets
    if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot 'jellyfin-web') -PathType Container) -and
        -not (Test-Path -LiteralPath (Join-Path $sourceRoot 'MyJellyfin.Tray.exe') -PathType Leaf)) {
        throw "Folder '$sourceRoot' has jellyfin.exe but is missing expected companion files (jellyfin-web\ or MyJellyfin.Tray.exe). Aborting safely."
    }

    # Guard against pointing source and target at the exact same directory
    if ([System.IO.Path]::GetFullPath($sourceRoot).TrimEnd('\') -ieq [System.IO.Path]::GetFullPath($targetRoot).TrimEnd('\')) {
        throw 'The selected source folder is the same as your live MyJellyfin folder. Please extract the new release to a separate folder first.'
    }

    if ($Port -le 0) {
        $Port = Get-InternalHttpPortFromConfig -RootDir $targetRoot
    }
    if ($KeepBackups -lt 0) {
        $KeepBackups = 0
    }

    Write-Host '=== MyJellyfin Portable Server Updater ==='
    Write-Host "  Source:      $sourceRoot"
    Write-Host "  Target:      $targetRoot"
    Write-Host "  Port:        $Port"
    Write-Host "  Backup root: $BackupRoot"
    Write-Host "  Update log:  $LogFile"
    Write-Host "  Keep backups after healthy start: $KeepBackups"

    # Unblock downloaded source files if Mark-of-the-Web is present (best effort).
    try {
        Get-ChildItem -LiteralPath $sourceRoot -File -ErrorAction SilentlyContinue |
            ForEach-Object { Unblock-File -LiteralPath $_.FullName -ErrorAction SilentlyContinue }
    } catch { }

    # 1a. Gracefully shut down MyJellyfin.Tray.exe belonging to TargetDir
    $targetTrayExe = [System.IO.Path]::GetFullPath((Join-Path $targetRoot 'MyJellyfin.Tray.exe'))
    $runningTray = Get-Process -Name 'MyJellyfin.Tray' -ErrorAction SilentlyContinue | Where-Object {
        try {
            [System.IO.Path]::GetFullPath($_.Path) -ieq $targetTrayExe
        } catch {
            $false
        }
    }

    if ($runningTray) {
        Write-Host 'Stopping running MyJellyfin.Tray.exe gracefully...'
        try {
            $signalProc = Start-Process -FilePath $targetTrayExe -ArgumentList '--shutdown' -WorkingDirectory $targetRoot -Wait -PassThru -WindowStyle Hidden
            if ($signalProc.ExitCode -ne 0) {
                Write-Warning "Tray --shutdown exited with code $($signalProc.ExitCode); checking remaining processes."
            }
        } catch {
            Write-Warning "Could not signal tray shutdown cleanly: $($_.Exception.Message)"
        }
        Start-Sleep -Seconds 2
    }

    # Fallback stop if any target tray process is still lingering
    $stillTray = Get-Process -Name 'MyJellyfin.Tray' -ErrorAction SilentlyContinue | Where-Object {
        try { [System.IO.Path]::GetFullPath($_.Path) -ieq $targetTrayExe } catch { $false }
    }
    foreach ($proc in $stillTray) {
        try {
            $proc.Kill()
            $proc.WaitForExit(5000) | Out-Null
        } catch {
            Write-Warning "Could not close tray process $($proc.Id): $($_.Exception.Message)"
        }
    }

    # 1b. Stop any standalone jellyfin.exe processes belonging to TargetDir
    $targetExe = [System.IO.Path]::GetFullPath((Join-Path $targetRoot 'jellyfin.exe'))
    $running = Get-Process -Name 'jellyfin' -ErrorAction SilentlyContinue | Where-Object {
        try {
            [System.IO.Path]::GetFullPath($_.Path) -ieq $targetExe
        } catch {
            $false
        }
    }

    if ($running) {
        Write-Host 'Stopping running portable Jellyfin server...'
        foreach ($proc in $running) {
            try {
                $proc.CloseMainWindow() | Out-Null
                if (-not $proc.WaitForExit(10000)) {
                    $proc.Kill()
                    $proc.WaitForExit(5000) | Out-Null
                }
            } catch {
                Write-Warning "Could not cleanly close process $($proc.Id): $($_.Exception.Message)"
            }
        }
        Start-Sleep -Seconds 2
    }

    $stillRunning = Get-Process -Name 'jellyfin' -ErrorAction SilentlyContinue | Where-Object {
        try { [System.IO.Path]::GetFullPath($_.Path) -ieq $targetExe } catch { $false }
    }
    if ($stillRunning) {
        throw 'Portable jellyfin.exe is still running. Please close it completely before updating.'
    }

    # 2. Back up ONLY portable\data and portable\config into BackupRoot outside TargetDir
    $backupDir = Join-Path $BackupRoot "backup-$timestamp"
    $backedUpAnything = $false

    foreach ($sub in @('data', 'config')) {
        $srcSub = Join-Path $targetRoot (Join-Path 'portable' $sub)
        if (Test-Path -LiteralPath $srcSub) {
            $dstSub = Join-Path $backupDir $sub
            New-Item -ItemType Directory -Force -Path $dstSub | Out-Null
            & robocopy $srcSub $dstSub /E /NFL /NDL /NJH /NJS /R:2 /W:1 | Out-Null
            if ($LASTEXITCODE -ge 8) {
                throw "Backup failed for '$srcSub' (robocopy exit code $LASTEXITCODE)."
            }
            $backedUpAnything = $true
            Write-Host "Backed up portable\$sub -> $dstSub"
        }
    }

    if (-not $backedUpAnything) {
        Write-Host 'No existing portable\data or portable\config found yet (fresh target).'
    }

    # 3. Replace ONLY program files, NEVER touching portable\
    Write-Host 'Updating program files (leaving portable\ user data untouched)...'
    $robocopyArgs = @(
        $sourceRoot,
        $targetRoot,
        '/E',
        '/XD', 'portable',
        '/NFL', '/NDL', '/NJH', '/NJS',
        '/R:2', '/W:1'
    )
    & robocopy @robocopyArgs | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "Failed to copy updated program files (robocopy exit code $LASTEXITCODE). Backups remain untouched in '$BackupRoot'."
    }

    # Remove obsolete v1.0.0 root console launchers if superseded
    $oldBat = Join-Path $targetRoot 'Start-Jellyfin-Portable.bat'
    $oldPs1 = Join-Path $targetRoot 'Start-Jellyfin-Portable.ps1'
    if ((Test-Path -LiteralPath (Join-Path $targetRoot 'MyJellyfin.Tray.exe')) -and (Test-Path -LiteralPath (Join-Path $targetRoot 'troubleshooting\Start-Debug-Console.bat'))) {
        if (Test-Path -LiteralPath $oldBat) { Remove-Item -LiteralPath $oldBat -Force }
        if (Test-Path -LiteralPath $oldPs1) { Remove-Item -LiteralPath $oldPs1 -Force }
    }

    if ($NoStart) {
        Write-Host 'Update complete (-NoStart specified). Old backups were kept untouched.'
        $exitCode = 0
    } else {
        # 4. Restart via MyJellyfin.Tray.exe (preferred, windowless) or jellyfin.exe --portable
        $updatedTrayExe = Join-Path $targetRoot 'MyJellyfin.Tray.exe'
        $updatedExe = Join-Path $targetRoot 'jellyfin.exe'
        if (Test-Path -LiteralPath $updatedTrayExe) {
            Write-Host "Restarting MyJellyfin.Tray.exe (windowless) on port $Port..."
            $started = Start-Process -FilePath $updatedTrayExe -WorkingDirectory $targetRoot -PassThru
        } else {
            Write-Host "Restarting portable server on port $Port..."
            $started = Start-Process -FilePath $updatedExe -ArgumentList '--portable' -WorkingDirectory $targetRoot -WindowStyle Hidden -PassThru
        }

        $healthUrl = "http://127.0.0.1:$Port/System/Info/Public"
        $healthy = $false
        for ($i = 0; $i -lt 45; $i++) {
            Start-Sleep -Seconds 1
            try {
                $info = Invoke-RestMethod -Uri $healthUrl -TimeoutSec 3
                if ($info -and $info.Version) {
                    Write-Host "Health check PASSED: $($info.ServerName) v$($info.Version)"
                    $healthy = $true
                    break
                }
            } catch {
                # Keep waiting while server initializes
            }
        }

        if (-not $healthy) {
            Write-Warning '================================================================'
            Write-Warning 'HEALTH CHECK FAILED! All backups have been kept untouched.'
            Write-Warning "Backup location: $BackupRoot"
            Write-Warning 'To roll back: close MyJellyfin.Tray.exe and jellyfin.exe,'
            Write-Warning 'restore previous program files, and copy data\ and config\'
            Write-Warning 'from the latest backup folder back into portable\.'
            Write-Warning '================================================================'
            if ($started -and -not $started.HasExited) {
                Write-Warning "Launcher process PID $($started.Id) is still running for inspection."
            }
            $exitCode = 1
        } else {
            # 5. Auto-delete older dated backups ONLY after the health check passes
            $allBackups = @(
                Get-ChildItem -LiteralPath $BackupRoot -Directory -Filter 'backup-*' -ErrorAction SilentlyContinue |
                    Sort-Object Name -Descending
            )

            if ($allBackups.Count -gt $KeepBackups) {
                $toDelete = $allBackups | Select-Object -Skip $KeepBackups
                foreach ($old in $toDelete) {
                    Write-Host "Removing old backup: $($old.FullName)"
                    Remove-Item -LiteralPath $old.FullName -Recurse -Force
                }
            }

            Write-Host "Update complete! Kept $([Math]::Min($allBackups.Count, $KeepBackups)) recent backup(s) in '$BackupRoot'."
            $exitCode = 0
        }
    }
}
catch {
    Write-Host ''
    Write-Host "[ERROR] $($_.Exception.Message)" -ForegroundColor Red
    $exitCode = 1
}
finally {
    if ($transcriptStarted) {
        try { Stop-Transcript | Out-Null } catch { }
    }
}

exit $exitCode
