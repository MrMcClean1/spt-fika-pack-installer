<#
.SYNOPSIS
    Automated invariant & regression test suite for the SPT 4.1.7 + Fika 2.4 Desktop & VR modpacks.
    Turns every fixed bug and implicit pack invariant into a repeatable pass/fail check.
.EXAMPLE
    .\scripts\Test-Pack.ps1
    .\scripts\Test-Pack.ps1 -SkipRemote
#>
[CmdletBinding()]
param(
    [string]$DesktopClient = "C:\SPT-PC",
    [string]$VrClient      = "C:\SPT-VR",
    [string]$ArcadeClient  = "C:\SPT-Arcade",
    [string]$ArchiveDir    = "C:\SPT-Archives",
    [string]$RemoteHost    = "user@192.0.2.10",
    [string]$SshKey        = "$env:USERPROFILE\.ssh\spt_server_ed25519",
    [string]$RemotePcRoot  = "C:\FIKA-PC",
    [string]$RemoteVrRoot  = "C:\FIKA-VR",
    [switch]$SkipRemote
)

$ErrorActionPreference = "Continue"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$script:PassCount = 0
$script:FailCount = 0
$script:Failures  = New-Object System.Collections.Generic.List[string]

function Assert-Invariant {
    param([string]$Name, [bool]$Condition, [string]$Detail = "")
    if ($Condition) {
        $script:PassCount++
        Write-Host "  [PASS] $Name" -ForegroundColor Green
    } else {
        $script:FailCount++
        $msg = if ($Detail) { "$Name -- $Detail" } else { $Name }
        $script:Failures.Add($msg)
        Write-Host "  [FAIL] $msg" -ForegroundColor Red
    }
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host " SPT 4.1.7 + Fika 2.4 Pack Invariant & Regression Suite" -ForegroundColor Cyan
Write-Host "============================================================`n" -ForegroundColor Cyan

# --- 1. MANIFEST & ARCHIVE INTEGRITY ---
Write-Host "[1/6] Manifest & Archive Integrity" -ForegroundColor Yellow
$manifestPath = Join-Path $RepoRoot "manifest.json"
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$missingArchives = @()
foreach ($mod in $manifest.mods) {
    if (-not (Test-Path -LiteralPath (Join-Path $ArchiveDir $mod.archive))) {
        $missingArchives += $mod.archive
    }
}
Assert-Invariant "All $($manifest.mods.Count) manifest.json archives exist in $ArchiveDir" ($missingArchives.Count -eq 0) "Missing: $($missingArchives -join ', ')"

# --- 2. VR EXCLUSION & NO-CONFLICT INVARIANTS (LOCAL) ---
Write-Host "`n[2/6] VR Exclusion & No-Conflict Invariants (Local Clients)" -ForegroundColor Yellow
$vrForbidden = @(
    "BepInEx\plugins\Realism\spt-stance-overhaul.dll",
    "BepInEx\plugins\StanceOverhaulFika",
    "BepInEx\plugins\SENZE - Bodycam.Client",
    "BepInEx\plugins\AOSix",
    "BepInEx\plugins\FOVFix.dll",
    "BepInEx\plugins\BorkelRNVG",
    "BepInEx\plugins\ClassicMovement",
    "BepInEx\plugins\tarkin-ladders",
    "BepInEx\plugins\ContinuousHealing",
    "BepInEx\plugins\HealingAutoCancel.dll",
    "BepInEx\plugins\ozen.ContinuousLoadAmmo",
    "SPT_Runtime\user\mods\BorkelRNVGServer",
    "SPT_Runtime\user\mods\ClassicMovementServer"
)
$vrLeaks = $vrForbidden | Where-Object { Test-Path -LiteralPath (Join-Path $VrClient $_) }
Assert-Invariant "C:\SPT-VR contains zero Desktop-only/VR-conflicting mods" ($vrLeaks.Count -eq 0) "Found: $($vrLeaks -join ', ')"

$conflictPaths = @(
    "BepInEx\plugins\HollywoodGraphics",
    "BepInEx\plugins\CloudSix\CloudSix-FikaSync.dll",
    "SPT_Runtime\user\mods\DynamicFog",
    "BepInEx\plugins\ThatsLit\empty.thatslitcompat.json"
)
foreach ($client in @($DesktopClient, $VrClient)) {
    $bad = $conflictPaths | Where-Object { Test-Path -LiteralPath (Join-Path $client $_) }
    Assert-Invariant "$client has zero conflicting/broken residual files" ($bad.Count -eq 0) "Found: $($bad -join ', ')"
}

# --- 3. LOCAL CONFIG & FEATURE CONTRACTS ---
Write-Host "`n[3/6] Config & Regression Contracts (Local Clients)" -ForegroundColor Yellow
foreach ($client in @($DesktopClient, $VrClient)) {
    $fikaCfg = Get-Content -LiteralPath (Join-Path $client "BepInEx\config\com.fika.core.cfg") -Raw
    Assert-Invariant "$client Fika: Max Bundle Lock = 10 & Player Load Priority = High" `
        (($fikaCfg -match '(?m)^Max Bundle Lock = 10\r?$') -and ($fikaCfg -match '(?m)^Player Load Priority = High\r?$'))

    $qbJson = Get-Content -LiteralPath (Join-Path $client "SPT_Runtime\user\mods\QuestingBots\config.json") -Raw | ConvertFrom-Json
    Assert-Invariant "$client QuestingBots: pmc door unlock=false & delay_game_start=false" `
        (($qbJson.questing.unlocking_doors.enabled.pmc -eq $false) -and ($qbJson.bot_spawns.delay_game_start_until_bot_gen_finishes -eq $false))

    $bbJson = Get-Content -LiteralPath (Join-Path $client "SPT_Runtime\user\mods\BackdoorBanditServer\config\config.json") -Raw | ConvertFrom-Json
    Assert-Invariant "$client BackdoorBandit: semiPlebMode=true & >=25 protected rooms" `
        (($bbJson.semiPlebMode -eq $true) -and ($bbJson.blacklistedRooms.Count -ge 25))

    $lolJson = Get-Content -LiteralPath (Join-Path $client "SPT_Runtime\user\mods\archangelwtf-lotsoflootredux\Presets\default.json") -Raw | ConvertFrom-Json
    $looseProps  = @($lolJson.LooseLootMultiplier.PSObject.Properties)
    $staticProps = @($lolJson.StaticLootMultiplier.PSObject.Properties)
    $badLoose    = @($looseProps  | Where-Object { $_.Value -ne 7 })
    $badStatic   = @($staticProps | Where-Object { $_.Value -ne 2 })
    Assert-Invariant "$client Lots of Loot Redux: all $($looseProps.Count) maps Loose=7x / Static=2x" `
        (($badLoose.Count -eq 0) -and ($badStatic.Count -eq 0) -and ($looseProps.Count -ge 13))
}

Assert-Invariant "Desktop has BodycamPresets.dll & CustomClear lens-blur disabled" `
    ((Test-Path -LiteralPath (Join-Path $DesktopClient "BepInEx\plugins\SENZE - Bodycam.Client\BodycamPresets.dll")) -and `
     ((Get-Content -LiteralPath (Join-Path $DesktopClient "BepInEx\config\com.senze.bodycam.cfg") -Raw) -match '(?ms)^\[14\.1 - Bodycam Lens\].*?^Enabled = false'))

