# SPT 4.1 Desktop + VR Modpack & Dedicated Fika-Headless Installer

Automated installer, config pack, and dedicated **[Project Fika](https://github.com/project-fika/Fika-Headless)** (`SPT.Server` + `Fika-Headless` + `FikaHeadlessManager`) builder for **SPT 4.1.7** (EFT `0.16.9.5-40743`), supporting both **Desktop (`SPT-PC`)** and **VR (`SPT-VR 2.0`)** side by side.

- **License & Legal:** All original C# mods (`src/`), scripts (`scripts/`), and configuration presets (`configs/`) are released under the **[MIT License](LICENSE)**. No Escape from Tarkov game files, SPT binaries, or third-party mod binaries are redistributed — see **[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)** for full attributions.

> **Note:** This repository contains **only installation scripts, original C# source code, manifest metadata, and curated config presets** — no Escape from Tarkov game files, SPT binaries, or third-party mod binaries are redistributed here. Download the base SPT 4.1 install and mod archives listed in [`manifest.json`](manifest.json) first.

---

## Features

- **Dual Desktop + VR Client Installer (`scripts/Install-SPT-Pack.ps1`)**
  - Installs all **41 Desktop mods** (including `CloudSix-FikaSync.dll`) into your Desktop SPT folder.
  - Installs **`SPT-VR 2.0.0`** (including `SPT-VR-FikaSync.dll`) + **34 VR-compatible mods** into your VR SPT folder while automatically excluding the **7 VR-conflicting flat-screen mods**.
  - **Fast-copy optimization:** Extracts huge solid 7z packs (`WTT-Armory`, `WTT-ContentBackport`, `WTT-PackNStrap`) **once** and copies unpacked files directly to VR (~20 minutes faster).
- **Dedicated FIKA + Fika-Headless Server Builder (`scripts/Setup-Fika-Headless-Server.ps1`)**
  - Builds both **`FIKA-PC`** and **`FIKA-VR`** on a dedicated Windows host while sharing a single **`EscapeFromTarkov_Data`** folder via NTFS Directory Junction (**saves ~57 GB** of disk space).
  - Auto-downloads official **`Fika-Headless v1.5.4`** & **`FikaHeadlessManager v1.5.1`** releases.
  - Strips pure visual/UI/VR-rendering client plugins from headless clients to minimize RAM usage while keeping all AI/WTT/Fika plugins (and `SPT-VR-FikaSync.dll` on `FIKA-VR`).
  - Automatically configures `http.json`, `fika.jsonc` (`0.0.0.0:6969`, LAN `backendIp`, `headless.profiles.amount = 1`, `restartAfterAmountOfRaids = 1`), `com.fika.core.cfg` (LAN `Force IP` + `Force Bind IP`), valid `HeadlessConfig.json`, LAN-scoped Windows Firewall rules (`TCP 6969` & `UDP 25565`, all profiles), and one-click `Start-FIKA-PC.bat` / `Start-FIKA-VR.bat` / `Stop-All-FIKA.bat` launchers.
- **Curated Quest & Loot Protection Configs (`scripts/Apply-Pack-Configs.ps1`)**
  - **LootingBots:** Disables loose-item looting, enables real Flea Market pricing, caps bots at **50,000₽ (PMCs)** / **35,000₽ (Scavs)** so high-value & rare FiR quest/hideout items stay safe, enables container line-of-sight checks + `25m` range, and keeps corpse looting enabled.
  - **QuestingBots:** Disables PMC bots unlocking locked quest/marked rooms (`unlocking_doors.enabled.pmc = false`) and enables the **AI Limiter** across large/medium maps (`250–300m`, `Min Bots = 10`) to keep headless CPU frame times smooth.
  - **Lots of Loot Redux:** Tuned to **`7x` Loose Loot** / **`2x` Container Loot** across all 13 maps.
  - **Backdoor Bandit + Fika Addon (`v3.0.1`) + Semi-Pleb Any Gun Addon:** Lets **any firearm** shoot open both wooden and metal regular locked doors (`semiPlebMode: true` + [BackdoorBanditAnyGun.cs](src/BackdoorBanditAnyGun/BackdoorBanditAnyGun.cs)), while keeping all **25** high-value Marked, Ref, Labs Keycard, KIBA, ULTRA Medical, Relaxation, and Rusted Bloody rooms blacklisted and protected.
  - **PackTweaks Server Mod (`v1.9.0`) + `RemoveFrostbiteOverlay` + `QuietLevelUp`:** Clean runtime SPT 4.1.7 server mod ([src/PackTweaks/PackTweaks.cs](src/PackTweaks/PackTweaks.cs)) — zero modification of SPT core `SPT_Data` files:
    - **All Outfits Automatically Unlocked:** Unlocks every USEC, BEAR, Prestige, Boss, Scav (`AllTheClothes`), and WTT custom outfit automatically across all traders (free `0₽`, Level 1, 0 quests/rep), default templates, and every player profile on startup.
    - **No Scav Karma Loss:** Clamps all negative `StandingForKill` penalties to `0` (positive PMC kills & extract gains unchanged).
    - **No Frostbite:** Zeroes all `Buffs_Frostbite` debuffs and disables `EnableKhorvodEvent`, paired with `RemoveFrostbiteOverlay` on clients.
    - **No Found-in-Raid (FiR) Requirements:** Removes `OnlyFoundInRaid` / `IsSpawnedInSession` / `RequiredItemsAreFiR` from every quest & objective (including daily/weekly repeatable quests, achievements, and prestige) and every hideout stage upgrade, improvement, customisation, and craft requirement.
    - **Flea Market Unlocked at Level 1:** Sets `MinUserLevel = 1`, disables `TieredFlea` item/ammo level locks, and removes Flea FiR listing restrictions.
    - **Carry Weight Limits Disabled:** Raises all `Stamina` / `Inertia` overweight thresholds so you never incur yellow/red overweight penalties while keeping Endurance leveling intact.
    - **3x Faster Skill Progression / 6x Metabolism + No Skill Fatigue (+ Silent Level-Up Toast):** Multiplies `SkillProgressRate`, `WeaponSkillProgressRate`, and `SkillFreshPoints` by **3x**, multiplies `Metabolism.EnergyRecoveryRate` & `HydrationRecoveryRate` by **2x** (**6x total** Metabolism leveling), and disables all skill fatigue (`SkillFatiguePerPoint = 0`, `SkillMinEffectiveness = 1`, `SkillPointsBeforeFatigue = 9999`), paired with [QuietLevelUp.cs](src/QuietLevelUp/QuietLevelUp.cs) so level-up notifications remain visible without playing the sound (toggleable in `F12`).
    - **Quality-of-Life Progression Tuning:** **3x total XP** (raid end multipliers + quest & repeatable rewards), **1/3 food & water decay speed**, **3x faster** Hideout build/improvement/craft timers, **1–2 hour** insurance returns, and **+15 minute** longer raid timers across all playable maps.
  - **Fika Co-op Quest & Item Sync:** Enabled `useInertia: false`, `sharedQuestProgression: true`, `dynamicVExfils: true`, `allowFreeCam: true`, `allowSpectateBots: true`, `pmcFoundInRaid: true`, `allowItemSending: true`, `sentItemsLoseFIR: false` (server `fika.jsonc`) and `Quest Types = All`, `Strict Inventory Sync = true` (client `com.fika.core.cfg`).
  - **Optional Client Toggles (Disabled by Default):** `Terkoiz.Skipper` (enable anytime in `F12` → `Terkoiz.Skipper` → `1. Enabled`) and `SENZE - Bodycam` (Desktop only — toggle via `F10`/`F12`; `[REC]` HUD, vignette, chromatic aberration, motion blur, and harsh camera shake disabled by default, with live `BodycamPresets v1.1.0` switcher between `CustomClear` and `DefaultNoRec` PLUS unlocked **`60°–145°` Custom Horizontal FOV** override to pull the Bodycam closer than Senze's 120° floor).
- **Separate Hardlinked Arcade / Arena Pack (`C:\SPT-Arcade` + `C:\FIKA-Arcade`):**
  - Uses NTFS junctions + hardlinks (<1 GB real disk on client, <10 MB on server) so Tactical `SPT-PC` / `SPT-VR` / `FIKA-PC` / `FIKA-VR` progression and configs stay **100% untouched**.
  - **`ArcadeServerTweaks` (`v1.2.0`, [src/ArcadeServerTweaks/ArcadeServerTweaks.cs](src/ArcadeServerTweaks/ArcadeServerTweaks.cs)):** Keep all gear on death (`LostOnDeathConfig`), all traders unlocked LL1–LL4 with **zero purchase/stock limits** and **all barter-only guns/gear converted to Roubles**, zero quest locks, instant 1s Hideout builds/crafts, +40% stamina capacity / +50% regen, live Client ↔ Headless mode sync (`/arcade/sync`), plus `fika.jsonc` `fastLoad: true` & co-op DBNO `reviveConfig.enabled: true` and a clean maxed Level 70 **`Arcade`** profile (`1,000,499,999₽`).
  - **`SptArcadeMode` (`v1.4.0`, [src/SptArcadeMode/SptArcadeMode.cs](src/SptArcadeMode/SptArcadeMode.cs)):** Full Arena plugin supporting both client & Fika-Headless with live mode sync (`/arcade/sync`), pre-lethal Fika-safe Arena Respawn (non-extending wall-clock shield + `F8` drop shield), **Infinite Match Length (`TDM / FFA`)** (unlimited score + 12h raid timer), **Extra Physical Magazines (`5x` default, adjustable `1–10`, never changes mag capacity!)**, and **Infinite Weapon Durability** (`true` default, plus optional **`Malfunctions After Many Rounds`** after 120+ shots!).
- **Shotgun Balancing Stack (All Packs — Desktop, VR & Arcade):**
  - **`Gaussian Shotgun Pattern` (`v0.1.0`, zeroalpha):** Replaces vanilla EFT's hollow-donut spread with a center-weighted Gaussian pattern (`Affect bots = false` by default in `F12`).
  - **`Make-Shotguns-Great-Again` (`v1.23.0`) + `Lots-of-Ammo` (`v2.0.2`, ViniHNS):** Rebalanced shotgun ballistics, custom shells (Dragon's Breath, Frag-12, flechette/buckshot/slugs), attachments, and firearms (hardlinked across packs).
  - **`Shotgun Blunt Force Trauma` (`v1.0.0`, [src/ShotgunBluntTrauma/ShotgunBluntTrauma.cs](src/ShotgunBluntTrauma/ShotgunBluntTrauma.cs)):** Applies realistic blunt bruising damage, stamina shock, and helmet concussion when armored targets stop shotgun hits (`Enable For Players = true`, `Enable For Bots = false` by default in `F12`).
    1. **Team Deathmatch (TDM / Arena Respawn):** 5v5 USEC vs BEAR (`4` friendly AI teammates + you vs `5` enemy PMCs) with top-center scoreboard, blue `[ALLY]` markers, no friendly fire (configurable), unlimited fast 3s respawns with spawn shield + full restore, first to `35` kills wins with auto next-round reset.
    2. **Free For All (FFA):** Everyone-vs-everyone PMC chaos (`9` continuous bots), unlimited fast 3s respawns, first to `25` kills wins with auto next-round reset.
    3. **Wave Survival / Horde + Boss Rounds** (escalating waves, 15s intermission full restore, Tarkov Boss every 5th wave, safe 12-bot CPU cap).
    4. **Gun Game / Escalation** (10-tier weapon ladder: PL-15 → MP9-N → UMP .45 → MP-153 → AK-74N → M4A1 → SR-25 → AS VAL → RPD → Golden TT).
    5. **Killstreak & Combo System** (8s multi-kill combos + automatic 3 / 5 / 8 killstreak rewards including Overdrive).
    6. **Roguelite Perks** (3-card `1 / 2 / 3` draft between waves or every 5 kills: Vampiric Headshots, Bottomless Mag, Glass Cannon, Juggernaut, Armor Siphon, Adrenaline Rush, Sharpshooter, Second Wind).
    7. **Reserve Ammo & Scavenger (`[2B. Reserve Ammo & Scavenger]` in `F12` — never refills the mag inside your gun so real reloads stay intact):**
       - **Reserve Mag Multiplier (`5x` default, adjustable `1–10`):** Every magazine carried counts as `Nx` full magazines (empty/partial spare mags auto-refill in your vest/pockets up to `N-1` times).
       - **Infinite Backup Ammo (Vest/Pockets)** (`false` default): Unlimited spare mag & loose stack refills in your vest/pockets.
       - **Enemy Held-Weapon Ammo Drops** (`true` default): Killed enemies drop a fresh stack of the exact ammo loaded in your held weapon into their pockets/rig.
       - **Walk-Over Ammo Scavenge** (`false` default): Walking within `2.5m` of an enemy you killed scavenges `+1` reserve mag refill.
    - **Optional Section 3 Combat Juice (`F12`, ALL OFF by default):** Hitmarkers (crosshair X + audio tick/ding), Floating Damage Numbers, Killfeed, Passive HP Regen (5s out of combat), No Weapon Jams, and Kill Ammo & Med Refill.
  - **Fontaine Stance Overhaul (Desktop only):** Disabled `Enable Idle Arm Stamina Drain` so holding a weapon normally (non-ADS) does not drain arm stamina.
  - **2018 Tarkov Atmosphere & Dynamic Weather Stack:**
    - **Forecaster (`v1.2.0`):** Dynamic mid-raid weather fronts (clear → overcast → rain → thunderstorms → 4 fog tiers) driven by a shared server weather seed, with pre-raid weather radar *(disabled by default on VR along with DynamicMaps's HUD mini-map — both re-enableable anytime in `F12`)*, lightning illuminating `CloudSix` clouds, and distance-delayed thunder.
    - **Return Of Thunderstorms (`v1.2.4`):** Restores 2018 heavy wind & tree/foliage sway (Hurricane effects enabled), night flickering street/building lights during lightning, and smooth doorway rain muffling (toned-down rain volume by default; debris & extra visor droplets disabled on VR).
    - **FogSix (`v1.0.2`, client-only):** Real volumetric valley fog & tree godrays driven by Forecaster (`High` + `Ground Mist` + `Sun Shadows` on Desktop; lightweight `Low` Froxel Resolution, `Max Lights = 8`, `Sun Shadows = Off` on VR).
    - **AOSix (`v2.0.2`, Desktop only):** Ground-truth XeGTAO shading (excluded on VR to keep VR GPU frame times light alongside SPT-VR's native AO).
    - **Windstille (`v1.1.0`, [src/Windstille/Windstille.cs](src/Windstille/Windstille.cs)):** Keeps Tarkov's ambient wind audio completely silent during Sunny, Clear, Overcast, Fog, and Light Rain weather, smoothly fading wind audio in only during Heavy Rain (`>= 0.55`) or Thunderstorms (adjustable in F12).

---

## Prerequisites

- **Base SPT 4.1.7** installed in your target folder(s) (`SPT-PC` and/or `SPT-VR`) with a legitimate EFT `0.16.9.5` copy.
- **[7-Zip](https://www.7-zip.org/)** installed at `C:\Program Files\7-Zip\7z.exe` (or pass `-SevenZipPath`).
- **Dedicated Host (if using Fika-Headless):** [.NET 10 Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) (for `FikaHeadlessManager.exe`), Administrator PowerShell, and ~85 GB free disk space (for both `FIKA-PC` + `FIKA-VR` with shared `EscapeFromTarkov_Data`).
- All 42 mod archives listed in [`manifest.json`](manifest.json) placed in a single archives folder (e.g., `C:\SPT-Archives`).

---

## Quick Start

### One-Click Easy Installer (Recommended)
- **1-Line Web Installer (PowerShell):**
  ```powershell
  irm https://raw.githubusercontent.com/MrMcClean1/spt-fika-pack-installer/main/scripts/Web-Install.ps1 | iex
  ```
- **Double-Click Installer:** Download/clone this repo and double-click **[`Install-SPT-4.1.7.bat`](Install-SPT-4.1.7.bat)** to pick Desktop, VR (`SPT-VR 2.0.1`), Both, Dedicated Fika-Headless Server, or Re-Apply Configs.

> Looking for **SPT 5.0.0 (EFT 1.3.5.1)**? See **[spt-5-fika-pack-installer](https://github.com/MrMcClean1/spt-5-fika-pack-installer)** (SPT-PC 5.0) and **[spt-5-arcade-pack-installer](https://github.com/MrMcClean1/spt-5-arcade-pack-installer)** (SPT-Arcade 5.0).

### 1. Install Client Packs (Main Gaming PC — CLI)

Install **both** Desktop and VR packs + apply curated configs:

```powershell
.\scripts\Install-SPT-Pack.ps1 `
    -ArchivesPath "C:\SPT-Archives" `
    -Target Both `
    -DesktopPath "C:\SPT-PC" `
    -VRPath "C:\SPT-VR"
```

Or install only one pack (`-Target Desktop` or `-Target VR`), or preview with `-WhatIf`.

### 2. Build Dedicated FIKA + Fika-Headless Server (Dedicated Host PC)

Run from an **Administrator** PowerShell prompt on your dedicated host PC (pointing at your already-installed client folders over SMB or local drive):

```powershell
.\scripts\Setup-Fika-Headless-Server.ps1 `
    -SourceDesktopPath "\\CLIENT-PC\SPT-PC" `
    -SourceVRPath "\\CLIENT-PC\SPT-VR" `
    -InstallDriveRoot "D:" `
    -ServerIP "192.0.2.10" `
    -StartDesktopAfter
```

This creates:
- `C:\FIKA-Shared\EscapeFromTarkov_Data` (shared via junction)
- `C:\FIKA-Shared\Stop-All-FIKA.bat`
- `C:\FIKA-PC\Start-FIKA-PC.bat`
- `C:\FIKA-VR\Start-FIKA-VR.bat`

> **Important:** Run **one** server at a time (`FIKA-PC` or `FIKA-VR`) since both share port `6969` / UDP `25565`. Both `Start-*.bat` scripts automatically stop the other instance first.

### 3. Re-Apply Configs Anytime

After updating any mod, re-sync all curated LootingBots, QuestingBots, and Lots of Loot Redux configs across all client and server installs:

```powershell
.\scripts\Apply-Pack-Configs.ps1 -Targets "C:\SPT-PC","C:\SPT-VR","\\192.0.2.10\D\FIKA-PC","\\192.0.2.10\D\FIKA-VR"
```

### 4. Connect from SPT Launcher

1. Open `SPT_Runtime\SPT.Launcher.exe` in `SPT-PC` (or `SPT-VR`).
2. Go to **Settings → URL** and enter `https://<SERVER-IP>:6969` (e.g., `https://192.0.2.10:6969`).
3. Create/select your profile, launch Tarkov, and select the headless host when starting a raid (or press `F12` → `Fika.Core` → enable **Auto Use Headless**).

---

## Mod List Overview (63 Archives)

- **Shared Across Desktop & VR (51 mods):** Fika Core & Server, WTT CommonLib / Armory / ContentBackport / HeadVoiceSelector / PackNStrap, Fontaine Realism Common Lib, Fontaine Plates Overhaul, Backdoor Bandit (+ Fika Sync Addon + Semi-Pleb Any Gun Addon), PackTweaks (`v1.7.0`), RemoveFrostbiteOverlay, QuietLevelUp (`v1.0.0`), HideoutInitFix (`v1.0.0`), BigBrain, Waypoints, QuestingBots (+ QuestingBots Fika Sync), LootingBots, APBS, Bosses Have Lega Medals, Ref Friendly Quests, Lots of Loot Redux, Increase Climb Height, Less Restricting Headwear, All The Clothes, AmmoStats, MergeConsumables, Amands Graphics, CloudSix, HollywoodFX *(HollywoodGraphics removed — auto-disabled by AmandsGraphics)*, **Forecaster (`v1.2.0`)**, **Return Of Thunderstorms (`v1.2.4`)**, **FogSix (`v1.0.2`, VR-light config on VR)**, **Windstille (`v1.1.0`)**, DynamicMaps, QuestTracker, QuickMoveToContainer, SearchOpenContainers, HandsAreNotBusy, TraderScrolling, FastSellInFlea, HiddenCaches, SPTVRAMCleaner, Skipper *(disabled by default in F12)*, **Tyfon's UI Fixes**, **DrakiaXYZ Task List Fixes**, **MoreCheckmarks**, **Show Me The Money**.
- **VR Only (1 mod):** `SPT-VR-2.0.0.zip` (+ `SPT-VR-FikaSync.dll` on both VR client and VR headless host).
- **Desktop Only — Excluded from VR (11 mods):**
  | Archive | Why Excluded from VR |
  |---|---|
  | `fontaine-fov-fix-v5.1.0.zip` | Breaks VR stereo camera / FOV |
  | `BRNVG-3.0.4-SPT4.1.zip` | Flat-screen NVG shader masks conflict with stereo VR |
  | `ClassicMovement113.zip` | Conflicts with SPT-VR locomotion controller |
  | `tarkin-ladders-v1.0.4.zip` | Flat-screen ladder camera/animation lock conflicts with VR |
  | `ContinuousHealing.zip` | Conflicts with SPT-VR 2.0 manual physical healing |
  | `HealingAutoCancel.7z` | Conflicts with SPT-VR 2.0 manual physical healing |
  | `ozen.ContinuousLoadAmmo-1.2.0.zip` | Conflicts with SPT-VR 2.0 manual physical reloading |
  | `SENZE-Bodycam-1.2.21.zip` | Flat-screen chest-mounted fisheye camera conflicts with stereo VR *(optional; off by default via F10/F12)* |
  | `fontaine-spt-stance-overhaul-v0.2.0.zip` | Flat-screen procedural gun stance/ADS overrides conflict with SPT-VR 6DOF hand tracking *(client only — never installed on headless)* |
  | `StanceOverhaulFika-v0.1.0.zip` | Kube's Fika sync relay for Desktop Stance Overhaul *(installed on Desktop client + Desktop headless host)* |
  | `AOSix-2.0.2.zip` | Excluded on VR for lighter GPU overhead *(SPT-VR 2.0 already provides native AO)* |

---

## Tuning & Customization

- **Loot Multiplier:** Edit `configs/lotsofloot.default.json` (`LooseLootMultiplier` / `StaticLootMultiplier`) and re-run `Apply-Pack-Configs.ps1`.
- **Bot Loot Value Caps:** Edit `configs/me.skwizzy.lootingbots.cfg` (`PMC/Scav: Max loot value threshold`) and re-run `Apply-Pack-Configs.ps1`.
- **16 GB RAM Headless Tip:** `fika.jsonc` sets `restartAfterAmountOfRaids = 1` so Tarkov's Unity memory is automatically freed between raids and restarted by `FikaHeadlessManager.exe`. Keep Windows Pagefile set to system-managed for large maps (Streets / Lighthouse).
