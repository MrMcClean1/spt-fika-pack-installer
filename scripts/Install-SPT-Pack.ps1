<#
.SYNOPSIS
    Installs the SPT 4.1 Desktop (SPT-PC) and/or VR (SPT-VR) modpacks from a folder of downloaded mod archives.
.DESCRIPTION
    - Reads manifest.json from this repository.
    - Extracts all 41 non-VR mods to DesktopPath (plus CloudSix-FikaSync.dll).
    - Extracts SPT-VR 2.0.0 (+ SPT-VR-FikaSync.dll) and all 34 VR-compatible mods to VRPath,
      automatically skipping the 7 flat-screen VR-conflicting mods.
    - When installing Both, extracts large WTT packs (Armory, ContentBackport, PackNStrap) once
      and fast-copies them from DesktopPath to VRPath (saving ~20 minutes).
    - Automatically applies the curated LootingBots, QuestingBots, and Lots of Loot Redux (3x loose loot) configs.
.EXAMPLE
    .\scripts\Install-SPT-Pack.ps1 -ArchivesPath "C:\SPT-Archives" -DesktopPath "C:\SPT-PC" -VRPath "C:\SPT-VR"
.EXAMPLE
    .\scripts\Install-SPT-Pack.ps1 -ArchivesPath "C:\SPT-Archives" -Target Desktop -DesktopPath "C:\SPT-PC"
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path $_ -PathType Container })]
    [string]$ArchivesPath,

    [ValidateSet("Both", "Desktop", "VR")]
    [string]$Target = "Both",

    [string]$DesktopPath,
    [string]$VRPath,

    [string]$SevenZipPath = "C:\Program Files\7-Zip\7z.exe",

    [switch]$SkipConfigs
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$Manifest = Get-Content (Join-Path $RepoRoot "manifest.json") -Raw | ConvertFrom-Json

if (-not (Test-Path -LiteralPath $SevenZipPath)) {
    throw "7-Zip not found at '$SevenZipPath'. Install 7-Zip or pass -SevenZipPath."
}

$doDesktop = $Target -in @("Both", "Desktop")
$doVR      = $Target -in @("Both", "VR")

if ($doDesktop -and (-not $DesktopPath -or -not (Test-Path -LiteralPath (Join-Path $DesktopPath "EscapeFromTarkov.exe")))) {
    throw "Valid -DesktopPath containing EscapeFromTarkov.exe is required for Target='$Target'."
}
if ($doVR -and (-not $VRPath -or -not (Test-Path -LiteralPath (Join-Path $VRPath "EscapeFromTarkov.exe")))) {
    throw "Valid -VRPath containing EscapeFromTarkov.exe is required for Target='$Target'."
}

# Validate required archives upfront
$neededMods = $Manifest.mods | Where-Object { ($doDesktop -and $_.desktop) -or ($doVR -and $_.vr) }
$missing = @()
foreach ($m in $neededMods) {
    if (-not (Test-Path -LiteralPath (Join-Path $ArchivesPath $m.archive))) {
        $missing += $m.archive
    }
}
if ($missing.Count -gt 0) {
    Write-Warning "Missing $($missing.Count) mod archive(s) in '$ArchivesPath':"
    $missing | ForEach-Object { Write-Warning "  - $_" }
    throw "Download the missing archives listed above before running the installer."
}

function Invoke-7zExtract {
    param([string]$ArchiveFile, [string]$DestDir)
    & $SevenZipPath x -y "-o$DestDir" $ArchiveFile | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "7-Zip failed extracting '$ArchiveFile' to '$DestDir' (exit $LASTEXITCODE)."
    }
}

