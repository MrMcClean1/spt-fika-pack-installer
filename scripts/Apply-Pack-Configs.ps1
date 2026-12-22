<#
.SYNOPSIS
    Applies the curated LootingBots, QuestingBots, and Lots of Loot Redux (3x Loose / 2x Static) configs
    to one or more SPT client or dedicated server folders.
.EXAMPLE
    .\scripts\Apply-Pack-Configs.ps1 -Targets "C:\SPT-PC","C:\SPT-VR","\\192.0.2.10\D\FIKA-PC","\\192.0.2.10\D\FIKA-VR"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string[]]$Targets
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$CfgDir   = Join-Path $RepoRoot "configs"

$lootingBotsSrc = Join-Path $CfgDir "me.skwizzy.lootingbots.cfg"
$lotsOfLootSrc  = Join-Path $CfgDir "lotsofloot.default.json"
$skipperSrc     = Join-Path $CfgDir "com.terkoiz.skipper.cfg"
$bodycamSrc     = Join-Path $CfgDir "com.senze.bodycam.cfg"
$stanceSrc      = Join-Path $CfgDir "com.fontaine.spt-stance-overhaul.cfg"
$bbSrc          = Join-Path $CfgDir "backdoorbandit.config.json"
$fikaCoreSrc    = Join-Path $CfgDir "com.fika.core.cfg"
$qbClientSrc    = Join-Path $CfgDir "com.danw.questingbots.cfg"
$fogDeskSrc     = Join-Path $CfgDir "com.matsix.fogsix.desktop.cfg"
$fogVrSrc       = Join-Path $CfgDir "com.matsix.fogsix.vr.cfg"
$rotDeskSrc     = Join-Path $CfgDir "com.killdg.returnofthunderstorms.desktop.cfg"
$rotVrSrc       = Join-Path $CfgDir "com.killdg.returnofthunderstorms.vr.cfg"
$fcVrSrc        = Join-Path $CfgDir "com.mybutthasarash.forecaster.vr.cfg"

