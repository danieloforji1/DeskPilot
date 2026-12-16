#Requires -Version 5.1
<#
.SYNOPSIS
  Installs Bloqz Pilot for the current user (no admin).

.DESCRIPTION
  Copies the published DeskPilot.exe into a stable folder under LocalAppData,
  then creates Desktop and Start Menu shortcuts named "Bloqz Pilot" that use
  the app icon. Settings stay in %APPDATA%\DeskPilot\.

.PARAMETER ExePath
  Path to DeskPilot.exe. Defaults to repo bin\publish\DeskPilot.exe when this
  script lives in packaging\windows\, otherwise looks next to the script.

.PARAMETER NoDesktop
  Skip creating a Desktop shortcut (Start Menu only).

.EXAMPLE
  .\packaging\windows\install.ps1
  .\packaging\windows\install.ps1 -ExePath C:\path\to\DeskPilot.exe
#>
[CmdletBinding()]
param(
    [string] $ExePath = "",
    [switch] $NoDesktop
)

$ErrorActionPreference = "Stop"

$DisplayName = "Bloqz Pilot"
$ExeFileName = "DeskPilot.exe"
$IconFileName = "DeskPilot.ico"

$here = $PSScriptRoot
$repoRoot = Resolve-Path (Join-Path $here "..\..") -ErrorAction SilentlyContinue

function Resolve-DefaultExe {
    $candidates = @(
        (Join-Path $here $ExeFileName),
        (Join-Path $here "publish\$ExeFileName")
    )
    if ($repoRoot) {
        $candidates += (Join-Path $repoRoot "bin\publish\$ExeFileName")
        $candidates += (Join-Path $repoRoot "src\DeskPilot\bin\Release\net10.0-windows\win-x64\$ExeFileName")
    }
    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath $c)) { return (Resolve-Path -LiteralPath $c).Path }
    }
    return $null
}

if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $ExePath = Resolve-DefaultExe
    if (-not $ExePath) {
        throw "DeskPilot.exe not found. Publish first (`dotnet publish src\DeskPilot\DeskPilot.csproj -c Release -r win-x64`) or pass -ExePath."
    }
} else {
    if (-not (Test-Path -LiteralPath $ExePath)) {
        throw "Exe not found: $ExePath"
    }
    $ExePath = (Resolve-Path -LiteralPath $ExePath).Path
}

$installDir = Join-Path $env:LOCALAPPDATA "Programs\Bloqz Pilot"
$targetExe = Join-Path $installDir $ExeFileName
$targetIco = Join-Path $installDir $IconFileName

New-Item -ItemType Directory -Force -Path $installDir | Out-Null

Write-Host "Installing $DisplayName from:"
Write-Host "  $ExePath"
Write-Host "Into:"
Write-Host "  $installDir"

Copy-Item -LiteralPath $ExePath -Destination $targetExe -Force

# Prefer the asset next to the publish output / repo; fall back to extracting nothing (exe still has embedded icon).
$icoCandidates = @(
    (Join-Path (Split-Path $ExePath -Parent) $IconFileName),
    (Join-Path $here $IconFileName)
)
if ($repoRoot) {
    $icoCandidates += (Join-Path $repoRoot "src\DeskPilot\Assets\$IconFileName")
}
$sourceIco = $icoCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if ($sourceIco) {
    Copy-Item -LiteralPath $sourceIco -Destination $targetIco -Force
}

function New-Shortcut {
    param(
        [Parameter(Mandatory)] [string] $LinkPath,
        [Parameter(Mandatory)] [string] $TargetPath,
        [string] $IconLocation = $TargetPath,
        [string] $WorkingDirectory = "",
        [string] $Description = $DisplayName
    )
    $dir = Split-Path $LinkPath -Parent
    if (-not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    $wsh = New-Object -ComObject WScript.Shell
    $sc = $wsh.CreateShortcut($LinkPath)
    $sc.TargetPath = $TargetPath
    $sc.WorkingDirectory = if ($WorkingDirectory) { $WorkingDirectory } else { Split-Path $TargetPath -Parent }
    $sc.Description = $Description
    $sc.IconLocation = if (Test-Path -LiteralPath $IconLocation) { "$IconLocation,0" } else { "$TargetPath,0" }
    $sc.Save()
}

$iconForShortcut = if (Test-Path -LiteralPath $targetIco) { $targetIco } else { $targetExe }

$startMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$startLink = Join-Path $startMenuDir "$DisplayName.lnk"
New-Shortcut -LinkPath $startLink -TargetPath $targetExe -IconLocation $iconForShortcut -Description "$DisplayName — AI computer use for your desktop"
Write-Host "Start Menu: $startLink"

if (-not $NoDesktop) {
    $desktop = [Environment]::GetFolderPath("Desktop")
    $desktopLink = Join-Path $desktop "$DisplayName.lnk"
    New-Shortcut -LinkPath $desktopLink -TargetPath $targetExe -IconLocation $iconForShortcut -Description "$DisplayName — AI computer use for your desktop"
    Write-Host "Desktop:    $desktopLink"
}

Write-Host ""
Write-Host "Done. Open '$DisplayName' from the Desktop or Start menu."
Write-Host "Uninstall:  .\packaging\windows\uninstall.ps1"