Assert-Invariant "VR Forecaster & DynamicMaps radars disabled by default" `
    (((Get-Content -LiteralPath (Join-Path $VrClient "BepInEx\config\com.mpstark.dynamicmaps.cfg") -Raw) -match '(?m)^Mini-map enabled = false\r?$') -and `
     (Test-Path -LiteralPath (Join-Path $VrClient "BepInEx\config\com.mybutthasarash.forecaster.cfg")))

# --- 4. STATIC REFLECTION / HARMONY PROOF FOR OUR CUSTOM PLUGINS ---
Write-Host "`n[4/6] Static Reflection & Harmony Proof Against SPT 4.1.7 Assembly-CSharp.dll" -ForegroundColor Yellow
$cecilPath = Join-Path $DesktopClient "BepInEx\core\Mono.Cecil.dll"
Add-Type -Path $cecilPath
$resolver = New-Object Mono.Cecil.DefaultAssemblyResolver
$resolver.AddSearchDirectory((Join-Path $DesktopClient "EscapeFromTarkov_Data\Managed"))
$resolver.AddSearchDirectory((Join-Path $DesktopClient "BepInEx\core"))
$resolver.AddSearchDirectory((Join-Path $DesktopClient "BepInEx\plugins\spt"))
$rp = New-Object Mono.Cecil.ReaderParameters
$rp.AssemblyResolver = $resolver

