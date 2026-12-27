<#
.SYNOPSIS
    Safely updates a Portable Windows MyJellyfin server without touching user data.
.DESCRIPTION
    1. Cleanly stops any running jellyfin.exe from the target portable folder.
    2. Creates a dated backup of ONLY portable\data\ and portable\config\ inside a separate
       backups folder OUTSIDE the app root (never copies external Movies/TV/Books folders).
    3. Replaces ONLY program files (server binaries, jellyfin-web\, ffmpeg\, launchers, READMEs).
    4. Restarts jellyfin.exe --portable and checks http://localhost:<Port>/System/Info/Public.
    5. ONLY after the health check passes, deletes older dated backups keeping -KeepBackups
       most recent backups (default 1; pass -KeepBackups 0 to remove all old backups).
       If the health check fails, ALL backups are kept intact and a rollback warning is printed.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$SourcePackageDir,

    [string]$TargetDir = (Split-Path -Parent $MyInvocation.MyCommand.Path),

    [int]$KeepBackups = 1,

    [int]$Port = 8096,

    [string]$BackupRoot = '',

    [switch]$NoStart
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $SourcePackageDir)) {
    throw "Source package folder not found: '$SourcePackageDir'"
}
$sourceRoot = (Resolve-Path -LiteralPath $SourcePackageDir).Path
$targetRoot = (Resolve-Path -LiteralPath $TargetDir).Path

if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot 'jellyfin.exe'))) {
    throw "Source package folder '$sourceRoot' does not contain jellyfin.exe."
}

if ([string]::IsNullOrWhiteSpace($BackupRoot)) {
    $parentOfTarget = Split-Path -Parent $targetRoot
    $BackupRoot = Join-Path $parentOfTarget 'MyJellyfin-Backups'
}

if ($KeepBackups -lt 0) {
    $KeepBackups = 0
}

Write-Host '=== MyJellyfin Portable Server Updater ==='
Write-Host "  Source:      $sourceRoot"
Write-Host "  Target:      $targetRoot"
Write-Host "  Backup root: $BackupRoot"
Write-Host "  Keep backups after healthy start: $KeepBackups"

# 1. Stop only jellyfin.exe processes belonging to TargetDir
$targetExe = [System.IO.Path]::GetFullPath((Join-Path $targetRoot 'jellyfin.exe'))
$running = Get-Process -Name 'jellyfin' -ErrorAction SilentlyContinue | Where-Object {
    try {
        $procPath = [System.IO.Path]::GetFullPath($_.Path)
        $procPath -ieq $targetExe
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

# Verify it is stopped
$stillRunning = Get-Process -Name 'jellyfin' -ErrorAction SilentlyContinue | Where-Object {
    try { [System.IO.Path]::GetFullPath($_.Path) -ieq $targetExe } catch { $false }
}
if ($stillRunning) {
    throw 'Portable jellyfin.exe is still running. Please close it completely before updating.'
}

# 2. Back up ONLY portable\data and portable\config into BackupRoot outside TargetDir
New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null
$timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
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

if ($NoStart) {
    Write-Host 'Update complete (-NoStart specified). Old backups were kept untouched.'
    exit 0
}

# 4. Restart server and run health check
$updatedExe = Join-Path $targetRoot 'jellyfin.exe'
Write-Host "Restarting portable server on port $Port..."
$started = Start-Process -FilePath $updatedExe -ArgumentList '--portable' -WorkingDirectory $targetRoot -WindowStyle Hidden -PassThru

$healthUrl = "http://localhost:$Port/System/Info/Public"
$healthy = $false
for ($i = 0; $i -lt 30; $i++) {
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
    Write-Warning 'To roll back: stop jellyfin.exe, restore previous program files,'
    Write-Warning 'and copy data\ and config\ from the latest backup folder back into portable\.'
    Write-Warning '================================================================'
    if ($started -and -not $started.HasExited) {
        Write-Warning "Server process PID $($started.Id) is still running for inspection."
    }
    exit 1
}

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
exit 0
