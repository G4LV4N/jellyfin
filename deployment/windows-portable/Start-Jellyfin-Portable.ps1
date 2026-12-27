<#
.SYNOPSIS
    Starts Jellyfin Server in native Windows Portable Mode.
.DESCRIPTION
    Runs jellyfin.exe located beside this script with --portable and forwards any extra arguments
    (for example: -Mode SeedSystem, -Mode MigrateSystem, or --ffmpeg "D:\Tools\ffmpeg.exe").
.PARAMETER ExtraArgs
    Optional arguments passed directly through to jellyfin.exe.
#>
[CmdletBinding()]
param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $scriptDir 'jellyfin.exe'

if (-not (Test-Path -LiteralPath $exePath)) {
    Write-Error "Could not find jellyfin.exe in '$scriptDir'. Place this launcher next to jellyfin.exe and run it again."
    exit 1
}

$launchArgs = @('--portable')
if ($ExtraArgs) {
    $launchArgs += $ExtraArgs
}

Write-Host "Starting Jellyfin in Portable Mode from '$scriptDir'..."
& $exePath @launchArgs
exit $LASTEXITCODE