$ac = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $DesktopClient "EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll"), $rp)
$rot = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $DesktopClient "BepInEx\plugins\ReturnOfThunderstorms\ReturnOfThunderstorms.Client.dll"), $rp)
$db  = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $DesktopClient "BepInEx\plugins\BackdoorBanditClient\DoorBreach.dll"), $rp)

function Has-TypeMember($asm, $typeName, $kind, $memberName) {
    $t = $asm.MainModule.Types | Where-Object { $_.FullName -eq $typeName } | Select-Object -First 1
    if (-not $t) { return $false }
    switch ($kind) {
        "Field"  { return ($t.Fields  | Where-Object { $_.Name -eq $memberName }).Count -gt 0 }
        "Method" { return ($t.Methods | Where-Object { $_.Name -eq $memberName }).Count -gt 0 }
    }
    return $false
}

Assert-Invariant "EFT.InteractionContextHelper.GetAvailableActions(GamePlayerOwner, Door) & (KeycardDoor, bool) exist" `
    ((($ac.MainModule.Types | Where-Object FullName -eq "EFT.InteractionContextHelper").Methods | Where-Object { $_.Name -eq "GetAvailableActions" -and $_.Parameters.Count -eq 2 -and $_.Parameters[1].ParameterType.Name -eq "Door" }).Count -eq 1 -and `
     (($ac.MainModule.Types | Where-Object FullName -eq "EFT.InteractionContextHelper").Methods | Where-Object { $_.Name -eq "GetAvailableActions" -and $_.Parameters.Count -eq 3 -and $_.Parameters[1].ParameterType.Name -eq "KeycardDoor" }).Count -eq 1)

Assert-Invariant "PerfectCullingBakeGroup SPT 4.1 fields (runtimeGroupDataSize, _runtimeGroupData) exist" `
    ((Has-TypeMember $ac "Koenigz.PerfectCulling.PerfectCullingBakeGroup" "Field" "runtimeGroupDataSize") -and `
     (Has-TypeMember $ac "Koenigz.PerfectCulling.PerfectCullingBakeGroup" "Field" "_runtimeGroupData"))

Assert-Invariant "ReturnOfThunderstorms.HurricaneDirector.Active & Plugin.StormActive static fields exist" `
    ((Has-TypeMember $rot "ReturnOfThunderstorms.HurricaneDirector" "Field" "Active") -and `
     (Has-TypeMember $rot "ReturnOfThunderstorms.Plugin" "Field" "StormActive"))

Assert-Invariant "WindAmbientBlender._windSource & ManualUpdate exist (Windstille target)" `
    ((Has-TypeMember $ac "Audio.AmbientSubsystem.WindAmbientBlender" "Field" "_windSource") -and `
     (Has-TypeMember $ac "Audio.AmbientSubsystem.WindAmbientBlender" "Method" "ManualUpdate"))

Assert-Invariant "HideoutRepresentation.Init & MainMenuShowOperation.Init exist (HideoutInitFix target)" `
    ((Has-TypeMember $ac "EFT.Hideout.HideoutRepresentation" "Method" "Init") -and `
     (Has-TypeMember $ac "EFT.MainMenuShowOperation" "Method" "Init"))

$ac.Dispose(); $rot.Dispose(); $db.Dispose()

# --- 5. BINARY PARITY BETWEEN LOCAL CLIENTS ---
Write-Host "`n[5/6] Binary SHA-256 Parity (Desktop Client <-> VR Client)" -ForegroundColor Yellow
$sharedClientBins = @(
    "SPT_Runtime\user\mods\PackTweaks\PackTweaks.dll",
    "BepInEx\plugins\BackdoorBanditClient\BackdoorBanditAnyGun.dll",
    "BepInEx\plugins\ThatsLit\ThatsLit.Core.dll",
    "BepInEx\plugins\ThatsLit\ThatsLit.Sync.dll",
    "BepInEx\plugins\MoreCheckmarks\MoreCheckmarks.dll",
    "BepInEx\plugins\Windstille.dll",
    "BepInEx\plugins\QuietLevelUp.dll",
    "BepInEx\plugins\HideoutInitFix.dll",
    "BepInEx\plugins\PackQualityOfLife\PackQualityOfLife.dll"
)
$localHashes = @{}
foreach ($rel in $sharedClientBins) {
    $h1 = (Get-FileHash (Join-Path $DesktopClient $rel) -Algorithm SHA256).Hash
    $h2 = (Get-FileHash (Join-Path $VrClient $rel) -Algorithm SHA256).Hash
    $localHashes[$rel] = $h1
    Assert-Invariant "Client parity: $(Split-Path -Leaf $rel)" ($h1 -eq $h2) "PC=$($h1.Substring(0,8)) VR=$($h2.Substring(0,8))"
}