foreach ($root in $Targets) {
    if (-not (Test-Path -LiteralPath $root)) {
        Write-Warning "Skipping missing target path: $root"
        continue
    }
    Write-Host "Applying configs -> $root" -ForegroundColor Cyan

    # 1. LootingBots (protects loose loot, rare FiR quest items, high-value spawns)
    $bepCfgDir = Join-Path $root "BepInEx\config"
    New-Item -ItemType Directory -Path $bepCfgDir -Force | Out-Null
    Copy-Item -LiteralPath $lootingBotsSrc -Destination (Join-Path $bepCfgDir "me.skwizzy.lootingbots.cfg") -Force
    Write-Host "  [+] LootingBots: loose=None, fleaPrices=true, maxPMC=50k, maxScav=35k, containerDist=25m+LOS"

    # 1b. Optional client toggles (Skipper & Bodycam disabled by default until enabled in F12 / F10)
    if (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\Terkoiz.Skipper")) {
        Copy-Item -LiteralPath $skipperSrc -Destination (Join-Path $bepCfgDir "com.terkoiz.skipper.cfg") -Force
        Write-Host "  [+] Terkoiz.Skipper: 1. Enabled = false (toggle on via F12)"
    }
    if (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\SENZE - Bodycam.Client")) {
        $bcDest = Join-Path $bepCfgDir "com.senze.bodycam.cfg"
        $wasEnabled = $false
        if (Test-Path -LiteralPath $bcDest) {
            $oldBc = Get-Content -LiteralPath $bcDest -Raw
            if ($oldBc -match '(?ms)^\[00 - General\].*?^Enabled = true') { $wasEnabled = $true }
        }
        Copy-Item -LiteralPath $bodycamSrc -Destination $bcDest -Force
        if ($wasEnabled) {
            $newBc = Get-Content -LiteralPath $bcDest -Raw
            $newBc = [regex]::Replace($newBc, '(?ms)(^\[00 - General\].*?^Enabled = )false', '${1}true', 1)
            Set-Content -LiteralPath $bcDest -Value $newBc -Encoding UTF8
        }
        Write-Host "  [+] SENZE - Bodycam: CustomClear optics (lens blur/DoF/fisheye off, smooth motion); switch presets in F12 -> Senze - Bodycam Presets"
    }
    if (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\MoreCheckmarks")) {
        $mcDest = Join-Path $bepCfgDir "VIP.TommySoucy.MoreCheckmarks.cfg"
        if (Test-Path -LiteralPath $mcDest) {
            $mcTxt = Get-Content -LiteralPath $mcDest -Raw
            $mcTxt = $mcTxt -replace '(?m)^Only Show Hideout Checkmark On FIR Items =.*$', 'Only Show Hideout Checkmark On FIR Items = false'
            $mcTxt = $mcTxt -replace '(?m)^Show Quest Checkmarks for Non-FIR Items =.*$', 'Show Quest Checkmarks for Non-FIR Items = true'
            Set-Content -LiteralPath $mcDest -Value $mcTxt -Encoding UTF8
            Write-Host "  [+] MoreCheckmarks: non-FiR quest & hideout checkmarks enabled (matches PackTweaks no-FiR)"
        }
    }
    if (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\Realism\spt-stance-overhaul.dll")) {
        $stanceDest = Join-Path $bepCfgDir "com.fontaine.spt-stance-overhaul.cfg"
        if (Test-Path -LiteralPath $stanceDest) {
            $st = Get-Content -LiteralPath $stanceDest -Raw
            $st = $st -replace '(?m)^Enable Idle Arm Stamina Drain =.*$', 'Enable Idle Arm Stamina Drain = false'
            Set-Content -LiteralPath $stanceDest -Value $st -Encoding UTF8
        } else {
            Copy-Item -LiteralPath $stanceSrc -Destination $stanceDest -Force
        }
        Write-Host "  [+] Fontaine Stance Overhaul: Enable Idle Arm Stamina Drain = false"
    }

    # 1c. Remove dead/unused plugins (HollywoodGraphics auto-disables when AmandsGraphics is present; CloudSix-FikaSync has no headless host)
    $hgDir = Join-Path $root "BepInEx\plugins\HollywoodGraphics"
    if (Test-Path -LiteralPath $hgDir) {
        Remove-Item -LiteralPath $hgDir -Recurse -Force
        Write-Host "  [-] Removed redundant HollywoodGraphics (auto-disabled by AmandsGraphics)"
    }
    $csSync = Join-Path $root "BepInEx\plugins\CloudSix\CloudSix-FikaSync.dll"
    if (Test-Path -LiteralPath $csSync) {
        Remove-Item -LiteralPath $csSync -Force
        Write-Host "  [-] Removed unused CloudSix-FikaSync.dll (local CloudSix preserved)"
    }
    # Ensure FogSix's bundled DynamicFog server mod is removed when Forecaster is installed so they don't fight over raid fog
    $dynFogDir = Join-Path $root "SPT_Runtime\user\mods\DynamicFog"
    if ((Test-Path -LiteralPath (Join-Path $root "SPT_Runtime\user\mods\Forecaster")) -and (Test-Path -LiteralPath $dynFogDir)) {
        Remove-Item -LiteralPath $dynFogDir -Recurse -Force
        Write-Host "  [-] Removed DynamicFog server mod (Forecaster controls dynamic fog)"
    }
    # Remove That's Lit's bundled empty.thatslitcompat.json example file (contains broken _example_nv_scope template typo that logs an error on boot)
    $tlExample = Join-Path $root "BepInEx\plugins\ThatsLit\empty.thatslitcompat.json"
    if (Test-Path -LiteralPath $tlExample) {
        Remove-Item -LiteralPath $tlExample -Force
        Write-Host "  [-] Removed broken That's Lit example file (empty.thatslitcompat.json)"
    }

    # 1d. 2018 Atmosphere configs (Desktop full vs VR lighter preset)
    $isVrClient = Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\sptvr\SPT-VR.dll")
    if (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\FogSix")) {
        $src = if ($isVrClient) { $fogVrSrc } else { $fogDeskSrc }
        Copy-Item -LiteralPath $src -Destination (Join-Path $bepCfgDir "com.matsix.fogsix.cfg") -Force
        Write-Host ("  [+] FogSix ({0}): GroundMist=true, FroxelRes={1}, SunShadows={2}" -f $(if ($isVrClient) { "VR-light" } else { "Desktop" }), $(if ($isVrClient) { "Low/8 lights" } else { "High/24 lights" }), $(if ($isVrClient) { "false" } else { "true" }))
    }
    if (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\ReturnOfThunderstorms")) {
        $src = if ($isVrClient) { $rotVrSrc } else { $rotDeskSrc }
        Copy-Item -LiteralPath $src -Destination (Join-Path $bepCfgDir "com.killdg.returnofthunderstorms.cfg") -Force
        Write-Host ("  [+] Return Of Thunderstorms ({0}): Hurricane/TreeSway=true, Rain=55%/30%, Debris/Drops={1}" -f $(if ($isVrClient) { "VR-light" } else { "Desktop" }), $(if ($isVrClient) { "Off" } else { "On" }))
    }
    if ($isVrClient) {
        if (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\Forecaster")) {
            Copy-Item -LiteralPath $fcVrSrc -Destination (Join-Path $bepCfgDir "com.mybutthasarash.forecaster.cfg") -Force
            Write-Host "  [+] Forecaster (VR): Weather radar disabled by default (re-enable via F12 -> Forecaster -> Radar)"
        }
        $dmCfg = Join-Path $bepCfgDir "com.mpstark.dynamicmaps.cfg"
        if (Test-Path -LiteralPath $dmCfg) {
            $dmt = Get-Content -LiteralPath $dmCfg -Raw
            $dmt = $dmt -replace '(?m)^Mini-map enabled =.*$', 'Mini-map enabled = false'
            Set-Content -LiteralPath $dmCfg -Value $dmt -Encoding UTF8
        } elseif (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\mpstark-dynamicmaps")) {
            Set-Content -LiteralPath $dmCfg -Value "[5. Mini-map]`r`nMini-map enabled = false`r`n" -Encoding UTF8
        }
        Write-Host "  [+] DynamicMaps (VR): Mini-map radar disabled by default (re-enable via F12 -> DynamicMaps -> 5. Mini-map)"
    }

    # 2. QuestingBots (disable PMC bots unlocking locked quest/marked rooms + tune AI Limiter for headless CPU)
    if (Test-Path -LiteralPath $qbClientSrc) {
        Copy-Item -LiteralPath $qbClientSrc -Destination (Join-Path $bepCfgDir "com.danw.questingbots.cfg") -Force
        Write-Host "  [+] QuestingBots AI Limiter: enabled across large/medium maps (250-300m, MinBots=10)"
    }
    $qbPath = Join-Path $root "SPT_Runtime\user\mods\QuestingBots\config.json"
    if (Test-Path -LiteralPath $qbPath) {
        $qbText = Get-Content -LiteralPath $qbPath -Raw
        $pattern = '(?s)("unlocking_doors"\s*:\s*\{\s*"enabled"\s*:\s*\{[^}]*"pmc"\s*:\s*)true'
        if ($qbText -match $pattern) {
            $qbText = [regex]::Replace($qbText, $pattern, '${1}false')
        }
        $qbText = $qbText -replace '"delay_game_start_until_bot_gen_finishes"\s*:\s*true', '"delay_game_start_until_bot_gen_finishes": false'
        Set-Content -LiteralPath $qbPath -Value $qbText -Encoding UTF8
        Write-Host "  [+] QuestingBots: unlocking_doors.enabled.pmc = false, delay_game_start_until_bot_gen_finishes = false"
    }

    # 3. Lots of Loot Redux (7x Loose Loot / 2x Static Container Loot)
    $lolPath = Join-Path $root "SPT_Runtime\user\mods\archangelwtf-lotsoflootredux\Presets\default.json"
    if (Test-Path -LiteralPath (Split-Path -Parent $lolPath)) {
        Copy-Item -LiteralPath $lotsOfLootSrc -Destination $lolPath -Force
        Write-Host "  [+] Lots of Loot Redux: LooseLootMultiplier=7x, StaticLootMultiplier=2x"
    }

    # 3b. Backdoor Bandit (semiPlebMode=true so normal gunfire opens wooden locked doors, Marked/Keycards stay protected)
    $bbPath = Join-Path $root "SPT_Runtime\user\mods\BackdoorBanditServer\config\config.json"
    if (Test-Path -LiteralPath (Split-Path -Parent $bbPath)) {
        Copy-Item -LiteralPath $bbSrc -Destination $bbPath -Force
        Write-Host "  [+] Backdoor Bandit: semiPlebMode=true, breachingRoundOpensMetalDoors=true"
    }

    # Note: Scav Karma (no loss) and Frostbite removal are handled cleanly at runtime by the PackTweaks server mod
    # (SPT_Runtime\user\mods\PackTweaks\PackTweaks.dll) so SPT 4.1.7 SPT_Data file validation stays 100% intact.

    # 4. Fika Co-op Quest & Item Sync (preserves any existing LAN Force IP on servers)
    $fikaCfgPath = Join-Path $bepCfgDir "com.fika.core.cfg"
    if (Test-Path -LiteralPath $fikaCfgPath) {
        $ft = Get-Content -LiteralPath $fikaCfgPath -Raw
        $ft = $ft -replace '(?m)^Quest Types =.*$', 'Quest Types = All'
        $ft = $ft -replace '(?m)^Show Notifications =.*$', 'Show Notifications = true'
        $ft = $ft -replace '(?m)^Strict Inventory Sync =.*$', 'Strict Inventory Sync = true'
        $ft = $ft -replace '(?m)^Player Load Priority =.*$', 'Player Load Priority = High'
        $ft = $ft -replace '(?m)^Max Bundle Lock =.*$', 'Max Bundle Lock = 10'
        Set-Content -LiteralPath $fikaCfgPath -Value $ft -Encoding UTF8
    } elseif (Test-Path -LiteralPath (Join-Path $root "BepInEx\plugins\Fika")) {
        Copy-Item -LiteralPath $fikaCoreSrc -Destination $fikaCfgPath -Force
    }
    $fikaHlCfg = Join-Path $bepCfgDir "com.fika.headless.cfg"
    if (Test-Path -LiteralPath $fikaHlCfg) {
        $ht = Get-Content -LiteralPath $fikaHlCfg -Raw
        $ht = $ht -replace '(?m)^Update Rate =.*$', 'Update Rate = 45'
        Set-Content -LiteralPath $fikaHlCfg -Value $ht -Encoding UTF8
        Write-Host "  [+] Fika Headless: Update Rate = 45"
    }
    $fikaSrvCfg = Join-Path $root "SPT_Runtime\user\mods\fika-server\assets\configs\fika.jsonc"
    if (Test-Path -LiteralPath $fikaSrvCfg) {
        $fc = Get-Content -LiteralPath $fikaSrvCfg -Raw | ConvertFrom-Json
        $fc.client.useInertia = $false
        $fc.client.sharedQuestProgression = $true
        $fc.client.dynamicVExfils = $true
        $fc.client.allowFreeCam = $true
        $fc.client.allowSpectateBots = $true
        $fc.client.pmcFoundInRaid = $true
        $fc.server.allowItemSending = $true
        $fc.server.sentItemsLoseFIR = $false
        if ($fc.headless -and $null -ne $fc.headless.restartAfterAmountOfRaids) {
            $fc.headless.restartAfterAmountOfRaids = 3
        }
        $fc | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $fikaSrvCfg -Encoding UTF8
    }
    Write-Host "  [+] Fika Co-op Sync: useInertia=false, sharedQuestProgression=true, dynamicVExfils=true, allowFreeCam/SpectateBots=true, pmcFoundInRaid=true, allowItemSending=true"
}

Write-Host "`nDone! Restart any running SPT.Server / FikaHeadlessManager instances for changes to take effect." -ForegroundColor Green