function Install-OptionalFikaSync {
    param([string]$RootDir, [switch]$IncludeVR)

    $csSrc = Join-Path $RootDir "FikaSync (OPTIONAL)\BepInEx\plugins\CloudSix\CloudSix-FikaSync.dll"
    if (Test-Path -LiteralPath $csSrc) {
        Copy-Item -LiteralPath $csSrc -Destination (Join-Path $RootDir "BepInEx\plugins\CloudSix\CloudSix-FikaSync.dll") -Force
        Remove-Item -LiteralPath (Join-Path $RootDir "FikaSync (OPTIONAL)") -Recurse -Force
        Write-Host "  [+] Installed CloudSix-FikaSync.dll" -ForegroundColor Green
    }

    if ($IncludeVR) {
        $vrSrc = Join-Path $RootDir "FIKASync (NEEDED ONLY FOR FIKA)\BepInEx\plugins\sptvr\SPT-VR-FikaSync.dll"
        if (Test-Path -LiteralPath $vrSrc) {
            Copy-Item -LiteralPath $vrSrc -Destination (Join-Path $RootDir "BepInEx\plugins\sptvr\SPT-VR-FikaSync.dll") -Force
            Remove-Item -LiteralPath (Join-Path $RootDir "FIKASync (NEEDED ONLY FOR FIKA)") -Recurse -Force
            Write-Host "  [+] Installed SPT-VR-FikaSync.dll" -ForegroundColor Green
        }
    }
}

if ($doDesktop) {
    $desktopMods = $Manifest.mods | Where-Object { $_.desktop }
    Write-Host "`n=== Installing Desktop Pack ($($desktopMods.Count) mods) -> $DesktopPath ===" -ForegroundColor Cyan
    foreach ($m in $desktopMods) {
        $full = Join-Path $ArchivesPath $m.archive
        Write-Host "  Extracting $($m.archive)..."
        if ($PSCmdlet.ShouldProcess($DesktopPath, "Extract $($m.archive)")) {
            Invoke-7zExtract -ArchiveFile $full -DestDir $DesktopPath
        }
    }
    if ($PSCmdlet.ShouldProcess($DesktopPath, "Install optional FikaSync plugins")) {
        Install-OptionalFikaSync -RootDir $DesktopPath
    }
}

if ($doVR) {
    $vrMods = $Manifest.mods | Where-Object { $_.vr }
    $fastCopyNames = @()
    if ($doDesktop) {
        $fastCopyNames = $Manifest.fastCopyPacks | ForEach-Object { $_.archive }
    }

    Write-Host "`n=== Installing VR Pack ($($vrMods.Count) mods; 7 flat-screen mods excluded) -> $VRPath ===" -ForegroundColor Cyan
    foreach ($m in $vrMods) {
        if ($fastCopyNames -contains $m.archive) { continue }
        $full = Join-Path $ArchivesPath $m.archive
        Write-Host "  Extracting $($m.archive)..."
        if ($PSCmdlet.ShouldProcess($VRPath, "Extract $($m.archive)")) {
            Invoke-7zExtract -ArchiveFile $full -DestDir $VRPath
        }
    }

    if ($doDesktop -and $fastCopyNames.Count -gt 0) {
        Write-Host "`n  Fast-copying already unpacked WTT packs from $DesktopPath -> $VRPath..." -ForegroundColor Yellow
        foreach ($pack in $Manifest.fastCopyPacks) {
            foreach ($rel in $pack.paths) {
                $src = Join-Path $DesktopPath $rel
                $dst = Join-Path $VRPath $rel
                if ($PSCmdlet.ShouldProcess($dst, "Robocopy $rel")) {
                    robocopy $src $dst /E /MT:8 /R:2 /W:2 /NP /NFL /NDL | Out-Null
                    if ($LASTEXITCODE -ge 8) { throw "Robocopy failed for '$rel' (exit $LASTEXITCODE)." }
                }
            }
            Write-Host "  [+] Fast-copied $($pack.archive)" -ForegroundColor Green
        }
    }

    if ($PSCmdlet.ShouldProcess($VRPath, "Install optional FikaSync plugins (VR + CloudSix)")) {
        Install-OptionalFikaSync -RootDir $VRPath -IncludeVR
    }
}

if (-not $SkipConfigs) {
    $installedTargets = @()
    if ($doDesktop) { $installedTargets += $DesktopPath }
    if ($doVR)      { $installedTargets += $VRPath }

    Write-Host "`n=== Applying Curated Pack Configs (LootingBots, QuestingBots, Lots of Loot 3x) ===" -ForegroundColor Cyan
    if ($PSCmdlet.ShouldProcess(($installedTargets -join ", "), "Apply pack configs")) {
        & (Join-Path $PSScriptRoot "Apply-Pack-Configs.ps1") -Targets $installedTargets
    }
}

Write-Host "`nAll requested client pack installations complete!" -ForegroundColor Green