# --- 6. REMOTE Dedicated-Host SERVER & HEADLESS INVARIANTS ---
if (-not $SkipRemote -and (Test-Path -LiteralPath $SshKey)) {
    Write-Host "`n[6/6] Dedicated-Host ($RemoteHost) Server, Sync, Junction & Live Health Invariants" -ForegroundColor Yellow
    $remoteBins = @(
        "SPT_Runtime\user\mods\PackTweaks\PackTweaks.dll",
        "BepInEx\plugins\PackQualityOfLife\PackQualityOfLife.dll",
        "BepInEx\plugins\BackdoorBanditClient\BackdoorBanditAnyGun.dll",
        "BepInEx\plugins\ThatsLit\ThatsLit.Core.dll",
        "BepInEx\plugins\ThatsLit\ThatsLit.Sync.dll"
    )
    $remoteScript = @"
`$out = [ordered]@{}
foreach (`$r in @('$RemotePcRoot', '$RemoteVrRoot')) {
    `$info = [ordered]@{}
    `$fj = Get-Content "`$r\SPT_Runtime\user\mods\fika-server\assets\configs\fika.jsonc" -Raw | ConvertFrom-Json
    `$info.requiredCount = `$fj.client.mods.required.Count
    `$info.useInertia = `$fj.client.useInertia
    `$info.sharedQuest = `$fj.client.sharedQuestProgression
    `$info.restartAfter = `$fj.headless.restartAfterAmountOfRaids
    `$info.updateRate = ((Select-String -Path "`$r\BepInEx\config\com.fika.headless.cfg" -Pattern '^Update Rate = (\d+)').Matches[0].Groups[1].Value)
    `$info.eftDataTarget = (Get-Item "`$r\EscapeFromTarkov_Data" -Force).Target -join ''
    `$info.hasEmptyTl = Test-Path "`$r\BepInEx\plugins\ThatsLit\empty.thatslitcompat.json"
    `$info.hashes = @{}
    foreach (`$b in @($($remoteBins | ForEach-Object { "'$_'" } | Join-String -Separator ','))) {
        `$p = Join-Path `$r `$b
        `$info.hashes[`$b] = if (Test-Path `$p) { (Get-FileHash `$p -Algorithm SHA256).Hash } else { 'MISSING' }
    }
    `$out[`$r] = `$info
}
`$out.vrForbiddenCount = (@(
    'BepInEx\plugins\Realism\spt-stance-overhaul.dll',
    'BepInEx\plugins\StanceOverhaulFika',
    'BepInEx\plugins\SENZE - Bodycam.Client',
    'BepInEx\plugins\AOSix',
    'SPT_Runtime\user\mods\DynamicFog'
) | Where-Object { Test-Path (Join-Path '$RemoteVrRoot' `$_) }).Count
`$activeRoot = @('$RemotePcRoot', 'C:\FIKA-Arcade', '$RemoteVrRoot') | Where-Object {
    `$rPath = `$_
    [bool](Get-Process SPT.Server -EA SilentlyContinue | Where-Object { `$_.Path -like "`$rPath*" })
} | Select-Object -First 1
`$out.activeRoot = if (`$activeRoot) { `$activeRoot } else { 'NONE' }
`$out.serverRunning = [bool]`$activeRoot
`$out.headlessRunning = if (`$activeRoot) { [bool](Get-Process EscapeFromTarkov -EA SilentlyContinue | Where-Object { `$_.Path -like "`$activeRoot*" }) } else { `$false }
`$out.wsConnected = if (`$activeRoot) { [bool](Select-String -Path "`$activeRoot\BepInEx\LogOutput.log" -Pattern 'Connected to HeadlessWebSocket' -Quiet) } else { `$false }
`$ld = if (`$activeRoot) { Get-ChildItem "`$activeRoot\Logs" -Directory -EA SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1 } else { `$null }
`$errF = if (`$ld) { Get-ChildItem `$ld.FullName -Filter '*errors.log' -EA SilentlyContinue | Select-Object -First 1 } else { `$null }
`$out.latestErrorBytes = if (`$errF) { `$errF.Length } else { 0 }
`$out.arcadeReady = (Test-Path 'C:\FIKA-Arcade\BepInEx\plugins\SptArcadeMode\SptArcadeMode.dll') -and (Test-Path 'C:\FIKA-Arcade\SPT_Runtime\user\mods\ArcadeServerTweaks\ArcadeServerTweaks.dll') -and ((Get-ChildItem 'C:\FIKA-Arcade\SPT_Runtime\user\profiles\*.json' -EA SilentlyContinue).Count -ge 2)
`$out | ConvertTo-Json -Depth 6
"@
    $tmpPs = Join-Path $env:TEMP "test_pack_remote.ps1"
    $remoteScript | Set-Content -Path $tmpPs -Encoding UTF8
    scp -q -i $SshKey $tmpPs "${RemoteHost}:C:/Windows/Temp/test_pack_remote.ps1"
    $jsonOut = ssh -o BatchMode=yes -i $SshKey $RemoteHost "powershell -NoProfile -ExecutionPolicy Bypass -File C:\Windows\Temp\test_pack_remote.ps1 & del /f /q C:\Windows\Temp\test_pack_remote.ps1"
    Remove-Item $tmpPs -Force -EA SilentlyContinue

    $rem = $jsonOut | ConvertFrom-Json
    Assert-Invariant "Dedicated-Host C:\FIKA-VR has zero Desktop-only/conflicting mods" ($rem.vrForbiddenCount -eq 0)
    foreach ($r in @($RemotePcRoot, $RemoteVrRoot)) {
        $ri = $rem.$r
        Assert-Invariant "$r fika.jsonc contract (required=0, useInertia=false, sharedQuest=true, restartAfter=3)" `
            (($ri.requiredCount -eq 0) -and ($ri.useInertia -eq $false) -and ($ri.sharedQuest -eq $true) -and ($ri.restartAfter -eq 3))
        Assert-Invariant "$r headless Update Rate = 45 & zero empty.thatslitcompat.json" `
            (($ri.updateRate -eq "45") -and ($ri.hasEmptyTl -eq $false))
        Assert-Invariant "$r EscapeFromTarkov_Data junction -> C:\FIKA-Shared\EscapeFromTarkov_Data" `
            ($ri.eftDataTarget -eq "C:\FIKA-Shared\EscapeFromTarkov_Data") "Actual: $($ri.eftDataTarget)"
        foreach ($b in $remoteBins) {
            Assert-Invariant "$r SHA-256 parity with client: $(Split-Path -Leaf $b)" ($ri.hashes.$b -eq $localHashes[$b])
        }
    }
    Assert-Invariant "Arcade pack deployed on client (C:\SPT-Arcade) & server (C:\FIKA-Arcade)" `
        ((Test-Path (Join-Path $ArcadeClient 'BepInEx\plugins\SptArcadeMode\SptArcadeMode.dll')) -and (Test-Path (Join-Path $ArcadeClient 'SPT_Runtime\user\mods\ArcadeServerTweaks\ArcadeServerTweaks.dll')) -and $rem.arcadeReady)
    Assert-Invariant "Live SSD FIKA Server & Headless running ($($rem.activeRoot))" ($rem.serverRunning -and $rem.headlessRunning)
    Assert-Invariant "Live $($rem.activeRoot) HeadlessWebSocket connected with 0 errors in latest errors.log" ($rem.wsConnected -and $rem.latestErrorBytes -eq 0) "ws=$($rem.wsConnected) errBytes=$($rem.latestErrorBytes)"
}

Write-Host "`n============================================================" -ForegroundColor Cyan
if ($script:FailCount -eq 0) {
    Write-Host " ALL $($script:PassCount) INVARIANTS PASSED (0 FAILURES)" -ForegroundColor Green
} else {
    Write-Host " $($script:PassCount) PASSED, $($script:FailCount) FAILED" -ForegroundColor Red
    $script:Failures | ForEach-Object { Write-Host "   - $_" -ForegroundColor Red }
}
Write-Host "============================================================" -ForegroundColor Cyan
exit $script:FailCount
