<#
.SYNOPSIS
    Builds BOTH dedicated FIKA + Fika-Headless folders (FIKA-PC and FIKA-VR) on a Windows host machine.
.DESCRIPTION
    Run this script ON the dedicated server/headless machine (as Administrator, for firewall rules & junctions).
    - Shares a single EscapeFromTarkov_Data folder via NTFS Junction (saves ~57 GB disk space!).
    - Downloads official Fika-Headless & FikaHeadlessManager releases from project-fika GitHub.
    - Strips pure visual/HUD/UI/VR-rendering client plugins from headless while keeping AI, WTT, Fika,
      and (on FIKA-VR) SPT-VR-FikaSync.dll.
    - Configures http.json, fika.jsonc (0.0.0.0:6969, LAN backendIp, headless profile auto-gen,
      restartAfterAmountOfRaids=1), com.fika.core.cfg (LAN Force IP), and valid HeadlessConfig.json.
    - Creates LAN-scoped Windows Firewall rules (TCP 6969 & UDP 25565, Profile=Any).
    - Generates Start-FIKA-PC.bat, Start-FIKA-VR.bat, and Stop-All-FIKA.bat.
.EXAMPLE
    .\scripts\Setup-Fika-Headless-Server.ps1 -SourceDesktopPath "\\CLIENT-PC\SPT-PC" -SourceVRPath "\\CLIENT-PC\SPT-VR" -InstallDriveRoot "D:" -ServerIP "192.0.2.10" -StartDesktopAfter
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path (Join-Path $_ "EscapeFromTarkov.exe") })]
    [string]$SourceDesktopPath,

    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path (Join-Path $_ "BepInEx\plugins\sptvr\SPT-VR-FikaSync.dll") })]
    [string]$SourceVRPath,

    [string]$InstallDriveRoot = "D:",

    [string]$ServerIP,

    [int]$ServerPort = 6969,
    [int]$FikaUdpPort = 25565,

    [string]$SevenZipPath = "C:\Program Files\7-Zip\7z.exe",

    [switch]$StartDesktopAfter
)

$ErrorActionPreference = "Stop"

# Verify elevation (needed for Windows Firewall rules)
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    throw "Please run this script from an elevated (Administrator) PowerShell prompt."
}
if (-not (Test-Path -LiteralPath $SevenZipPath)) {
    throw "7-Zip not found at '$SevenZipPath'. Install 7-Zip or pass -SevenZipPath."
}

