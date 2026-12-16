#Requires -Version 5.1
<#
.SYNOPSIS
  Removes the current-user Bloqz Pilot install created by install.ps1.

.DESCRIPTION
  Deletes Desktop and Start Menu shortcuts named "Bloqz Pilot", then removes
  %LOCALAPPDATA%\Programs\Bloqz Pilot\. Does not touch settings under
  %APPDATA%\DeskPilot\ or the local vault/skills under %LOCALAPPDATA%\DeskPilot\.
#>
[CmdletBinding()]
param(
    [switch] $KeepSettings
)

$ErrorActionPreference = "Stop"
$DisplayName = "Bloqz Pilot"
$installDir = Join-Path $env:LOCALAPPDATA "Programs\Bloqz Pilot"

$links = @(
    (Join-Path ([Environment]::GetFolderPath("Desktop")) "$DisplayName.lnk"),
    (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\$DisplayName.lnk")
)

foreach ($link in $links) {
    if (Test-Path -LiteralPath $link) {
        Remove-Item -LiteralPath $link -Force
        Write-Host "Removed shortcut: $link"
    }
}

if (Test-Path -LiteralPath $installDir) {
    Remove-Item -LiteralPath $installDir -Recurse -Force
    Write-Host "Removed install folder: $installDir"
} else {
    Write-Host "Install folder already gone: $installDir"
}

Write-Host ""
Write-Host "Bloqz Pilot shortcuts and program files removed."
if (-not $KeepSettings) {
    Write-Host "Settings and memory were left in place:"
    Write-Host "  $env:APPDATA\DeskPilot\"
    Write-Host "  $env:LOCALAPPDATA\DeskPilot\"
    Write-Host "Delete those folders yourself if you want a full wipe."
}