# Auto-detect primary IPv4 LAN address if not supplied
if (-not $ServerIP) {
    $ServerIP = (Get-NetIPAddress -AddressFamily IPv4 |
        Where-Object { $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.254.*" -and $_.PrefixOrigin -ne "WellKnown" } |
        Select-Object -First 1 -ExpandProperty IPAddress)
    if (-not $ServerIP) { throw "Could not auto-detect LAN IPv4 address. Pass -ServerIP explicitly." }
}

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Manifest = Get-Content (Join-Path $RepoRoot "manifest.json") -Raw | ConvertFrom-Json

$drive      = $InstallDriveRoot.TrimEnd('\')
$sharedDir  = Join-Path $drive "FIKA-Shared"
$sharedData = Join-Path $sharedDir "EscapeFromTarkov_Data"
$toolsDir   = Join-Path $sharedDir "Tools"
$pcDir      = Join-Path $drive "FIKA-PC"
$vrDir      = Join-Path $drive "FIKA-VR"

Write-Host "=== FIKA Dedicated + Headless Setup ===" -ForegroundColor Cyan
Write-Host "  Host LAN IP : $ServerIP (TCP $ServerPort / UDP $FikaUdpPort)"
Write-Host "  Shared Data : $sharedData"
Write-Host "  Desktop Dir : $pcDir"
Write-Host "  VR Dir      : $vrDir"

New-Item -ItemType Directory -Path $sharedData, $toolsDir, $pcDir, $vrDir -Force | Out-Null

# 1. Windows Firewall rules (LAN-only, works on Public or Private network profiles)
Write-Host "`n[1/8] Configuring LAN Windows Firewall rules (TCP $ServerPort, UDP $FikaUdpPort)..." -ForegroundColor Cyan
$fwRules = @(
    @{ Name = "SPT-Fika-Server-TCP-$ServerPort"; Proto = "TCP"; Port = $ServerPort },
    @{ Name = "SPT-Fika-Match-UDP-$FikaUdpPort"; Proto = "UDP"; Port = $FikaUdpPort }
)
foreach ($r in $fwRules) {
    $old = Get-NetFirewallRule -DisplayName $r.Name -ErrorAction SilentlyContinue
    if ($old) { Remove-NetFirewallRule -DisplayName $r.Name }
    New-NetFirewallRule -DisplayName $r.Name -Direction Inbound -Action Allow -Protocol $r.Proto -LocalPort $r.Port -RemoteAddress LocalSubnet -Profile Any | Out-Null
    Write-Host "  [+] Added $($r.Name) (LocalSubnet, Profile=Any)"
}

# 2. Download official Fika-Headless & FikaHeadlessManager
Write-Host "`n[2/8] Downloading Fika-Headless v$($Manifest.fikaHeadless.pluginVersion) & Manager v$($Manifest.fikaHeadless.managerVersion)..." -ForegroundColor Cyan
$headlessZip = Join-Path $toolsDir "Fika.Headless.zip"
$managerZip  = Join-Path $toolsDir "Fika.Headless.Manager.zip"
Invoke-WebRequest -Uri $Manifest.fikaHeadless.pluginUrl -OutFile $headlessZip -UseBasicParsing
Invoke-WebRequest -Uri $Manifest.fikaHeadless.managerUrl -OutFile $managerZip -UseBasicParsing

# 3. Copy shared EscapeFromTarkov_Data ONCE and link via NTFS Junction
Write-Host "`n[3/8] Copying shared EscapeFromTarkov_Data (this takes a few minutes over LAN)..." -ForegroundColor Cyan
robocopy (Join-Path $SourceDesktopPath "EscapeFromTarkov_Data") $sharedData /E /MT:4 /R:2 /W:3 /NP /NFL /NDL | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Robocopy failed for EscapeFromTarkov_Data (exit $LASTEXITCODE)." }

foreach ($dir in @($pcDir, $vrDir)) {
    $link = Join-Path $dir "EscapeFromTarkov_Data"
    if (-not (Test-Path -LiteralPath $link)) {
        cmd /c mklink /J "`"$link`"" "`"$sharedData`"" | Out-Null
    }
}

# 4. Copy Desktop SPT install (excluding EscapeFromTarkov_Data) -> FIKA-PC
Write-Host "`n[4/8] Copying Desktop SPT & mods -> $pcDir..." -ForegroundColor Cyan
robocopy $SourceDesktopPath $pcDir /E /MT:4 /R:2 /W:3 /NP /NFL /NDL /XD (Join-Path $SourceDesktopPath "EscapeFromTarkov_Data") | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Robocopy failed for FIKA-PC (exit $LASTEXITCODE)." }

# Strip pure visual/UI client plugins from headless & install Fika-Headless + Manager
foreach ($item in $Manifest.headlessStripPlugins) {
    $p = Join-Path $pcDir "BepInEx\plugins\$item"
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
}
& $SevenZipPath x -y "-o$pcDir" $headlessZip | Out-Null
& $SevenZipPath x -y "-o$pcDir" $managerZip  | Out-Null

# Configure http.json
$httpPath = Join-Path $pcDir "SPT_Runtime\SPT_Data\configs\http.json"
$httpJson = Get-Content -LiteralPath $httpPath -Raw | ConvertFrom-Json
$httpJson.ip = "0.0.0.0"
$httpJson.port = $ServerPort
$httpJson.backendIp = $ServerIP
$httpJson.backendPort = $ServerPort
$httpJson | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $httpPath -Encoding UTF8

# 5. Clone FIKA-PC -> FIKA-VR locally (excluding junction) & customize for VR
Write-Host "`n[5/8] Cloning $pcDir -> $vrDir locally & applying VR server/headless differences..." -ForegroundColor Cyan
robocopy $pcDir $vrDir /E /XJ /MT:4 /R:2 /W:2 /NP /NFL /NDL | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Robocopy failed cloning FIKA-PC -> FIKA-VR (exit $LASTEXITCODE)." }

foreach ($vrExcl in $Manifest.vrExcludedServerMods) {
    $mp = Join-Path $vrDir "SPT_Runtime\user\mods\$vrExcl"
    if (Test-Path -LiteralPath $mp) { Remove-Item -LiteralPath $mp -Recurse -Force }
}
# Remove Desktop-only StanceOverhaulFika relay from pure VR headless
$vrSoFika = Join-Path $vrDir "BepInEx\plugins\StanceOverhaulFika"
if (Test-Path -LiteralPath $vrSoFika) { Remove-Item -LiteralPath $vrSoFika -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $vrDir "BepInEx\plugins\sptvr") -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $SourceVRPath "BepInEx\plugins\sptvr\SPT-VR-FikaSync.dll") `
          -Destination (Join-Path $vrDir "BepInEx\plugins\sptvr\SPT-VR-FikaSync.dll") -Force

# Apply curated pack configs to both server folders
& (Join-Path $PSScriptRoot "Apply-Pack-Configs.ps1") -Targets @($pcDir, $vrDir)

# 6. First-boot FIKA-PC SPT.Server once to generate fika.jsonc + headless profile
Write-Host "`n[6/8] Initializing fika.jsonc and generating headless profile..." -ForegroundColor Cyan
Get-Process FikaHeadlessManager, EscapeFromTarkov, SPT.Server -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2

$fikaCfgRel = "SPT_Runtime\user\mods\fika-server\assets\configs\fika.jsonc"
$pcFikaCfg  = Join-Path $pcDir $fikaCfgRel
$vrFikaCfg  = Join-Path $vrDir $fikaCfgRel

if (-not (Test-Path -LiteralPath $pcFikaCfg)) {
    $proc = Start-Process -FilePath (Join-Path $pcDir "SPT_Runtime\SPT.Server.exe") -WorkingDirectory (Join-Path $pcDir "SPT_Runtime") -PassThru -WindowStyle Minimized
    $deadline = (Get-Date).AddSeconds(60)
    while (-not (Test-Path -LiteralPath $pcFikaCfg) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 2 }
    if (-not $proc.HasExited) { $proc | Stop-Process -Force }
    Start-Sleep -Seconds 2
}

$fika = Get-Content -LiteralPath $pcFikaCfg -Raw | ConvertFrom-Json
$fika.client.useInertia = $false
$fika.client.sharedQuestProgression = $true
$fika.client.dynamicVExfils = $true
$fika.client.allowFreeCam = $true
$fika.client.allowSpectateBots = $true
$fika.client.pmcFoundInRaid = $true
$fika.server.allowItemSending = $true
$fika.server.sentItemsLoseFIR = $false
$fika.server.SPT.http.ip = "0.0.0.0"
$fika.server.SPT.http.port = $ServerPort
$fika.server.SPT.http.backendIp = $ServerIP
$fika.server.SPT.http.backendPort = $ServerPort
$fika.headless.profiles.amount = 1
$fika.headless.scripts.generate = $true
$fika.headless.scripts.forceIp = "https://127.0.0.1:$ServerPort"
$fika.headless.restartAfterAmountOfRaids = 1

# Keep client.mods.required empty so Fika does not enter strict allowlist mode and block SPT/client plugins
$fika.client.mods.required = @()
$fika.client.mods.optional = @()
$fikaJsonText = $fika | ConvertTo-Json -Depth 10
New-Item -ItemType Directory -Path (Split-Path -Parent $vrFikaCfg) -Force | Out-Null
Set-Content -LiteralPath $pcFikaCfg -Value $fikaJsonText -Encoding UTF8
Set-Content -LiteralPath $vrFikaCfg -Value $fikaJsonText -Encoding UTF8

# Boot FIKA-PC server until port listens so Fika generates the headless profile JSON
$srvProc = Start-Process -FilePath (Join-Path $pcDir "SPT_Runtime\SPT.Server.exe") -WorkingDirectory (Join-Path $pcDir "SPT_Runtime") -PassThru -WindowStyle Minimized
Write-Host "  Waiting for SPT.Server first full boot (hashing WTT bundles may take 2-4 min)..."
$listening = $false
for ($i = 0; $i -lt 180; $i++) {
    Start-Sleep -Seconds 2
    if (Get-NetTCPConnection -LocalPort $ServerPort -State Listen -ErrorAction SilentlyContinue) {
        $listening = $true
        break
    }
}
if (-not $listening) { throw "SPT.Server did not open port $ServerPort within 6 minutes." }

$profileFile = Get-ChildItem (Join-Path $pcDir "SPT_Runtime\user\profiles") -Filter "*.json" | Select-Object -First 1
if (-not $profileFile) { throw "No headless profile was generated in SPT_Runtime\user\profiles." }
$profileId = $profileFile.BaseName
Write-Host "  [+] Generated headless ProfileId: $profileId" -ForegroundColor Green

# Seed clean valid HeadlessConfig.json (no trailing comma!) & VR profile
foreach ($entry in @(@{ Dir = $pcDir; Title = "FIKA-PC Headless" }, @{ Dir = $vrDir; Title = "FIKA-VR Headless" })) {
    $hc = [ordered]@{
        ProfileId      = $profileId
        BackendUrl     = "https://127.0.0.1:$ServerPort"
        StartMinimized = $true
        ExtraLogging   = $false
        Title          = $entry.Title
    } | ConvertTo-Json
    Set-Content -LiteralPath (Join-Path $entry.Dir "HeadlessConfig.json") -Value $hc -Encoding UTF8
}
New-Item -ItemType Directory -Path (Join-Path $vrDir "SPT_Runtime\user\profiles") -Force | Out-Null
Copy-Item -LiteralPath $profileFile.FullName -Destination (Join-Path $vrDir "SPT_Runtime\user\profiles\$($profileFile.Name)") -Force

# 7. Pin LAN Force IP in com.fika.core.cfg for both folders
Write-Host "`n[7/8] Configuring LAN Force IP ($ServerIP) & one-click Start/Stop scripts..." -ForegroundColor Cyan
$fikaCoreMinimal = @"
[Coop | Quest Sharing]
Quest Types = All
Show Notifications = true

[Gameplay]
Strict Inventory Sync = true

[Network]
Force IP = $ServerIP
Force Bind IP = $ServerIP
UDP Port = $FikaUdpPort
"@
foreach ($dir in @($pcDir, $vrDir)) {
    $cfgPath = Join-Path $dir "BepInEx\config\com.fika.core.cfg"
    if (Test-Path -LiteralPath $cfgPath) {
        $t = Get-Content -LiteralPath $cfgPath -Raw
        $t = $t -replace '(?m)^Quest Types =.*$', 'Quest Types = All'
        $t = $t -replace '(?m)^Show Notifications =.*$', 'Show Notifications = true'
        $t = $t -replace '(?m)^Strict Inventory Sync =.*$', 'Strict Inventory Sync = true'
        $t = $t -replace '(?m)^Force IP =.*$', "Force IP = $ServerIP"
        $t = $t -replace '(?m)^Force Bind IP =.*$', "Force Bind IP = $ServerIP"
        $t = $t -replace '(?m)^UDP Port =.*$', "UDP Port = $FikaUdpPort"
        Set-Content -LiteralPath $cfgPath -Value $t -Encoding UTF8
    } else {
        Set-Content -LiteralPath $cfgPath -Value $fikaCoreMinimal -Encoding UTF8
    }
}

# Create Stop-All-FIKA.bat, Start-FIKA-PC.bat, Start-FIKA-VR.bat
$stopBat = @"
@echo off
echo Stopping any running Fika Headless Manager, EscapeFromTarkov, and SPT.Server...
taskkill /F /IM FikaHeadlessManager.exe >nul 2>&1
taskkill /F /IM EscapeFromTarkov.exe >nul 2>&1
taskkill /F /IM SPT.Server.exe >nul 2>&1
timeout /t 2 /nobreak >nul
echo All FIKA processes stopped.
"@
Set-Content -LiteralPath (Join-Path $sharedDir "Stop-All-FIKA.bat") -Value $stopBat -Encoding ASCII

foreach ($pack in @(@{ Name = "FIKA-PC"; Dir = $pcDir }, @{ Name = "FIKA-VR"; Dir = $vrDir })) {
    $startBat = @"
@echo off
title $($pack.Name) Launcher
call "$sharedDir\Stop-All-FIKA.bat"
echo Starting $($pack.Name) SPT.Server...
start "$($pack.Name) SPT.Server" /D "$($pack.Dir)\SPT_Runtime" "$($pack.Dir)\SPT_Runtime\SPT.Server.exe"
echo Waiting for SPT.Server on port $ServerPort...
:waitloop
powershell -NoProfile -Command "if (Get-NetTCPConnection -LocalPort $ServerPort -State Listen -EA SilentlyContinue) { exit 0 } else { exit 1 }"
if errorlevel 1 (
    timeout /t 3 /nobreak >nul
    goto waitloop
)
echo SPT.Server is listening on port $ServerPort! Starting FikaHeadlessManager...
start "$($pack.Name) Headless Manager" /D "$($pack.Dir)" "$($pack.Dir)\FikaHeadlessManager.exe"
echo $($pack.Name) Server and Headless Client launched!
"@
    Set-Content -LiteralPath (Join-Path $pack.Dir "Start-$($pack.Name).bat") -Value $startBat -Encoding ASCII
}

# Clean up downloaded zip staging folder
Remove-Item -LiteralPath $toolsDir -Recurse -Force -ErrorAction SilentlyContinue

# 8. Optionally start Headless Manager for Desktop, otherwise stop the init server
if ($StartDesktopAfter) {
    Write-Host "`n[8/8] Starting FIKA-PC FikaHeadlessManager..." -ForegroundColor Green
    Start-Process -FilePath (Join-Path $pcDir "FikaHeadlessManager.exe") -WorkingDirectory $pcDir
} else {
    Write-Host "`n[8/8] Stopping init server (use Start-FIKA-PC.bat or Start-FIKA-VR.bat to launch)..." -ForegroundColor Cyan
    if (-not $srvProc.HasExited) { $srvProc | Stop-Process -Force }
}

Write-Host "`nDedicated FIKA + Fika-Headless setup complete!" -ForegroundColor Green
Write-Host "  Client Launcher URL : https://${ServerIP}:${ServerPort}"
Write-Host "  Start Desktop       : $pcDir\Start-FIKA-PC.bat"
Write-Host "  Start VR            : $vrDir\Start-FIKA-VR.bat"
Write-Host "  Stop All            : $sharedDir\Stop-All-FIKA.bat"
