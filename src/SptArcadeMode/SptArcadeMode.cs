using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using SPT.Common.Http;
using UnityEngine;

namespace SptArcadeMode
{
    public enum ArcadeModePreset
    {
        WaveSurvival,
        TeamDeathmatch,
        FreeForAll,
        GunGame,
        FreePlay
    }

    public enum PerkId
    {
        VampiricHeadshots,
        BottomlessMag,
        GlassCannon,
        Juggernaut,
        ArmorSiphon,
        AdrenalineRush,
        Sharpshooter,
        SecondWind
    }

    internal readonly struct PerkDefinition
    {
        public readonly PerkId Id;
        public readonly string Name;
        public readonly string Description;

        public PerkDefinition(PerkId id, string name, string description)
        {
            Id = id;
            Name = name;
            Description = description;
        }
    }

    internal readonly struct GunTier
    {
        public readonly string Label;
        public readonly string WeaponTemplateId;
        public readonly string AmmoTemplateId;

        public GunTier(string label, string weaponTemplateId, string ammoTemplateId)
        {
            Label = label;
            WeaponTemplateId = weaponTemplateId;
            AmmoTemplateId = ammoTemplateId;
        }
    }

    internal sealed class FloatingDamageItem
    {
        public Vector3 WorldPos;
        public string Text;
        public Color Color;
        public float CreatedAt;
        public float Duration;
    }

    internal sealed class KillfeedItem
    {
        public string Text;
        public Color Color;
        public float CreatedAt;
    }

    internal sealed class LastHitInfo
    {
        public float Time;
        public EBodyPart BodyPart;
        public string WeaponName;
    }

    internal sealed class ScavengeDrop
    {
        public Vector3 Position;
        public string AmmoTemplateId;
        public float CreatedAt;
    }

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class SptArcadeModePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.mrmcclean.sptarcademode";
        public const string PluginName = "SPT Arcade Mode";
        public const string PluginVersion = "1.7.1";

        internal static SptArcadeModePlugin Instance;
        internal static ManualLogSource Log;

        private Harmony _harmony;

        // ============================================================
        // Section 1: General
        // ============================================================
        public ConfigEntry<bool> Enabled;
        public ConfigEntry<ArcadeModePreset> ModePreset;
        public ConfigEntry<bool> ShowTopLeftHud;
        public ConfigEntry<bool> ShowTopCenterHud;
        public ConfigEntry<KeyboardShortcut> ToggleHudKey;
        public ConfigEntry<float> HudScale;

        // ============================================================
        // Section 2: Arena Modes (All 5 enabled by default)
        // ============================================================
        public ConfigEntry<int> WaveBaseBots;
        public ConfigEntry<int> WaveBotsIncrement;
        public ConfigEntry<int> WaveMaxActiveBots;
        public ConfigEntry<float> WaveIntermissionSeconds;
        public ConfigEntry<int> WaveBossEveryNRounds;
        public ConfigEntry<bool> WaveIntermissionFullRestore;

        public ConfigEntry<int> GunGameKillsPerTier;

        public ConfigEntry<int> TdmScoreLimit;
        public ConfigEntry<int> TdmTeamSize;
        public ConfigEntry<float> TdmRespawnSeconds;
        public ConfigEntry<bool> TdmFriendlyFire;
        public ConfigEntry<bool> TdmShowAllyMarkers;

        public ConfigEntry<int> FfaScoreLimit;
        public ConfigEntry<int> FfaMaxBots;
        public ConfigEntry<float> FfaRespawnSeconds;
        public ConfigEntry<bool> InfiniteMatchLength;
        public ConfigEntry<KeyboardShortcut> CycleBackpackWeaponKey;

        // ============================================================
        // Section 2B: Reserve Ammo & Enemy Scavenger Drops
        // ============================================================
        public ConfigEntry<int> ReserveMagMultiplier;
        public ConfigEntry<bool> InfiniteBackupAmmo;
        public ConfigEntry<bool> EnemyHeldWeaponAmmoDrops;
        public ConfigEntry<bool> WalkOverAmmoScavenge;

        // ============================================================
        // Section 2C: Weapon Durability & Optional Round-Count Malfunctions
        // ============================================================
        public ConfigEntry<bool> InfiniteWeaponDurability;
        public ConfigEntry<bool> MalfunctionAfterRounds;
        public ConfigEntry<int> RoundsBeforeMalfunction;
        public ConfigEntry<float> MalfunctionChancePercent;

        public ConfigEntry<bool> EnableKillstreaks;
        public ConfigEntry<float> ComboWindowSeconds;

        public ConfigEntry<bool> EnableRoguelitePerks;
        public ConfigEntry<int> PerksEveryNKills;

        public ConfigEntry<bool> EnableArenaRespawn;
        public ConfigEntry<int> MaxRespawns;
        public ConfigEntry<float> RespawnDelaySeconds;

        // ============================================================
        // Section 3: Combat Juice (Optional - ALL OFF by default!)
        // ============================================================
        public ConfigEntry<bool> EnableHitmarkers;
        public ConfigEntry<bool> EnableDamageNumbers;
        public ConfigEntry<bool> EnableKillfeed;
        public ConfigEntry<bool> EnablePassiveHpRegen;
        public ConfigEntry<bool> EnableNoWeaponJams;
        public ConfigEntry<bool> EnableKillRefill;

        // ============================================================
        // Curated Data Tables
        // ============================================================
        private static readonly GunTier[] GunGameTiers =
        {
            new GunTier("Tier 1: PL-15 9x19",       "602a9740da11d6478d5a06dc", "56d59d3ad2720bdb418b4577"),
            new GunTier("Tier 2: MP9-N 9x19",       "5de7bd7bfd6b4e6e2276dc25", "64b7bbb74b75259c590fa897"),
            new GunTier("Tier 3: UMP .45",          "5fc3e272f8b6a877a729eac5", "5e81f423763d9f754677bf2e"),
            new GunTier("Tier 4: MP-153 12g",       "56dee2bdd2720bc8328b4567", "560d5e524bdc2d25448b4571"),
            new GunTier("Tier 5: AK-74N 5.45",      "5644bd2b4bdc2d3b4c8b4572", "56dff3afd2720bba668b4567"),
            new GunTier("Tier 6: M4A1 5.56",        "5447a9cd4bdc2dbd208b4567", "54527a984bdc2d4e668b4567"),
            new GunTier("Tier 7: SR-25 7.62x51",    "5df8ce05b11454561e39243b", "5e023e53d4353e3302577c4c"),
            new GunTier("Tier 8: AS VAL 9x39",      "57c44b372459772d2b39b8ce", "57a0dfb82459774d3078b56c"),
            new GunTier("Tier 9: RPD 7.62x39",      "6513ef33e06849f06c0957ca", "5656d7c34bdc2d9d198b4587"),
            new GunTier("Tier 10: Golden TT (FINALE)", "5b3b713c5acfc4330140bd8d", "5736026a245977644601dc61")
        };

        private static readonly WildSpawnType[] BossRotation =
        {
            WildSpawnType.bossTagilla,
            WildSpawnType.bossKilla,
            WildSpawnType.bossBully,
            WildSpawnType.bossGluhar,
            WildSpawnType.bossKnight
        };

        private static readonly PerkDefinition[] AllPerks =
        {
            new PerkDefinition(PerkId.VampiricHeadshots, "Vampiric Headshots", "Headshot kills heal +35 HP across limbs."),
            new PerkDefinition(PerkId.BottomlessMag,     "Bottomless Mag",     "Kills refill +50% active mag (+100% at x2)."),
            new PerkDefinition(PerkId.GlassCannon,       "Glass Cannon",       "+30% outgoing damage, +25% incoming damage."),
            new PerkDefinition(PerkId.Juggernaut,        "Juggernaut",         "-20% incoming damage per stack (max -60%)."),
            new PerkDefinition(PerkId.ArmorSiphon,       "Armor Siphon",       "Kills restore +25% equipped armor durability."),
            new PerkDefinition(PerkId.AdrenalineRush,    "Adrenaline Rush",    "Kills restore +50% stamina + 5s HP regen."),
            new PerkDefinition(PerkId.Sharpshooter,      "Sharpshooter",       "+40% headshot damage per stack."),
            new PerkDefinition(PerkId.SecondWind,        "Second Wind",        "+1 bonus Arena Respawn charge immediately.")
        };

        private static readonly EBodyPart[] HealableBodyParts =
        {
            EBodyPart.Head,
            EBodyPart.Chest,
            EBodyPart.Stomach,
            EBodyPart.LeftArm,
            EBodyPart.RightArm,
            EBodyPart.LeftLeg,
            EBodyPart.RightLeg
        };

        // ============================================================
        // Per-Raid Runtime State
        // ============================================================
        private bool _inRaid;
        private GameWorld _trackedWorld;
        private Vector3 _initialSpawnPos;
        private bool _hasInitialSpawn;
        private float _raidStartTime;

        // Wave Survival state
        private int _currentWave;
        private bool _waveSpawning;
        private bool _inIntermission;
        private float _intermissionEndTime;
        private float _waveStartedAt;
        private int _waveTargetSpawns;
        private bool _isBossWave;
        private int _lastObservedAliveBots;
        private float _nextWaveCheckTime;

        // Kills / Combo / Killstreaks
        private int _totalKills;
        private int _streakKills;
        private int _comboCount;
        private float _comboExpiresAt;
        private float _streakRegenUntil;
        private float _overdriveUntil;

        // Gun Game state
        private int _gunGameTier;
        private int _gunGameKillsInTier;
        private bool _gunGameWon;
        private bool _gunGameInitialized;

        // Roguelite Perks
        private readonly Dictionary<PerkId, int> _perkStacks = new Dictionary<PerkId, int>();
        private PerkDefinition[] _pendingPerkChoices;
        private int _nextPerkKillMilestone;

        // Arena Respawn (uses realtimeSinceStartup so shield always expires cleanly!)
        private int _respawnsUsed;
        private int _bonusRespawns;
        private float _respawnOverlayUntil;
        private float _invulnUntil;
        private float _lastRespawnAt;
        private float _pendingPostRespawnCleanAt;
        private float _pendingPostShieldCleanAt;
        private float _nextTimerExtendAt;

        // Live Client <-> Headless Mode Sync
        private float _nextHeadlessSyncAt;
        private bool _syncInFlight;
        private bool _applyingRemoteSync;

        // TDM (Team Deathmatch) state
        private int _tdmRound = 1;
        private int _tdmMyScore;
        private int _tdmEnemyScore;
        private int _tdmMyDeaths;
        private bool _tdmRoundOver;
        private float _tdmNextRoundAt;
        private float _tdmNextMaintTime;
        private float _tdmNextSpawnTime;
        private bool _tdmSpawning;
        private EPlayerSide _tdmFriendlySide = EPlayerSide.Usec;
        private bool _tdmSideLocked;
        private GUIStyle _scoreBlueStyle;
        private GUIStyle _scoreRedStyle;
        private GUIStyle _allyTagStyle;

        // FFA (Free For All) state
        private int _ffaRound = 1;
        private int _ffaKills;
        private int _ffaDeaths;
        private bool _ffaRoundOver;
        private float _ffaNextRoundAt;
        private float _ffaNextMaintTime;
        private float _ffaNextSpawnTime;
        private bool _ffaSpawning;

        // In-Place Reserve Ammo Multiplier (ZERO extra inventory slots used; NEVER increases mag/tube capacity!)
        private readonly Dictionary<string, int> _magRefillCharges = new Dictionary<string, int>(32);
        private readonly Dictionary<string, string> _magAmmoMemory = new Dictionary<string, string>(32);
        private readonly Dictionary<string, int> _ammoStackRefillCharges = new Dictionary<string, int>(32);
        private readonly Dictionary<string, int> _ammoStackBaseline = new Dictionary<string, int>(32);
        private readonly List<ScavengeDrop> _scavengeDrops = new List<ScavengeDrop>(32);
        private float _nextReserveAmmoCheck;
        private float _nextScavengeCheck;
        private string _ammoToastText = "";
        private float _ammoToastUntil;

        // Weapon Durability & Optional High-Round-Count Malfunction Tracker
        private string _trackedWeaponId;
        private int _trackedWeaponMagCount = -1;
        private int _roundsFiredSinceMalf;
        private float _nextDurabilityCheck;

        // Combat Juice (Optional)
        private float _lastDamagedTime;
        private float _nextRegenTick;
        private float _hitmarkerUntil;
        private Color _hitmarkerColor = Color.white;
        private bool _hitmarkerBig;
        private readonly List<FloatingDamageItem> _damageNumbers = new List<FloatingDamageItem>(32);
        private readonly List<KillfeedItem> _killfeed = new List<KillfeedItem>(12);
        private readonly Dictionary<int, LastHitInfo> _lastHitByLocal = new Dictionary<int, LastHitInfo>(64);

        // Banner overlay
        private string _bannerTitle = "";
        private string _bannerSub = "";
        private Color _bannerColor = Color.white;
        private float _bannerUntil;

        // Procedural Audio + GUI cache (never allocated in batch mode)
        private AudioClip _tickClip;
        private AudioClip _headshotClip;
        private AudioSource _audioSource;
        private Texture2D _solidTex;
        private GUIStyle _hudBoxStyle;
        private GUIStyle _hudTitleStyle;
        private GUIStyle _hudTextStyle;
        private GUIStyle _bannerTitleStyle;
        private GUIStyle _bannerSubStyle;
        private GUIStyle _dmgStyle;
        private GUIStyle _killfeedStyle;
        private GUIStyle _cardTitleStyle;
        private GUIStyle _cardDescStyle;
        private bool _stylesReady;

        // Reflection cache for Stamina & BodyPartHealth
        private static FieldInfo _staminaField;
        private static FieldInfo _handsStaminaField;
        private static FieldInfo _staminaCurrentField;
        private static PropertyInfo _staminaTotalCapProp;
        private static MethodInfo _getBodyPartHealthMethod;
        private static bool _reflectionInitDone;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            BindConfigs();
            InitReflection();
            ApplyPatches();

            Log.LogInfo($"[{PluginName} v{PluginVersion}] Loaded (Mode={ModePreset.Value}, BatchMode={Application.isBatchMode}).");
        }

        private void OnDestroy()
        {
            try { _harmony?.UnpatchSelf(); } catch { }
        }

        private void BindConfigs()
        {
            const string s1 = "1. General";
            Enabled = Config.Bind(s1, "Enabled", true, "Master toggle for SPT Arcade Mode.");
            ModePreset = Config.Bind(s1, "Mode Preset", ArcadeModePreset.TeamDeathmatch,
                "TeamDeathmatch = 5v5 USEC vs BEAR | FreeForAll = everyone vs everyone | WaveSurvival = escalating waves + bosses | GunGame = 10-weapon ladder | FreePlay = killstreaks, perks & respawns.");
            ShowTopLeftHud = Config.Bind(s1, "Show Top-Left HUD", true, "Display the top-left Arcade status box (Wave/TDM/FFA info, Kills, Streak, Respawns, Backup Ammo, Perks).");
            ShowTopCenterHud = Config.Bind(s1, "Show Top-Center HUD", true, "Display the top-center TDM/FFA scoreboard and center event banners.");
            ToggleHudKey = Config.Bind(s1, "Toggle All HUD Key", KeyboardShortcut.Empty, "Optional hotkey to toggle both Top-Left and Top-Center Arcade HUDs on/off live in raid.");
            HudScale = Config.Bind(s1, "HUD Scale", 1.0f, new ConfigDescription("Scale multiplier for Arcade HUD elements.", new AcceptableValueRange<float>(0.75f, 1.5f)));

            const string s2 = "2. Arena Modes";
            WaveBaseBots = Config.Bind(s2, "Wave 1 Bot Count", 4, new ConfigDescription("Number of enemies spawned on Wave 1.", new AcceptableValueRange<int>(2, 12)));
            WaveBotsIncrement = Config.Bind(s2, "Bots Added Per Wave", 2, new ConfigDescription("Extra enemies added each wave.", new AcceptableValueRange<int>(1, 6)));
            WaveMaxActiveBots = Config.Bind(s2, "Max Active Bots Cap", 12, new ConfigDescription("Hard cap on simultaneous bots per wave to keep CPU usage smooth.", new AcceptableValueRange<int>(4, 24)));
            WaveIntermissionSeconds = Config.Bind(s2, "Wave Intermission Seconds", 15f, new ConfigDescription("Seconds between waves for healing, armor repair, mag top-off, and perk selection.", new AcceptableValueRange<float>(5f, 45f)));
            WaveBossEveryNRounds = Config.Bind(s2, "Boss Wave Interval", 5, new ConfigDescription("Spawn a Tarkov Boss squad every N waves (0 = disabled).", new AcceptableValueRange<int>(0, 10)));
            WaveIntermissionFullRestore = Config.Bind(s2, "Intermission Full Restore", true, "Automatically restore full HP, repair armor, and refill active magazine between waves.");

            GunGameKillsPerTier = Config.Bind(s2, "Gun Game Kills Per Tier", 2, new ConfigDescription("Kills needed to advance to the next weapon tier in Gun Game mode.", new AcceptableValueRange<int>(1, 5)));

            TdmScoreLimit = Config.Bind(s2, "TDM Score Limit", 35, new ConfigDescription("Team kills needed to win a TDM round (0 = infinite).", new AcceptableValueRange<int>(0, 200)));
            TdmTeamSize = Config.Bind(s2, "TDM Friendly AI Count", 4, new ConfigDescription("Friendly AI teammates spawned alongside you (4 = 5v5 total: 4 allies + you vs 5 enemies).", new AcceptableValueRange<int>(1, 6)));
            TdmRespawnSeconds = Config.Bind(s2, "TDM Respawn Countdown Seconds", 3f, new ConfigDescription("Fast respawn timer in TDM mode (unlimited respawns).", new AcceptableValueRange<float>(1f, 10f)));
            TdmFriendlyFire = Config.Bind(s2, "TDM Friendly Fire", false, "Allow damage between teammates in TDM (false = no accidental teamkills).");
            TdmShowAllyMarkers = Config.Bind(s2, "TDM Show Ally Markers", true, "Display blue [ALLY] markers above friendly TDM teammates.");

            FfaScoreLimit = Config.Bind(s2, "FFA Score Limit", 25, new ConfigDescription("Kills needed to win a Free For All round (0 = infinite).", new AcceptableValueRange<int>(0, 200)));
            FfaMaxBots = Config.Bind(s2, "FFA Max Active Bots", 9, new ConfigDescription("Simultaneous hostile PMCs maintained in Free For All.", new AcceptableValueRange<int>(4, 16)));
            FfaRespawnSeconds = Config.Bind(s2, "FFA Respawn Countdown Seconds", 3f, new ConfigDescription("Fast respawn timer in Free For All (unlimited respawns).", new AcceptableValueRange<float>(1f, 10f)));
            InfiniteMatchLength = Config.Bind(s2, "Infinite Match Length (TDM / FFA)", false, "Play TDM or FFA endlessly with no score cap and an extended 12-hour raid timer until you choose to leave.");
            CycleBackpackWeaponKey = Config.Bind(s2, "Swap Backpack Primary Key", new KeyboardShortcut(KeyCode.F5), "Press in-raid to hot-swap your active primary weapon with the next primary weapon in your Backpack (carry 4+ primaries alongside your 3 body slots!).");

            const string s2b = "2B. Reserve Ammo & Scavenger";
            ReserveMagMultiplier = Config.Bind(s2b, "Reserve Ammo Multiplier (In-Place)", 5, new ConfigDescription("Multiplies your existing carried magazines & loose shotgun shell/round stacks in-place (e.g. 5 = each carried mag/stack refills in-place 4x; 1 = off). Uses ZERO extra inventory slots and NEVER increases mag capacity or refills the gun directly.", new AcceptableValueRange<int>(1, 10)));
            InfiniteBackupAmmo = Config.Bind(s2b, "Infinite Backup Ammo (Vest/Pockets - In-Place)", false, "Existing spare magazines & loose shell/round stacks in your vest/pockets refill infinitely in-place using ZERO extra inventory slots. Never increases mag capacity or skips real reloads.");
            EnemyHeldWeaponAmmoDrops = Config.Bind(s2b, "Enemy Held-Weapon Ammo Drops", true, "Killed enemies always drop a fresh stack of the exact ammo loaded in your currently held weapon into their pockets/rig.");
            WalkOverAmmoScavenge = Config.Bind(s2b, "Walk-Over Ammo Scavenge", false, "Optional: Walking within 2.5m of an enemy you killed automatically scavenges +1 extra full magazine into your rig/queue.");

            const string s2c = "2C. Weapon Durability & Malfunctions";
            InfiniteWeaponDurability = Config.Bind(s2c, "Infinite Weapon Durability", true, "Keeps your held weapon at 100% durability forever (enabled by default; disable for vanilla wear).");
            MalfunctionAfterRounds = Config.Bind(s2c, "Malfunctions After Many Rounds (With Infinite Durability)", false, "Optional: Keep 100% infinite weapon durability, but occasionally trigger realistic clearable jams once you fire past the round threshold.");
            RoundsBeforeMalfunction = Config.Bind(s2c, "Rounds Before Malfunction Check", 120, new ConfigDescription("Rounds fired before each shot starts rolling for a clearable jam (when Malfunctions After Many Rounds is enabled).", new AcceptableValueRange<int>(20, 500)));
            MalfunctionChancePercent = Config.Bind(s2c, "Malfunction Chance After Threshold (%)", 2.5f, new ConfigDescription("Percent chance per shot to jam once past the round threshold.", new AcceptableValueRange<float>(0.5f, 15f)));

            // Auto-sync client F12 changes to Server -> Headless so both sides always run the same mode!
            if (!Application.isBatchMode)
            {
                EventHandler push = (_, __) => PushSettingsToServer();
                ModePreset.SettingChanged += push;
                TdmFriendlyFire.SettingChanged += push;
                TdmTeamSize.SettingChanged += push;
                FfaMaxBots.SettingChanged += push;
                InfiniteMatchLength.SettingChanged += push;
                WaveBaseBots.SettingChanged += push;
                WaveMaxActiveBots.SettingChanged += push;
            }

            EnableKillstreaks = Config.Bind(s2, "Enable Killstreaks & Combos", true, "Enable 8s multi-kill combos and automatic 3 / 5 / 8 killstreak rewards.");
            ComboWindowSeconds = Config.Bind(s2, "Combo Window Seconds", 8f, new ConfigDescription("Seconds allowed between kills to chain multi-kill combos.", new AcceptableValueRange<float>(3f, 20f)));

            EnableRoguelitePerks = Config.Bind(s2, "Enable Roguelite Perks", true, "Offer 3 stackable perks (press 1 / 2 / 3) between waves or every N kills.");
            PerksEveryNKills = Config.Bind(s2, "Perk Draft Kill Interval", 5, new ConfigDescription("In Gun Game / Free Play, offer a perk draft every N kills.", new AcceptableValueRange<int>(2, 15)));

            EnableArenaRespawn = Config.Bind(s2, "Enable Arena Respawn", true, "Intercept death and respawn after a short countdown with invulnerability and full health.");
            MaxRespawns = Config.Bind(s2, "Max Respawns Per Raid", 3, new ConfigDescription("Maximum respawns per raid (0 = unlimited).", new AcceptableValueRange<int>(0, 99)));
            RespawnDelaySeconds = Config.Bind(s2, "Respawn Countdown Seconds", 5f, new ConfigDescription("Respawn countdown duration (invulnerable during countdown + 3s after).", new AcceptableValueRange<float>(2f, 15f)));

            const string s3 = "3. Combat Juice (Optional - Off by Default)";
            EnableHitmarkers = Config.Bind(s3, "Enable Hitmarkers", false, "Optional: Flash crosshair X hitmarker (white body, red headshot, cyan armor) + audio tick.");
            EnableDamageNumbers = Config.Bind(s3, "Enable Floating Damage Numbers", false, "Optional: Display floating damage numbers above hit locations.");
            EnableKillfeed = Config.Bind(s3, "Enable Killfeed", false, "Optional: Display top-right fading killfeed when you eliminate enemies.");
            EnablePassiveHpRegen = Config.Bind(s3, "Enable Passive HP Regen", false, "Optional: Slowly regenerate health after 5 seconds without taking damage.");
            EnableNoWeaponJams = Config.Bind(s3, "Enable No Weapon Jams", false, "Optional: Prevent weapon malfunctions and jams completely.");
            EnableKillRefill = Config.Bind(s3, "Enable Kill Ammo & Med Refill", false, "Optional: Automatically refill current magazine, stop bleeds, and heal +25 HP on every kill.");
        }

        private static void InitReflection()
        {
            if (_reflectionInitDone) return;
            _reflectionInitDone = true;

            try
            {
                var physField = AccessTools.Field(typeof(Player), "Physical");
                if (physField != null)
                {
                    _staminaField = AccessTools.Field(physField.FieldType, "Stamina");
                    _handsStaminaField = AccessTools.Field(physField.FieldType, "HandsStamina");
                    if (_staminaField != null)
                    {
                        _staminaCurrentField = AccessTools.Field(_staminaField.FieldType, "Current");
                        _staminaTotalCapProp = AccessTools.Property(_staminaField.FieldType, "TotalCapacity");
                    }
                }
                _getBodyPartHealthMethod = AccessTools.Method(typeof(ActiveHealthController), "GetBodyPartHealth", new[] { typeof(EBodyPart), typeof(bool) });
            }
            catch (Exception ex)
            {
                Log?.LogWarning($"[{PluginName}] Reflection init warning: {ex.Message}");
            }
        }

        private void ApplyPatches()
        {
            _harmony = new Harmony(PluginGuid);

            try
            {
                var applyDmg = AccessTools.Method(
                    typeof(Player),
                    "ApplyDamageInfo",
                    new[] { typeof(DamageInfo), typeof(EBodyPart), typeof(EBodyPartColliderType), typeof(float) });
                if (applyDmg != null)
                {
                    _harmony.Patch(
                        applyDmg,
                        prefix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(ApplyDamageInfo_Prefix)),
                        postfix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(ApplyDamageInfo_Postfix)));
                }
                else
                {
                    Log.LogError($"[{PluginName}] Could not find Player.ApplyDamageInfo!");
                }

                var onDead = AccessTools.Method(typeof(Player), "OnDead", new[] { typeof(EDamageType) });
                if (onDead != null)
                {
                    _harmony.Patch(onDead, postfix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(OnDead_Postfix)));
                }
                else
                {
                    Log.LogError($"[{PluginName}] Could not find Player.OnDead!");
                }

                var ahcApplyDmg = AccessTools.Method(typeof(ActiveHealthController), "ApplyDamage", new[] { typeof(EBodyPart), typeof(float), typeof(DamageInfo) });
                if (ahcApplyDmg != null)
                {
                    _harmony.Patch(ahcApplyDmg, prefix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(ActiveHealthController_ApplyDamage_Prefix)));
                }

                var ahcKill = AccessTools.Method(typeof(ActiveHealthController), "Kill", new[] { typeof(EDamageType) });
                if (ahcKill != null)
                {
                    _harmony.Patch(ahcKill, prefix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(ActiveHealthController_Kill_Prefix)));
                }
                else
                {
                    Log.LogError($"[{PluginName}] Could not find ActiveHealthController.Kill!");
                }

                // Block fractures/bleeds/pain side effects during respawn & teleport shield so broken legs NEVER persist!
                var ahcSideEff = AccessTools.Method(typeof(ActiveHealthController), "TryApplySideEffects");
                if (ahcSideEff != null)
                {
                    _harmony.Patch(ahcSideEff, prefix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(ActiveHealthController_TryApplySideEffects_Prefix)));
                }

                var allowMalf = AccessTools.PropertyGetter(typeof(Weapon), "AllowMalfunction");
                if (allowMalf != null)
                {
                    _harmony.Patch(allowMalf, postfix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(Weapon_AllowMalfunction_Postfix)));
                }

                // TDM friendly-team protection hooks on BotsGroup
                var bgAddEnemy = AccessTools.Method(typeof(BotsGroup), "AddEnemy", new[] { typeof(IPlayer), typeof(EBotEnemyCause) });
                if (bgAddEnemy != null)
                {
                    _harmony.Patch(bgAddEnemy, prefix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(BotsGroup_AddEnemy_Prefix)));
                }
                var bgCheckAdd = AccessTools.Method(typeof(BotsGroup), "CheckAndAddEnemy", new[] { typeof(IPlayer), typeof(bool) });
                if (bgCheckAdd != null)
                {
                    _harmony.Patch(bgCheckAdd, prefix: new HarmonyMethod(typeof(SptArcadeModePlugin), nameof(BotsGroup_CheckAndAddEnemy_Prefix)));
                }

                Log.LogInfo($"[{PluginName}] All Harmony patches applied cleanly.");
            }
            catch (Exception ex)
            {
                Log.LogError($"[{PluginName}] Harmony patching error: {ex}");
            }
        }

        // ============================================================
        // Unity Lifecycle Loop
        // ============================================================
        private void Update()
        {
            if (!Enabled.Value) return;

            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (gw == null)
            {
                if (_inRaid) ResetRaidState();
                return;
            }

            if (!_inRaid || _trackedWorld != gw)
            {
                StartRaidState(gw);
            }

            var localPlayer = gw.MainPlayer;
            if (localPlayer != null && !_hasInitialSpawn)
            {
                _initialSpawnPos = localPlayer.Position;
                _hasInitialSpawn = true;
            }

            // Initialize Gun Game Tier 0 once player is ready in raid
            if (ModePreset.Value == ArcadeModePreset.GunGame && !_gunGameInitialized && localPlayer != null && Time.time - _raidStartTime > 3f)
            {
                _gunGameInitialized = true;
                EquipGunGameTier(localPlayer, 0);
            }

            // Headless continuously syncs client's chosen F12 mode & settings from SPT.Server!
            if (Application.isBatchMode && Time.realtimeSinceStartup >= _nextHeadlessSyncAt)
            {
                _nextHeadlessSyncAt = Time.realtimeSinceStartup + 3.0f;
                PollSettingsFromServer();
            }

            // Infinite Match Length: keep raid escape timer extended to 12 hours in TDM / FFA
            if (IsInfiniteMatchActive() && Time.realtimeSinceStartup >= _nextTimerExtendAt)
            {
                _nextTimerExtendAt = Time.realtimeSinceStartup + 30f;
                ExtendRaidTimerForInfiniteMatch();
            }

            // Wave Survival / TDM / FFA controllers (run on solo, Fika host, AND Fika headless!)
            if (ModePreset.Value == ArcadeModePreset.WaveSurvival)
            {
                TickWaveSurvival(gw, localPlayer);
            }
            else if (ModePreset.Value == ArcadeModePreset.TeamDeathmatch)
            {
                TickTeamDeathmatch(gw, localPlayer);
            }
            else if (ModePreset.Value == ArcadeModePreset.FreeForAll)
            {
                TickFreeForAll(gw, localPlayer);
            }

            // Client-only features (skip cleanly on headless batchmode)
            if (!Application.isBatchMode && localPlayer != null)
            {
                // F8 emergency hotkey to clear respawn shield early if desired
                if (Input.GetKeyDown(KeyCode.F8) && Time.realtimeSinceStartup < _invulnUntil)
                {
                    _invulnUntil = 0f;
                    _respawnOverlayUntil = 0f;
                    ShowAmmoToast("RESPAWN SHIELD CLEARED (F8)");
                }
                // Optional hotkey to toggle both Top-Left and Top-Center Arcade HUDs live in raid
                if (ToggleHudKey != null && ToggleHudKey.Value.MainKey != KeyCode.None && ToggleHudKey.Value.IsDown())
                {
                    bool next = !(ShowTopLeftHud.Value || ShowTopCenterHud.Value);
                    ShowTopLeftHud.Value = next;
                    ShowTopCenterHud.Value = next;
                }
                // Delayed post-respawn sweep clears any same-frame fracture/pain/bleed queued right before lethal hit or teleport
                if (_pendingPostRespawnCleanAt > 0f && Time.realtimeSinceStartup >= _pendingPostRespawnCleanAt)
                {
                    _pendingPostRespawnCleanAt = 0f;
                    ClearAllHealthAndVisualEffects(localPlayer);
                }
                // Secondary sweep right after respawn teleport settles (catches delayed landing/fracture ticks cleanly)
                if (_pendingPostShieldCleanAt > 0f && Time.realtimeSinceStartup >= _pendingPostShieldCleanAt)
                {
                    _pendingPostShieldCleanAt = 0f;
                    ClearAllHealthAndVisualEffects(localPlayer);
                }
                // F5 (configurable) hot-swap active primary with extra primary in Backpack
                if (CycleBackpackWeaponKey != null && CycleBackpackWeaponKey.Value.MainKey != KeyCode.None && CycleBackpackWeaponKey.Value.IsDown())
                {
                    TrySwapBackpackPrimary(localPlayer);
                }
                TickPerkHotkeys(localPlayer);
                TickHealthRegen(localPlayer);
                TickWeaponDurabilityAndMalfunctions(localPlayer);
                TickReserveAmmo(localPlayer);
                TickWalkOverScavenge(localPlayer);
                PruneVisualQueues();
            }
        }

        private void StartRaidState(GameWorld gw)
        {
            ResetRaidState();
            _inRaid = true;
            _trackedWorld = gw;
            _raidStartTime = Time.time;
            _nextPerkKillMilestone = Math.Max(1, PerksEveryNKills.Value);
            _nextWaveCheckTime = Time.time + 6f;

            if (!Application.isBatchMode)
            {
                PushSettingsToServer();
            }
            else
            {
                PollSettingsFromServer();
            }

            if (ModePreset.Value == ArcadeModePreset.WaveSurvival)
            {
                _inIntermission = true;
                _intermissionEndTime = Time.time + 8f;
                ShowBanner("WAVE SURVIVAL", "Wave 1 incoming in 8s...", new Color(1f, 0.75f, 0.2f));
            }
            else if (ModePreset.Value == ArcadeModePreset.TeamDeathmatch)
            {
                _tdmRound = 1;
                _tdmMyScore = 0;
                _tdmEnemyScore = 0;
                _tdmMyDeaths = 0;
                _tdmRoundOver = false;
                _tdmNextMaintTime = Time.time + 2f;
                _tdmNextSpawnTime = Time.time + 5f;
                string goalTxt = IsInfiniteMatchActive() ? "Infinite Arena Lobby! Play as long as you want." : $"First team to {TdmScoreLimit.Value} kills wins! Unlimited fast respawns.";
                ShowBanner("TEAM DEATHMATCH - ROUND 1", goalTxt, new Color(0.25f, 0.8f, 1f));
            }
            else if (ModePreset.Value == ArcadeModePreset.FreeForAll)
            {
                _ffaRound = 1;
                _ffaKills = 0;
                _ffaDeaths = 0;
                _ffaRoundOver = false;
                _ffaNextMaintTime = Time.time + 2f;
                _ffaNextSpawnTime = Time.time + 5f;
                string goalTxt = IsInfiniteMatchActive() ? "Infinite FFA Lobby! Everyone vs everyone — no score or time limit." : $"Everyone vs everyone! First to {FfaScoreLimit.Value} kills wins.";
                ShowBanner("FREE FOR ALL - ROUND 1", goalTxt, new Color(1f, 0.55f, 0.15f));
            }
            else if (ModePreset.Value == ArcadeModePreset.GunGame)
            {
                ShowBanner("GUN GAME", $"Advance every {GunGameKillsPerTier.Value} kills through 10 weapons!", new Color(0.3f, 0.9f, 1f));
            }

            Log.LogInfo($"[{PluginName}] Raid started (Mode={ModePreset.Value}, BatchMode={Application.isBatchMode}).");
        }

        private void ResetRaidState()
        {
            _inRaid = false;
            _trackedWorld = null;
            _hasInitialSpawn = false;
            _currentWave = 0;
            _waveSpawning = false;
            _inIntermission = false;
            _intermissionEndTime = 0f;
            _waveStartedAt = 0f;
            _waveTargetSpawns = 0;
            _isBossWave = false;
            _lastObservedAliveBots = 0;

            _totalKills = 0;
            _streakKills = 0;
            _comboCount = 0;
            _comboExpiresAt = 0f;
            _streakRegenUntil = 0f;
            _overdriveUntil = 0f;

            _gunGameTier = 0;
            _gunGameKillsInTier = 0;
            _gunGameWon = false;
            _gunGameInitialized = false;

            _perkStacks.Clear();
            _pendingPerkChoices = null;

            _respawnsUsed = 0;
            _bonusRespawns = 0;
            _respawnOverlayUntil = 0f;
            _invulnUntil = 0f;
            _lastRespawnAt = -10f;
            _pendingPostRespawnCleanAt = 0f;
            _pendingPostShieldCleanAt = 0f;
            _nextTimerExtendAt = 0f;

            _tdmRound = 1;
            _tdmMyScore = 0;
            _tdmEnemyScore = 0;
            _tdmMyDeaths = 0;
            _tdmRoundOver = false;
            _tdmNextRoundAt = 0f;
            _tdmSpawning = false;
            _tdmSideLocked = false;
            _tdmFriendlySide = EPlayerSide.Usec;

            _ffaRound = 1;
            _ffaKills = 0;
            _ffaDeaths = 0;
            _ffaRoundOver = false;
            _ffaNextRoundAt = 0f;
            _ffaSpawning = false;

            _magRefillCharges.Clear();
            _magAmmoMemory.Clear();
            _ammoStackRefillCharges.Clear();
            _ammoStackBaseline.Clear();
            _scavengeDrops.Clear();
            _ammoToastUntil = 0f;
            _trackedWeaponId = null;
            _trackedWeaponMagCount = -1;
            _roundsFiredSinceMalf = 0;

            _lastDamagedTime = 0f;
            _hitmarkerUntil = 0f;
            _damageNumbers.Clear();
            _killfeed.Clear();
            _lastHitByLocal.Clear();
            _bannerUntil = 0f;
        }

        // ============================================================
        // Wave Survival System (Host / Solo / Fika Headless + Client HUD)
        // ============================================================
        private void TickWaveSurvival(GameWorld gw, Player localPlayer)
        {
            if (Time.time < _nextWaveCheckTime) return;
            _nextWaveCheckTime = Time.time + 0.5f;

            var botSpawner = GetBotSpawner();
            int aliveAi = CountAliveAi(gw, botSpawner);

            if (botSpawner != null)
            {
                // Host / Solo / Fika Headless authoritative wave loop
                if (_inIntermission)
                {
                    if (Time.time >= _intermissionEndTime && !_waveSpawning)
                    {
                        _inIntermission = false;
                        _currentWave++;
                        StartWaveSpawn(botSpawner, _currentWave);
                    }
                }
                else if (!_waveSpawning && _currentWave > 0)
                {
                    // Allow 10s grace after wave start for async spawns to materialize
                    if (Time.time - _waveStartedAt > 10f && aliveAi <= 0)
                    {
                        OnWaveCleared(localPlayer);
                    }
                }
            }
            else if (localPlayer != null)
            {
                // Fika Client connected to Headless: track enemy wave transitions for client HUD, restores & perks
                if (_inIntermission && Time.time >= _intermissionEndTime)
                {
                    _inIntermission = false;
                    _currentWave++;
                    _waveStartedAt = Time.time;
                    _isBossWave = WaveBossEveryNRounds.Value > 0 && (_currentWave % WaveBossEveryNRounds.Value == 0);
                    ShowBanner(
                        _isBossWave ? $"WAVE {_currentWave} - BOSS ROUND!" : $"WAVE {_currentWave}",
                        _isBossWave ? "Eliminate the Boss Squad!" : "Fight!",
                        _isBossWave ? new Color(1f, 0.25f, 0.25f) : new Color(1f, 0.78f, 0.2f));
                }
                else if (!_inIntermission && _currentWave > 0 && Time.time - _waveStartedAt > 15f)
                {
                    if (_lastObservedAliveBots > 0 && aliveAi == 0)
                    {
                        OnWaveCleared(localPlayer);
                    }
                }
                _lastObservedAliveBots = aliveAi;
            }
        }

        private void StartWaveSpawn(BotSpawner spawner, int waveNumber)
        {
            _waveSpawning = true;
            _waveStartedAt = Time.time;

            int bossInterval = WaveBossEveryNRounds.Value;
            _isBossWave = bossInterval > 0 && (waveNumber % bossInterval == 0);

            int desired = Math.Min(
                WaveMaxActiveBots.Value,
                WaveBaseBots.Value + (waveNumber - 1) * WaveBotsIncrement.Value);
            _waveTargetSpawns = desired;

            // Ensure BotSpawner MaxBots cap can accommodate our wave
            try
            {
                if (spawner.MaxBots < WaveMaxActiveBots.Value)
                {
                    var backing = AccessTools.Field(typeof(BotSpawner), "<MaxBots>k__BackingField");
                    backing?.SetValue(spawner, WaveMaxActiveBots.Value);
                }
            }
            catch { }

            if (_isBossWave)
            {
                ShowBanner($"WAVE {waveNumber} - BOSS ROUND!", "High-value Tarkov Boss deployed!", new Color(1f, 0.25f, 0.25f));
            }
            else
            {
                ShowBanner($"WAVE {waveNumber}", $"{desired} hostiles inbound!", new Color(1f, 0.78f, 0.2f));
            }

            Log.LogInfo($"[{PluginName}] Starting Wave {waveNumber} (Boss={_isBossWave}, Count={desired}).");

            _ = SpawnWaveAsync(spawner, waveNumber, desired, _isBossWave);
        }

        private async Task SpawnWaveAsync(BotSpawner spawner, int waveNumber, int totalCount, bool isBossWave)
        {
            try
            {
                var diff = waveNumber <= 2 ? BotDifficulty.easy
                    : waveNumber <= 5 ? BotDifficulty.normal
                    : BotDifficulty.hard;

                int remaining = totalCount;

                if (isBossWave)
                {
                    var bossType = BossRotation[((waveNumber / Math.Max(1, WaveBossEveryNRounds.Value)) - 1) % BossRotation.Length];
                    try
                    {
                        await spawner.SpawnBotByTypeForce(1, bossType, BotDifficulty.normal, new BotSpawnParams());
                        remaining = Math.Max(1, remaining - 2);
                    }
                    catch (Exception ex)
                    {
                        Log.LogWarning($"[{PluginName}] Boss spawn fallback ({bossType}): {ex.Message}");
                    }
                }

                // Mix of Scavs, Raiders/PMCs scaling with wave number
                WildSpawnType primaryType = waveNumber <= 2
                    ? WildSpawnType.assault
                    : waveNumber <= 4
                        ? WildSpawnType.pmcUSEC
                        : WildSpawnType.pmcBot;

                int batch1 = Math.Max(1, remaining / 2);
                int batch2 = Math.Max(0, remaining - batch1);

                await spawner.SpawnBotByTypeForce(batch1, primaryType, diff, new BotSpawnParams());
                if (batch2 > 0)
                {
                    await Task.Delay(2500);
                    var secondType = waveNumber >= 3 ? WildSpawnType.pmcBEAR : WildSpawnType.assault;
                    await spawner.SpawnBotByTypeForce(batch2, secondType, diff, new BotSpawnParams());
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] Wave {waveNumber} spawn error: {ex.Message}");
            }
            finally
            {
                _waveSpawning = false;
            }
        }

        private void OnWaveCleared(Player localPlayer)
        {
            _inIntermission = true;
            _intermissionEndTime = Time.time + WaveIntermissionSeconds.Value;

            ShowBanner(
                $"WAVE {_currentWave} CLEARED!",
                $"Next wave in {WaveIntermissionSeconds.Value:0}s" + (EnableRoguelitePerks.Value ? " — Pick a Perk (1 / 2 / 3)!" : ""),
                new Color(0.35f, 1f, 0.45f));

            if (localPlayer != null)
            {
                if (WaveIntermissionFullRestore.Value)
                {
                    FullRestorePlayer(localPlayer);
                }
                if (EnableRoguelitePerks.Value)
                {
                    RollPerkChoices();
                }
            }

            Log.LogInfo($"[{PluginName}] Wave {_currentWave} cleared! Intermission {WaveIntermissionSeconds.Value:0}s.");
        }

        private static BotSpawner GetBotSpawner()
        {
            try
            {
                if (Singleton<IBotGame>.Instantiated)
                {
                    return Singleton<IBotGame>.Instance?.BotsController?.BotSpawner;
                }
            }
            catch { }
            return null;
        }

        private static int CountAliveAi(GameWorld gw, BotSpawner spawner)
        {
            if (spawner != null)
            {
                return spawner.AliveAndLoadingBotsCount;
            }

            int count = 0;
            try
            {
                var list = gw.AllAlivePlayersList;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var p = list[i];
                        if (p != null && p.IsAI && p.HealthController != null && p.HealthController.IsAlive)
                        {
                            count++;
                        }
                    }
                }
            }
            catch { }
            return count;
        }

        // ============================================================
        // Team Deathmatch (5v5 USEC vs BEAR + Unlimited Fast Respawns)
        // ============================================================
        private void TickTeamDeathmatch(GameWorld gw, Player localPlayer)
        {
            // Lock player's team side (USEC or BEAR)
            if (!_tdmSideLocked)
            {
                if (localPlayer != null && (localPlayer.Side == EPlayerSide.Usec || localPlayer.Side == EPlayerSide.Bear))
                {
                    _tdmFriendlySide = localPlayer.Side;
                    _tdmSideLocked = true;
                }
                else if (gw.AllAlivePlayersList != null)
                {
                    for (int i = 0; i < gw.AllAlivePlayersList.Count; i++)
                    {
                        var p = gw.AllAlivePlayersList[i];
                        if (p != null && !p.IsAI && (p.Side == EPlayerSide.Usec || p.Side == EPlayerSide.Bear))
                        {
                            _tdmFriendlySide = p.Side;
                            _tdmSideLocked = true;
                            break;
                        }
                    }
                }
            }

            // Handle post-round victory pause -> auto start next round
            if (_tdmRoundOver)
            {
                if (Time.time >= _tdmNextRoundAt)
                {
                    _tdmRound++;
                    _tdmMyScore = 0;
                    _tdmEnemyScore = 0;
                    _tdmRoundOver = false;
                    if (localPlayer != null) FullRestorePlayer(localPlayer);
                    ShowBanner($"TEAM DEATHMATCH - ROUND {_tdmRound}", $"First to {TdmScoreLimit.Value} kills wins!", new Color(0.25f, 0.8f, 1f));
                }
                return;
            }

            // Host / Solo / Fika Headless: maintain team alliances & continuously respawn bots
            var botsController = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance?.BotsController : null;
            var spawner = botsController?.BotSpawner;
            if (botsController == null || spawner == null) return;

            if (Time.time >= _tdmNextMaintTime)
            {
                _tdmNextMaintTime = Time.time + 1.5f;
                MaintainTdmAlliances(gw, botsController);
            }

            if (Time.time >= _tdmNextSpawnTime && !_tdmSpawning)
            {
                _tdmNextSpawnTime = Time.time + 4.0f;
                int friendlyAlive = 0;
                int enemyAlive = 0;
                try
                {
                    foreach (var bot in botsController.Bots.BotOwners)
                    {
                        if (bot == null || bot.IsDead) continue;
                        if (bot.Side == _tdmFriendlySide) friendlyAlive++;
                        else enemyAlive++;
                    }
                }
                catch { }

                int targetFriendly = Mathf.Clamp(TdmTeamSize.Value, 1, 6);
                int targetEnemy = targetFriendly + 1; // +1 enemy so human + friendly AI = even teams (e.g. 5v5)
                int needFriendly = Math.Max(0, targetFriendly - friendlyAlive);
                int needEnemy = Math.Max(0, targetEnemy - enemyAlive);

                if (needFriendly > 0 || needEnemy > 0)
                {
                    _tdmSpawning = true;
                    try
                    {
                        int neededCap = targetFriendly + targetEnemy + 2;
                        if (spawner.MaxBots < neededCap)
                        {
                            var backing = AccessTools.Field(typeof(BotSpawner), "<MaxBots>k__BackingField");
                            backing?.SetValue(spawner, neededCap);
                        }
                    }
                    catch { }
                    _ = SpawnTdmReplenishAsync(spawner, needFriendly, needEnemy);
                }
            }
        }

        private void MaintainTdmAlliances(GameWorld gw, BotsController botsController)
        {
            try
            {
                var humans = new List<Player>(4);
                var aliveList = gw.AllAlivePlayersList;
                if (aliveList != null)
                {
                    for (int i = 0; i < aliveList.Count; i++)
                    {
                        var p = aliveList[i];
                        if (p != null && !p.IsAI && p.HealthController != null && p.HealthController.IsAlive)
                        {
                            humans.Add(p);
                        }
                    }
                }

                var bots = new List<BotOwner>(16);
                foreach (var b in botsController.Bots.BotOwners)
                {
                    if (b != null && !b.IsDead && b.BotsGroup != null && b.GetPlayer != null)
                    {
                        bots.Add(b);
                    }
                }

                for (int i = 0; i < bots.Count; i++)
                {
                    var bot = bots[i];
                    var grp = bot.BotsGroup;
                    bool botIsFriendly = bot.Side == _tdmFriendlySide;

                    // Human players alliance / hostility
                    for (int h = 0; h < humans.Count; h++)
                    {
                        var human = humans[h];
                        bool humanSameTeam = human.Side == bot.Side || (botIsFriendly && human.Side == _tdmFriendlySide);
                        if (humanSameTeam)
                        {
                            if (!grp.IsAlly(human)) grp.AddAlly(human);
                            if (grp.IsEnemy(human)) grp.RemoveEnemy(human, EBotEnemyCause.initial);
                            bot.EnemiesController?.Remove(human);
                        }
                        else
                        {
                            if (!grp.IsEnemy(human)) grp.AddEnemy(human, EBotEnemyCause.initial);
                        }
                    }

                    // Bot-to-bot team alliance / hostility
                    for (int j = 0; j < bots.Count; j++)
                    {
                        if (i == j) continue;
                        var other = bots[j];
                        bool sameTeam = (bot.Side == _tdmFriendlySide) == (other.Side == _tdmFriendlySide);
                        var otherPlayer = other.GetPlayer;
                        if (sameTeam)
                        {
                            if (!grp.IsAlly(otherPlayer)) grp.AddAlly(otherPlayer);
                            if (grp.IsEnemy(otherPlayer)) grp.RemoveEnemy(otherPlayer, EBotEnemyCause.initial);
                            bot.EnemiesController?.Remove(otherPlayer);
                        }
                        else
                        {
                            if (!grp.IsEnemy(otherPlayer)) grp.AddEnemy(otherPlayer, EBotEnemyCause.initial);
                        }
                    }
                }
            }
            catch { }
        }

        private async Task SpawnTdmReplenishAsync(BotSpawner spawner, int needFriendly, int needEnemy)
        {
            try
            {
                var friendlyType = _tdmFriendlySide == EPlayerSide.Bear ? WildSpawnType.pmcBEAR : WildSpawnType.pmcUSEC;
                var enemyType = _tdmFriendlySide == EPlayerSide.Bear ? WildSpawnType.pmcUSEC : WildSpawnType.pmcBEAR;

                if (needFriendly > 0)
                {
                    await spawner.SpawnBotByTypeForce(Math.Min(needFriendly, 2), friendlyType, BotDifficulty.normal, new BotSpawnParams());
                }
                if (needEnemy > 0)
                {
                    await Task.Delay(800);
                    await spawner.SpawnBotByTypeForce(Math.Min(needEnemy, 2), enemyType, BotDifficulty.normal, new BotSpawnParams());
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] TDM replenish spawn warning: {ex.Message}");
            }
            finally
            {
                _tdmSpawning = false;
            }
        }

        private void RecordTdmPoint(bool forMyTeam)
        {
            if (_tdmRoundOver || ModePreset.Value != ArcadeModePreset.TeamDeathmatch) return;

            if (forMyTeam) _tdmMyScore++;
            else _tdmEnemyScore++;

            if (IsInfiniteMatchActive()) return;

            int limit = Math.Max(1, TdmScoreLimit.Value);
            if (_tdmMyScore >= limit || _tdmEnemyScore >= limit)
            {
                _tdmRoundOver = true;
                _tdmNextRoundAt = Time.time + 10f;
                bool won = _tdmMyScore >= _tdmEnemyScore;
                string teamName = _tdmFriendlySide == EPlayerSide.Bear ? "BEAR" : "USEC";
                ShowBanner(
                    won ? $"{teamName} VICTORY! ({_tdmMyScore} - {_tdmEnemyScore})" : $"DEFEAT! ({_tdmMyScore} - {_tdmEnemyScore})",
                    $"Your Stats: {_totalKills} K / {_tdmMyDeaths} D  |  Round {_tdmRound + 1} starting in 10s...",
                    won ? new Color(0.3f, 1f, 0.45f) : new Color(1f, 0.3f, 0.3f));
                Log.LogInfo($"[{PluginName}] TDM Round {_tdmRound} ended: {_tdmMyScore} - {_tdmEnemyScore}.");
            }
        }

        private bool IsInfiniteMatchActive()
        {
            if (ModePreset.Value == ArcadeModePreset.TeamDeathmatch)
            {
                return InfiniteMatchLength.Value || TdmScoreLimit.Value <= 0;
            }
            if (ModePreset.Value == ArcadeModePreset.FreeForAll)
            {
                return InfiniteMatchLength.Value || FfaScoreLimit.Value <= 0;
            }
            return false;
        }

        private static void ExtendRaidTimerForInfiniteMatch()
        {
            try
            {
                if (Singleton<AbstractGame>.Instantiated && Singleton<AbstractGame>.Instance?.GameTimer != null)
                {
                    Singleton<AbstractGame>.Instance.GameTimer.ChangeSessionTime(TimeSpan.FromHours(12));
                }
            }
            catch { }
        }

        // ============================================================
        // Live Client <-> Headless Mode Sync (/arcade/sync)
        // ============================================================
        private void PushSettingsToServer()
        {
            if (_applyingRemoteSync || Application.isBatchMode) return;
            try
            {
                string json = "{"
                    + $"\"mode\":\"{ModePreset.Value}\","
                    + $"\"tdmFriendlyFire\":{(TdmFriendlyFire.Value ? "true" : "false")},"
                    + $"\"tdmTeamSize\":{TdmTeamSize.Value},"
                    + $"\"ffaMaxBots\":{FfaMaxBots.Value},"
                    + $"\"infiniteMatchLength\":{(InfiniteMatchLength.Value ? "true" : "false")},"
                    + $"\"waveBaseBots\":{WaveBaseBots.Value},"
                    + $"\"waveMaxBots\":{WaveMaxActiveBots.Value}"
                    + "}";
                _ = RequestHandler.PostJsonAsync("/arcade/sync/set", json);
            }
            catch { }
        }

        private void PollSettingsFromServer()
        {
            if (_syncInFlight) return;
            _syncInFlight = true;
            _ = PollSettingsFromServerAsync();
        }

        private async Task PollSettingsFromServerAsync()
        {
            try
            {
                string resp = await RequestHandler.GetJsonAsync("/arcade/sync/get");
                if (string.IsNullOrEmpty(resp)) return;

                _applyingRemoteSync = true;
                var mMode = Regex.Match(resp, "\"mode\"\\s*:\\s*\"([^\"]+)\"");
                if (mMode.Success && Enum.TryParse<ArcadeModePreset>(mMode.Groups[1].Value, true, out var parsedMode))
                {
                    if (ModePreset.Value != parsedMode)
                    {
                        Log.LogInfo($"[{PluginName}] Headless synced ModePreset: {ModePreset.Value} -> {parsedMode}");
                        ModePreset.Value = parsedMode;
                    }
                }
                var mFf = Regex.Match(resp, "\"tdmFriendlyFire\"\\s*:\\s*(true|false)");
                if (mFf.Success) TdmFriendlyFire.Value = mFf.Groups[1].Value == "true";

                var mTs = Regex.Match(resp, "\"tdmTeamSize\"\\s*:\\s*(\\d+)");
                if (mTs.Success && int.TryParse(mTs.Groups[1].Value, out int ts)) TdmTeamSize.Value = Mathf.Clamp(ts, 1, 6);

                var mFfa = Regex.Match(resp, "\"ffaMaxBots\"\\s*:\\s*(\\d+)");
                if (mFfa.Success && int.TryParse(mFfa.Groups[1].Value, out int fb)) FfaMaxBots.Value = Mathf.Clamp(fb, 4, 16);

                var mInf = Regex.Match(resp, "\"infiniteMatchLength\"\\s*:\\s*(true|false)");
                if (mInf.Success) InfiniteMatchLength.Value = mInf.Groups[1].Value == "true";
            }
            catch { }
            finally
            {
                _applyingRemoteSync = false;
                _syncInFlight = false;
            }
        }

        // ============================================================
        // Free For All (Everyone vs Everyone + Unlimited Fast Respawns)
        // ============================================================
        private void TickFreeForAll(GameWorld gw, Player localPlayer)
        {
            if (_ffaRoundOver)
            {
                if (Time.time >= _ffaNextRoundAt)
                {
                    _ffaRound++;
                    _ffaKills = 0;
                    _ffaDeaths = 0;
                    _ffaRoundOver = false;
                    ResetReserveAmmoCharges();
                    if (localPlayer != null) FullRestorePlayer(localPlayer);
                    ShowBanner($"FREE FOR ALL - ROUND {_ffaRound}", $"First to {FfaScoreLimit.Value} kills wins!", new Color(1f, 0.55f, 0.15f));
                }
                return;
            }

            var botsController = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance?.BotsController : null;
            var spawner = botsController?.BotSpawner;
            if (botsController == null || spawner == null) return;

            if (Time.time >= _ffaNextMaintTime)
            {
                _ffaNextMaintTime = Time.time + 1.5f;
                MaintainFfaHostility(gw, botsController);
            }

            if (Time.time >= _ffaNextSpawnTime && !_ffaSpawning)
            {
                _ffaNextSpawnTime = Time.time + 4.0f;
                int alive = 0;
                try
                {
                    foreach (var b in botsController.Bots.BotOwners)
                    {
                        if (b != null && !b.IsDead) alive++;
                    }
                }
                catch { }

                int target = Mathf.Clamp(FfaMaxBots.Value, 4, 16);
                int need = Math.Max(0, target - alive);
                if (need > 0)
                {
                    _ffaSpawning = true;
                    try
                    {
                        if (spawner.MaxBots < target + 2)
                        {
                            var backing = AccessTools.Field(typeof(BotSpawner), "<MaxBots>k__BackingField");
                            backing?.SetValue(spawner, target + 2);
                        }
                    }
                    catch { }
                    _ = SpawnFfaReplenishAsync(spawner, need);
                }
            }
        }

        private static void MaintainFfaHostility(GameWorld gw, BotsController botsController)
        {
            try
            {
                var humans = new List<Player>(4);
                var aliveList = gw.AllAlivePlayersList;
                if (aliveList != null)
                {
                    for (int i = 0; i < aliveList.Count; i++)
                    {
                        var p = aliveList[i];
                        if (p != null && !p.IsAI && p.HealthController != null && p.HealthController.IsAlive)
                        {
                            humans.Add(p);
                        }
                    }
                }

                var bots = new List<BotOwner>(20);
                foreach (var b in botsController.Bots.BotOwners)
                {
                    if (b != null && !b.IsDead && b.BotsGroup != null && b.GetPlayer != null)
                    {
                        bots.Add(b);
                    }
                }

                for (int i = 0; i < bots.Count; i++)
                {
                    var bot = bots[i];
                    var grp = bot.BotsGroup;

                    for (int h = 0; h < humans.Count; h++)
                    {
                        if (!grp.IsEnemy(humans[h])) grp.AddEnemy(humans[h], EBotEnemyCause.initial);
                    }

                    for (int j = 0; j < bots.Count; j++)
                    {
                        if (i == j) continue;
                        var other = bots[j];
                        if (other.BotsGroup == grp) continue; // Don't attack self-group member if spawned together
                        var otherPlayer = other.GetPlayer;
                        if (!grp.IsEnemy(otherPlayer)) grp.AddEnemy(otherPlayer, EBotEnemyCause.initial);
                    }
                }
            }
            catch { }
        }

        private async Task SpawnFfaReplenishAsync(BotSpawner spawner, int need)
        {
            try
            {
                int batch = Math.Min(need, 2);
                for (int i = 0; i < batch; i++)
                {
                    // Spawn 1 bot at a time so each bot gets its own independent BotsGroup and fights everyone!
                    var role = (UnityEngine.Random.Range(0, 2) == 0) ? WildSpawnType.pmcUSEC : WildSpawnType.pmcBEAR;
                    await spawner.SpawnBotByTypeForce(1, role, BotDifficulty.normal, new BotSpawnParams());
                    if (i + 1 < batch) await Task.Delay(700);
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] FFA replenish spawn warning: {ex.Message}");
            }
            finally
            {
                _ffaSpawning = false;
            }
        }

        // ============================================================
        // In-Place Reserve Ammo Multiplier & Infinite Backup Ammo
        // Uses ZERO extra inventory slots! NEVER changes mag/tube capacity
        // and NEVER refills the magazine/tube currently inside your gun!
        // ============================================================
        private void ResetReserveAmmoCharges()
        {
            _magRefillCharges.Clear();
            _ammoStackRefillCharges.Clear();
        }

        private void TickReserveAmmo(Player player)
        {
            if (Time.time < _nextReserveAmmoCheck) return;
            _nextReserveAmmoCheck = Time.time + 0.35f;

            bool infinite = InfiniteBackupAmmo.Value;
            int mult = Mathf.Clamp(ReserveMagMultiplier.Value, 1, 10);
            if (!infinite && mult <= 1) return;

            var equip = player?.InventoryController?.Inventory?.Equipment;
            if (equip == null) return;

            // Identify the active magazine currently inserted in your held weapon (NEVER auto-refill this one!)
            var activeWeapon = player.InventoryController.ItemInHands as Weapon;
            var activeMag = activeWeapon?.GetCurrentMagazine();
            string activeMagId = activeMag?.Id;

            if (activeMag != null && !string.IsNullOrEmpty(activeMagId))
            {
                var fa = activeMag.FirstRealAmmo();
                if (fa != null) _magAmmoMemory[activeMagId] = fa.TemplateId;
                else if (!_magAmmoMemory.ContainsKey(activeMagId) && activeWeapon?.Template?.DefAmmoTemplate != null)
                {
                    _magAmmoMemory[activeMagId] = activeWeapon.Template.DefAmmoTemplate.StringId;
                }
                if (!_magRefillCharges.ContainsKey(activeMagId))
                {
                    _magRefillCharges[activeMagId] = Math.Max(0, mult - 1);
                }
            }

            try
            {
                var scanSlots = new[] { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets, EquipmentSlot.Backpack };
                for (int s = 0; s < scanSlots.Length; s++)
                {
                    var container = equip.GetSlot(scanSlots[s])?.ContainedItem as CompoundItem;
                    if (container == null) continue;

                    foreach (var item in container.GetAllItems())
                    {
                        if (item == null) continue;

                        if (item is Magazine mag)
                        {
                            if (mag.Id == activeMagId) continue; // Never touch the active mag inside your gun!

                            var firstAmmo = mag.FirstRealAmmo();
                            if (firstAmmo != null) _magAmmoMemory[mag.Id] = firstAmmo.TemplateId;

                            if (!_magRefillCharges.TryGetValue(mag.Id, out int charges))
                            {
                                charges = Math.Max(0, mult - 1);
                                _magRefillCharges[mag.Id] = charges;
                            }

                            if (mag.Count < mag.MaxCount && (infinite || charges > 0))
                            {
                                string ammoTpl = firstAmmo != null
                                    ? firstAmmo.TemplateId
                                    : (_magAmmoMemory.TryGetValue(mag.Id, out var memTpl) ? memTpl : GetHeldWeaponAmmoTemplate(player));

                                if (!string.IsNullOrEmpty(ammoTpl) && RefillMagazineToFull(mag, ammoTpl))
                                {
                                    if (!infinite)
                                    {
                                        charges--;
                                        _magRefillCharges[mag.Id] = charges;
                                        ShowAmmoToast($"SPARE MAG REFILLED IN-PLACE ({charges}x left)");
                                    }
                                    else
                                    {
                                        ShowAmmoToast("SPARE MAG REFILLED (INFINITE)");
                                    }
                                }
                            }
                        }
                        else if (item is Ammo ammo)
                        {
                            int maxStack = Math.Max(1, ammo.StackMaxSize);
                            if (maxStack <= 1) continue;

                            if (!_ammoStackBaseline.TryGetValue(ammo.Id, out int targetCount))
                            {
                                targetCount = Math.Max(1, Math.Min(maxStack, ammo.StackObjectsCount > 0 ? ammo.StackObjectsCount : maxStack));
                                _ammoStackBaseline[ammo.Id] = targetCount;
                            }

                            if (!_ammoStackRefillCharges.TryGetValue(ammo.Id, out int stackCharges))
                            {
                                stackCharges = Math.Max(0, mult - 1);
                                _ammoStackRefillCharges[ammo.Id] = stackCharges;
                            }

                            // Refill existing loose shell/round stack in-place (ZERO extra slots used!) once it drops below half or to 1
                            int triggerThreshold = infinite ? Math.Max(1, targetCount - 1) : Math.Max(1, targetCount / 2);
                            if (ammo.StackObjectsCount <= triggerThreshold && ammo.StackObjectsCount < targetCount && (infinite || stackCharges > 0))
                            {
                                ammo.StackObjectsCount = targetCount;
                                if (!infinite)
                                {
                                    stackCharges--;
                                    _ammoStackRefillCharges[ammo.Id] = stackCharges;
                                    ShowAmmoToast($"SHELL/AMMO STACK REFILLED IN-PLACE ({stackCharges}x left)");
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // ============================================================
        // Hot-Swap Extra Primary Weapons From Backpack (F5)
        // ============================================================
        private void TrySwapBackpackPrimary(Player player)
        {
            var equip = player?.InventoryController?.Inventory?.Equipment;
            if (equip == null) return;

            try
            {
                var backpack = equip.GetSlot(EquipmentSlot.Backpack)?.ContainedItem as CompoundItem;
                if (backpack?.Grids == null)
                {
                    ShowAmmoToast("NO BACKPACK EQUIPPED FOR EXTRA PRIMARIES");
                    return;
                }

                // Find first primary weapon stored inside Backpack
                Weapon bpWeapon = null;
                foreach (var item in backpack.GetAllItems())
                {
                    if (item is Weapon w && w != player.InventoryController.ItemInHands)
                    {
                        bpWeapon = w;
                        break;
                    }
                }

                if (bpWeapon == null)
                {
                    ShowAmmoToast("NO EXTRA WEAPON FOUND IN BACKPACK");
                    return;
                }

                // Swap with FirstPrimaryWeapon (or active primary slot)
                var primarySlot = equip.GetSlot(EquipmentSlot.FirstPrimaryWeapon);
                if (primarySlot == null) return;

                var oldPrimary = primarySlot.ContainedItem;

                // Remove bpWeapon from backpack grid
                Grid sourceGrid = null;
                foreach (var grid in backpack.Grids)
                {
                    if (grid != null && grid.Remove(bpWeapon, false).Succeeded)
                    {
                        sourceGrid = grid;
                        break;
                    }
                }
                if (sourceGrid == null) return;

                if (oldPrimary != null)
                {
                    primarySlot.RemoveItemWithoutRestrictions();
                    // Place old primary into backpack (free space in any backpack grid)
                    bool placedOld = false;
                    foreach (var grid in backpack.Grids)
                    {
                        var loc = grid?.FindFreeSpace(oldPrimary);
                        if (loc != null)
                        {
                            grid.AddItemWithoutRestrictions(oldPrimary, loc);
                            placedOld = true;
                            break;
                        }
                    }
                    if (!placedOld)
                    {
                        // Rollback cleanly if backpack can't fit old primary
                        primarySlot.AddWithoutRestrictions(oldPrimary);
                        var backLoc = sourceGrid.FindFreeSpace(bpWeapon);
                        if (backLoc != null) sourceGrid.AddItemWithoutRestrictions(bpWeapon, backLoc);
                        ShowAmmoToast("NOT ENOUGH BACKPACK SPACE TO SWAP WEAPON!");
                        return;
                    }
                }

                primarySlot.AddWithoutRestrictions(bpWeapon);
                CancelActiveReload(player);
                try { player.TryProceed(bpWeapon, null, false); }
                catch { try { player.SetItemInHands(bpWeapon, null); } catch { } }

                string wName = bpWeapon.ShortName?.Localized() ?? "Weapon";
                ShowAmmoToast($"EQUIPPED BACKPACK PRIMARY: {wName}");
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] Backpack weapon swap warning: {ex.Message}");
            }
        }

        private static void CancelActiveReload(Player player)
        {
            if (player == null) return;
            try
            {
                var hc = player.HandsController;
                if (hc != null)
                {
                    if (hc is Player.FirearmController fc)
                    {
                        fc.SetTriggerPressed(false);
                        fc.SetAim(false);
                    }
                    hc.FastForwardCurrentState();
                    hc.OnIdleReady();
                }
            }
            catch { }
        }

        private static int CountFullSpareMags(InventoryEquipment equip, string magTpl)
        {
            int count = 0;
            try
            {
                foreach (var slot in new[] { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets })
                {
                    var container = equip.GetSlot(slot)?.ContainedItem as CompoundItem;
                    if (container == null) continue;
                    foreach (var item in container.GetAllItems())
                    {
                        if (item is Magazine m && m.TemplateId == magTpl && m.Count >= m.MaxCount)
                        {
                            count++;
                        }
                    }
                }
            }
            catch { }
            return count;
        }

        private static bool TrySpawnExtraPhysicalMag(InventoryEquipment equip, string magTpl, string ammoTpl)
        {
            if (equip == null || string.IsNullOrEmpty(magTpl)) return false;
            try
            {
                var factory = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance : null;
                if (factory == null) return false;

                var magItem = factory.CreateItem(MongoID.Generate(), magTpl, null) as Magazine;
                if (magItem == null) return false;

                // Load magazine to its normal vanilla MaxCount (NEVER increases magazine capacity!)
                if (!string.IsNullOrEmpty(ammoTpl))
                {
                    RefillMagazineToFull(magItem, ammoTpl);
                }

                // Place in first free grid slot: TacticalVest -> Pockets -> Backpack
                foreach (var slot in new[] { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets, EquipmentSlot.Backpack })
                {
                    var container = equip.GetSlot(slot)?.ContainedItem as CompoundItem;
                    if (container?.Grids == null) continue;

                    for (int g = 0; g < container.Grids.Length; g++)
                    {
                        var grid = container.Grids[g];
                        var loc = grid?.FindFreeSpace(magItem);
                        if (loc != null)
                        {
                            grid.AddItemWithoutRestrictions(magItem, loc);
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool RefillMagazineToFull(Magazine mag, string ammoTemplateId)
        {
            if (mag == null || mag.Cartridges == null || string.IsNullOrEmpty(ammoTemplateId)) return false;
            int missing = mag.MaxCount - mag.Count;
            if (missing <= 0) return false;

            var factory = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance : null;
            if (factory == null) return false;

            var ammoItem = factory.CreateItem(MongoID.Generate(), ammoTemplateId, null) as Ammo;
            if (ammoItem == null) return false;

            ammoItem.StackObjectsCount = missing;
            mag.Cartridges.Add(ammoItem, false);
            return true;
        }

        private static string GetHeldWeaponAmmoTemplate(Player player)
        {
            var weapon = player?.InventoryController?.ItemInHands as Weapon;
            if (weapon == null) return null;

            var mag = weapon.GetCurrentMagazine();
            var first = mag?.FirstRealAmmo();
            if (first != null) return first.TemplateId;

            if (weapon.Template?.DefAmmoTemplate != null)
            {
                return weapon.Template.DefAmmoTemplate.StringId;
            }
            return null;
        }

        private void DropMatchingAmmoOnCorpse(Player localPlayer, Player victim)
        {
            if (localPlayer == null || victim == null) return;

            string ammoTpl = GetHeldWeaponAmmoTemplate(localPlayer);
            if (string.IsNullOrEmpty(ammoTpl)) return;

            // Record drop for optional Walk-Over Ammo Scavenge
            if (WalkOverAmmoScavenge.Value)
            {
                _scavengeDrops.Add(new ScavengeDrop
                {
                    Position = victim.Position,
                    AmmoTemplateId = ammoTpl,
                    CreatedAt = Time.time
                });
                if (_scavengeDrops.Count > 24) _scavengeDrops.RemoveAt(0);
            }

            if (!EnemyHeldWeaponAmmoDrops.Value) return;

            try
            {
                var factory = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance : null;
                var equip = victim.InventoryController?.Inventory?.Equipment;
                if (factory == null || equip == null) return;

                var ammoItem = factory.CreateItem(MongoID.Generate(), ammoTpl, null) as Ammo;
                if (ammoItem == null) return;

                int stackSize = Math.Max(10, Math.Min(60, ammoItem.StackMaxSize > 0 ? ammoItem.StackMaxSize : 30));
                ammoItem.StackObjectsCount = stackSize;

                // Place into victim's Pockets -> TacticalVest -> Backpack (first free slot)
                var targetSlots = new[] { EquipmentSlot.Pockets, EquipmentSlot.TacticalVest, EquipmentSlot.Backpack };
                for (int s = 0; s < targetSlots.Length; s++)
                {
                    var container = equip.GetSlot(targetSlots[s])?.ContainedItem as CompoundItem;
                    if (container?.Grids == null) continue;

                    for (int g = 0; g < container.Grids.Length; g++)
                    {
                        var grid = container.Grids[g];
                        if (grid == null) continue;
                        var loc = grid.FindFreeSpace(ammoItem);
                        if (loc != null)
                        {
                            grid.AddItemWithoutRestrictions(ammoItem, loc);
                            return;
                        }
                    }
                }
            }
            catch { }
        }

        private void TickWalkOverScavenge(Player player)
        {
            if (!WalkOverAmmoScavenge.Value || _scavengeDrops.Count == 0 || Time.time < _nextScavengeCheck) return;
            _nextScavengeCheck = Time.time + 0.35f;

            var pos = player.Position;
            for (int i = _scavengeDrops.Count - 1; i >= 0; i--)
            {
                var drop = _scavengeDrops[i];
                if (Time.time - drop.CreatedAt > 120f)
                {
                    _scavengeDrops.RemoveAt(i);
                    continue;
                }

                if (Vector3.Distance(pos, drop.Position) <= 2.6f)
                {
                    _scavengeDrops.RemoveAt(i);
                    GrantScavengedReserveMag(player, drop.AmmoTemplateId);
                    break;
                }
            }
        }

        private void GrantScavengedReserveMag(Player player, string ammoTpl)
        {
            // In-place scavenge: add +1 refill charge to existing spare mag or loose shell stack (ZERO extra slots used!)
            string lowestId = null;
            int lowestVal = int.MaxValue;
            foreach (var kv in _magRefillCharges)
            {
                if (kv.Value < lowestVal) { lowestVal = kv.Value; lowestId = kv.Key; }
            }
            if (lowestId != null)
            {
                _magRefillCharges[lowestId] = lowestVal + 1;
                ShowAmmoToast("SCAVENGED +1 IN-PLACE MAG REFILL!");
                return;
            }

            foreach (var kv in _ammoStackRefillCharges)
            {
                if (kv.Value < lowestVal) { lowestVal = kv.Value; lowestId = kv.Key; }
            }
            if (lowestId != null)
            {
                _ammoStackRefillCharges[lowestId] = lowestVal + 1;
                ShowAmmoToast("SCAVENGED +1 IN-PLACE SHELL/AMMO REFILL!");
            }
        }

        private int GetTotalRemainingMagCharges()
        {
            int sum = 0;
            foreach (var kv in _magRefillCharges) sum += Math.Max(0, kv.Value);
            foreach (var kv in _ammoStackRefillCharges) sum += Math.Max(0, kv.Value);
            return sum;
        }

        private void ShowAmmoToast(string msg)
        {
            _ammoToastText = msg;
            _ammoToastUntil = Time.time + 2.2f;
        }

        // ============================================================
        // Infinite Weapon Durability + Optional Round-Count Malfunctions
        // ============================================================
        private void TickWeaponDurabilityAndMalfunctions(Player player)
        {
            if (Time.time < _nextDurabilityCheck) return;
            _nextDurabilityCheck = Time.time + 0.12f;

            var weapon = player?.InventoryController?.ItemInHands as Weapon;
            if (weapon == null) return;

            // 1. Infinite Weapon Durability (keeps Repairable.Durability at 100% MaxDurability!)
            if (InfiniteWeaponDurability.Value && weapon.Repairable != null && weapon.Repairable.MaxDurability > 0f)
            {
                if (weapon.Repairable.Durability < weapon.Repairable.MaxDurability)
                {
                    weapon.Repairable.Durability = weapon.Repairable.MaxDurability;
                }
            }

            // 2. Optional: Infinite durability, but still occasionally malfunction after N rounds fired!
            if (!MalfunctionAfterRounds.Value || EnableNoWeaponJams.Value) return;

            try
            {
                int curAmmo = weapon.GetCurrentMagazineCount() + weapon.ChamberAmmoCount;
                if (_trackedWeaponId != weapon.Id)
                {
                    _trackedWeaponId = weapon.Id;
                    _trackedWeaponMagCount = curAmmo;
                    _roundsFiredSinceMalf = 0;
                    return;
                }

                // If currently jammed, wait until player clears it, then reset counter
                if (weapon.MalfState != null && weapon.MalfState.State != Weapon.EMalfunctionState.None)
                {
                    _roundsFiredSinceMalf = 0;
                    _trackedWeaponMagCount = curAmmo;
                    return;
                }

                if (_trackedWeaponMagCount > curAmmo)
                {
                    int fired = _trackedWeaponMagCount - curAmmo;
                    // Ignore full mag removals (> 6 rounds dropped in 120ms is an unload/reload, not firing)
                    if (fired <= 6)
                    {
                        _roundsFiredSinceMalf += fired;
                        int threshold = Math.Max(20, RoundsBeforeMalfunction.Value);
                        if (_roundsFiredSinceMalf >= threshold && weapon.MalfState != null)
                        {
                            float chance = Mathf.Clamp(MalfunctionChancePercent.Value, 0.5f, 15f) / 100f;
                            for (int i = 0; i < fired; i++)
                            {
                                if (UnityEngine.Random.value < chance)
                                {
                                    var types = new[]
                                    {
                                        Weapon.EMalfunctionState.Misfire,
                                        Weapon.EMalfunctionState.Jam,
                                        Weapon.EMalfunctionState.Feed,
                                        Weapon.EMalfunctionState.SoftSlide
                                    };
                                    var chosen = types[UnityEngine.Random.Range(0, types.Length)];
                                    weapon.MalfState.ChangeStateSilent(chosen);
                                    _roundsFiredSinceMalf = 0;
                                    ShowAmmoToast($"WEAPON MALFUNCTION ({chosen}) AFTER {threshold}+ ROUNDS — CLEAR JAM!");
                                    break;
                                }
                            }
                        }
                    }
                }
                _trackedWeaponMagCount = curAmmo;
            }
            catch { }
        }

        // ============================================================
        // Gun Game Weapon Swapper
        // ============================================================
        private void EquipGunGameTier(Player player, int tierIndex)
        {
            if (player == null || tierIndex < 0 || tierIndex >= GunGameTiers.Length) return;

            var tier = GunGameTiers[tierIndex];
            try
            {
                var factory = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance : null;
                if (factory == null) return;

                var item = factory.GetPresetItem(tier.WeaponTemplateId);
                if (item == null)
                {
                    Log.LogWarning($"[{PluginName}] GunGame preset null for {tier.Label} ({tier.WeaponTemplateId})");
                    return;
                }

                var equip = player.InventoryController?.Inventory?.Equipment;
                if (equip == null) return;

                var slot = equip.GetSlot(EquipmentSlot.FirstPrimaryWeapon);
                if (slot == null) return;

                if (slot.ContainedItem != null)
                {
                    slot.RemoveItemWithoutRestrictions();
                }

                slot.AddWithoutRestrictions(item);

                if (item is Weapon weapon)
                {
                    TopOffWeaponMagazine(player, weapon, 1.0f, tier.AmmoTemplateId);
                }

                try
                {
                    player.TryProceed(item, null, false);
                }
                catch
                {
                    try { player.SetItemInHands(item, null); } catch { }
                }

                ShowBanner(tier.Label, $"Get {GunGameKillsPerTier.Value} kills to advance!", new Color(0.3f, 0.9f, 1f));
                Log.LogInfo($"[{PluginName}] Gun Game equipped {tier.Label}");
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] Gun Game equip failed ({tier.Label}): {ex.Message}");
            }
        }

        // ============================================================
        // Kill Handling (Combo, Killstreaks, Perks, Gun Game, Killfeed)
        // ============================================================
        private void HandleLocalPlayerKill(Player localPlayer, Player victim)
        {
            _totalKills++;
            _streakKills++;

            bool wasHeadshot = false;
            string weaponName = GetActiveWeaponName(localPlayer);
            if (_lastHitByLocal.TryGetValue(victim.Id, out var hit))
            {
                wasHeadshot = hit.BodyPart == EBodyPart.Head;
                if (!string.IsNullOrEmpty(hit.WeaponName)) weaponName = hit.WeaponName;
                _lastHitByLocal.Remove(victim.Id);
            }

            // 1. Killstreak & Combo System
            if (EnableKillstreaks.Value)
            {
                if (Time.time <= _comboExpiresAt)
                {
                    _comboCount++;
                }
                else
                {
                    _comboCount = 1;
                }
                _comboExpiresAt = Time.time + ComboWindowSeconds.Value;

                if (_comboCount >= 2)
                {
                    string comboLabel = _comboCount == 2 ? "DOUBLE KILL!"
                        : _comboCount == 3 ? "TRIPLE KILL!"
                        : _comboCount == 4 ? "QUAD KILL!"
                        : _comboCount == 5 ? "MEGA KILL!"
                        : $"UNSTOPPABLE x{_comboCount}!";
                    ShowBanner(comboLabel, $"Streak: {_streakKills}", new Color(1f, 0.55f, 0.15f));
                }

                if (_streakKills == 3)
                {
                    RestoreStamina(localPlayer, 1.0f);
                    _streakRegenUntil = Time.time + 25f;
                    ShowBanner("3-KILL STREAK!", "Full Stamina + 25s HP Regen Burst!", new Color(0.35f, 1f, 0.65f));
                }
                else if (_streakKills == 5)
                {
                    RepairAllArmor(localPlayer, 1.0f);
                    TopOffActiveWeapon(localPlayer, 1.0f);
                    ShowBanner("5-KILL STREAK!", "100% Armor Repair + Full Mag Refill!", new Color(0.35f, 0.85f, 1f));
                }
                else if (_streakKills == 8 || (_streakKills > 8 && _streakKills % 8 == 0))
                {
                    FullRestorePlayer(localPlayer);
                    _overdriveUntil = Time.time + 20f;
                    ShowBanner("OVERDRIVE! (8-KILL STREAK)", "Full Heal + 20s +25% Damage Boost!", new Color(1f, 0.25f, 0.85f));
                }
            }

            // 2. Roguelite Perk on-kill triggers
            int vamp = GetPerkStacks(PerkId.VampiricHeadshots);
            if (vamp > 0 && wasHeadshot)
            {
                HealPlayer(localPlayer, 35f * vamp);
            }

            int bottomless = GetPerkStacks(PerkId.BottomlessMag);
            if (bottomless > 0)
            {
                TopOffActiveWeapon(localPlayer, bottomless >= 2 ? 1.0f : 0.5f);
            }

            int armorSiphon = GetPerkStacks(PerkId.ArmorSiphon);
            if (armorSiphon > 0)
            {
                RepairAllArmor(localPlayer, 0.25f * armorSiphon);
            }

            int adren = GetPerkStacks(PerkId.AdrenalineRush);
            if (adren > 0)
            {
                RestoreStamina(localPlayer, 0.5f * adren);
                _streakRegenUntil = Math.Max(_streakRegenUntil, Time.time + 5f * adren);
            }

            // 3. Optional Section 3: Kill Ammo & Med Refill (OFF by default)
            if (EnableKillRefill.Value)
            {
                TopOffActiveWeapon(localPlayer, 1.0f);
                RemoveBleedsAndHeal(localPlayer, 25f);
            }

            // 4. Optional Section 3: Killfeed (OFF by default)
            if (EnableKillfeed.Value)
            {
                string victimName = victim.Profile?.Nickname;
                if (string.IsNullOrEmpty(victimName)) victimName = victim.IsAI ? "Hostile" : "Player";
                string hsTag = wasHeadshot ? " [HS]" : "";
                _killfeed.Add(new KillfeedItem
                {
                    Text = $"YOU [{weaponName}] -> {victimName}{hsTag}",
                    Color = wasHeadshot ? new Color(1f, 0.35f, 0.35f) : Color.white,
                    CreatedAt = Time.time
                });
                if (_killfeed.Count > 6) _killfeed.RemoveAt(0);
            }

            // 5. Gun Game progression
            if (ModePreset.Value == ArcadeModePreset.GunGame && !_gunGameWon)
            {
                _gunGameKillsInTier++;
                if (_gunGameKillsInTier >= GunGameKillsPerTier.Value)
                {
                    _gunGameKillsInTier = 0;
                    _gunGameTier++;
                    if (_gunGameTier >= GunGameTiers.Length)
                    {
                        _gunGameWon = true;
                        ShowBanner("GUN GAME VICTORY!", $"All {GunGameTiers.Length} weapon tiers conquered ({_totalKills} kills)!", new Color(1f, 0.85f, 0.2f));
                    }
                    else
                    {
                        EquipGunGameTier(localPlayer, _gunGameTier);
                    }
                }
            }

            // 6. Enemy Held-Weapon Ammo Drops (places matching ammo into dead enemy's pockets/rig!)
            DropMatchingAmmoOnCorpse(localPlayer, victim);

            // 7. FFA score tracking
            if (ModePreset.Value == ArcadeModePreset.FreeForAll && !_ffaRoundOver)
            {
                _ffaKills++;
                if (!IsInfiniteMatchActive())
                {
                    int limit = Math.Max(1, FfaScoreLimit.Value);
                    if (_ffaKills >= limit)
                    {
                        _ffaRoundOver = true;
                        _ffaNextRoundAt = Time.time + 10f;
                        ShowBanner(
                            $"FREE FOR ALL VICTORY! ({_ffaKills} KILLS)",
                            $"Stats: {_ffaKills} K / {_ffaDeaths} D  |  Round {_ffaRound + 1} starting in 10s...",
                            new Color(1f, 0.85f, 0.2f));
                    }
                }
            }

            // 8. Roguelite Perk draft on kill milestone (Gun Game / TDM / FFA / Free Play)
            if (EnableRoguelitePerks.Value && ModePreset.Value != ArcadeModePreset.WaveSurvival)
            {
                if (_totalKills >= _nextPerkKillMilestone && _pendingPerkChoices == null)
                {
                    _nextPerkKillMilestone = _totalKills + Math.Max(1, PerksEveryNKills.Value);
                    RollPerkChoices();
                }
            }
        }

        // ============================================================
        // Roguelite Perk Draft (1 / 2 / 3 keys)
        // ============================================================
        private void RollPerkChoices()
        {
            var pool = new List<PerkDefinition>(AllPerks);
            var picked = new PerkDefinition[3];
            for (int i = 0; i < 3 && pool.Count > 0; i++)
            {
                int idx = UnityEngine.Random.Range(0, pool.Count);
                picked[i] = pool[idx];
                pool.RemoveAt(idx);
            }
            _pendingPerkChoices = picked;
        }

        private void TickPerkHotkeys(Player localPlayer)
        {
            if (_pendingPerkChoices == null) return;

            int chosen = -1;
            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) chosen = 0;
            else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) chosen = 1;
            else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) chosen = 2;

            if (chosen >= 0 && chosen < _pendingPerkChoices.Length)
            {
                var perk = _pendingPerkChoices[chosen];
                _pendingPerkChoices = null;

                _perkStacks.TryGetValue(perk.Id, out int cur);
                _perkStacks[perk.Id] = cur + 1;

                if (perk.Id == PerkId.SecondWind)
                {
                    _bonusRespawns++;
                }

                ShowBanner($"PERK ACQUIRED: {perk.Name.ToUpper()}", perk.Description, new Color(0.75f, 0.45f, 1f));
                Log.LogInfo($"[{PluginName}] Selected perk {perk.Name} (stack={cur + 1}).");
            }
        }

        private int GetPerkStacks(PerkId id)
        {
            return _perkStacks.TryGetValue(id, out int s) ? s : 0;
        }

        // ============================================================
        // Arena Respawn / Second-Chance
        // ============================================================
        private bool TryTriggerArenaRespawn(ActiveHealthController ahc)
        {
            bool isTdm = ModePreset.Value == ArcadeModePreset.TeamDeathmatch;
            bool isFfa = ModePreset.Value == ArcadeModePreset.FreeForAll;
            bool isArenaLoop = isTdm || isFfa;
            if ((!EnableArenaRespawn.Value && !isArenaLoop) || ahc == null) return false;
            var player = ahc.Player;
            if (player == null || !player.IsYourPlayer) return false;

            // Strict non-extending guard: if already in respawn shield or triggered < 1s ago, just absorb without re-extending!
            float now = Time.realtimeSinceStartup;
            if (now < _invulnUntil || now < _lastRespawnAt + 1.0f)
            {
                return true;
            }

            int maxAllowed = MaxRespawns.Value; // 0 = unlimited
            bool hasUnlimited = isArenaLoop || maxAllowed == 0;
            int totalAllowed = maxAllowed + _bonusRespawns;

            if (!hasUnlimited && _respawnsUsed >= totalAllowed)
            {
                return false;
            }

            _respawnsUsed++;
            _lastRespawnAt = now;
            _streakKills = 0;
            _comboCount = 0;
            if (isTdm)
            {
                _tdmMyDeaths++;
                RecordTdmPoint(false);
            }
            else if (isFfa)
            {
                _ffaDeaths++;
            }

            float delay = isTdm ? TdmRespawnSeconds.Value : isFfa ? FfaRespawnSeconds.Value : RespawnDelaySeconds.Value;
            _respawnOverlayUntil = now + delay;
            _invulnUntil = now + delay + 2.5f;
            _pendingPostRespawnCleanAt = now + 0.25f;
            _pendingPostShieldCleanAt = now + 1.0f;

            // Completely clear ALL health effects (fractures, bleeds, pain, contusion, tunnel vision, tremor) safely without corrupting shader timers!
            ClearAllHealthAndVisualEffects(player);

            // Cancel any in-progress reload/shell-loading animation BEFORE topping off & teleporting so reloads never carry over!
            CancelActiveReload(player);
            if (isArenaLoop) RepairAllArmor(player, 1.0f);
            TopOffActiveWeapon(player, 1.0f);
            RestoreStamina(player, 1.0f);
            CancelActiveReload(player);

            if (_hasInitialSpawn)
            {
                try
                {
                    // Slight +0.15m lift prevents floor clipping / landing fall-damage fracture on teleport
                    player.Teleport(_initialSpawnPos + Vector3.up * 0.15f, true);
                }
                catch (Exception ex)
                {
                    Log.LogWarning($"[{PluginName}] Respawn teleport warning: {ex.Message}");
                }
            }

            // Re-clear any fracture/bleed that might have triggered on the teleport landing frame
            ClearAllHealthAndVisualEffects(player);

            string leftLabel = hasUnlimited ? "Unlimited" : $"{Math.Max(0, totalAllowed - _respawnsUsed)} left";
            string title = isTdm ? "TDM RESPAWN!" : isFfa ? "FFA RESPAWN!" : "ARENA RESPAWN!";
            ShowBanner(title, $"Shield {delay + 2.5f:0.#}s (F8 to drop early) | {leftLabel}", new Color(0.25f, 0.95f, 1f));
            Log.LogInfo($"[{PluginName}] Arena Respawn triggered (Mode={ModePreset.Value}, used={_respawnsUsed}, shield={delay + 2.5f:0.#}s).");
            return true;
        }

        // ============================================================
        // Health / Armor / Stamina / Mag Utility Helpers
        // ============================================================
        private void TickHealthRegen(Player player)
        {
            if (Time.time < _nextRegenTick) return;
            _nextRegenTick = Time.time + 0.5f;

            bool streakRegen = Time.time < _streakRegenUntil;
            bool passiveRegen = EnablePassiveHpRegen.Value && (Time.time - _lastDamagedTime >= 5f);

            if (!streakRegen && !passiveRegen) return;

            float amount = (streakRegen ? 6f : 0f) + (passiveRegen ? 3f : 0f);
            HealPlayer(player, amount);
        }

        private static void FullRestorePlayer(Player player)
        {
            if (player == null) return;
            ClearAllHealthAndVisualEffects(player);
            RepairAllArmor(player, 1.0f);
            TopOffActiveWeapon(player, 1.0f);
            RestoreStamina(player, 1.0f);
        }

        private static void ClearAllHealthAndVisualEffects(Player player)
        {
            if (player == null) return;
            try
            {
                var ahc = player.ActiveHealthController;
                if (ahc != null)
                {
                    // 1. ForceRemove EVERY active & residual health effect (Fracture, Pain, Contusion, Stun, TunnelVision, Tremor, Bleeds, Exhaustion, etc.)
                    //    Calling ForceRemove() natively triggers EffectsController.OnEffectRemoved without corrupting post-process shader timers (zero screen flicker!).
                    if (ahc.Effects != null && ahc.Effects.Count > 0)
                    {
                        var snapshot = new List<ActiveHealthController.Effect>(ahc.Effects);
                        for (int i = 0; i < snapshot.Count; i++)
                        {
                            try { snapshot[i]?.ForceRemove(); } catch { }
                        }
                    }

                    // 2. Restore full health & remove fractures/bleeds/negative effects across ALL body parts INCLUDING EBodyPart.Common!
                    ahc.RestoreFullHealth();
                    for (int i = 0; i < HealableBodyParts.Length; i++)
                    {
                        try
                        {
                            ahc.FullRestoreBodyPart(HealableBodyParts[i]);
                            ahc.RemoveNegativeEffects(HealableBodyParts[i]);
                            ahc.RemoveBleedingEffects(HealableBodyParts[i]);
                        }
                        catch { }
                    }
                    try { ahc.RemoveNegativeEffects(EBodyPart.Common); } catch { }
                    try { ahc.RemoveIntoxication(); } catch { }
                    try { ahc.RemoveMedEffect(); } catch { }
                    try { ahc.ChangeEnergy(100f); } catch { }
                    try { ahc.ChangeHydration(100f); } catch { }

                    // 3. Second pass on ahc.Effects in case RestoreFullHealth spawned a FreshWound/Pain residue
                    if (ahc.Effects != null && ahc.Effects.Count > 0)
                    {
                        var snapshot2 = new List<ActiveHealthController.Effect>(ahc.Effects);
                        for (int i = 0; i < snapshot2.Count; i++)
                        {
                            try { snapshot2[i]?.ForceRemove(); } catch { }
                        }
                    }
                }
            }
            catch { }

            // 4. Gently fade screen blood drops via native BloodOnScreen.FadeDrops() ONLY (never mutate raw shader floats or accumulators -> zero flicker!)
            if (!Application.isBatchMode)
            {
                try
                {
                    var cam = Camera.main;
                    var blood = cam != null ? cam.GetComponent<BloodOnScreen>() : null;
                    if (blood != null)
                    {
                        blood.FadeDrops();
                    }
                }
                catch { }
            }
        }

        private static void HealPlayer(Player player, float totalAmount)
        {
            var ahc = player?.ActiveHealthController;
            if (ahc == null || totalAmount <= 0f) return;

            try
            {
                float perPart = totalAmount / HealableBodyParts.Length;
                for (int i = 0; i < HealableBodyParts.Length; i++)
                {
                    var part = HealableBodyParts[i];
                    if (_getBodyPartHealthMethod != null)
                    {
                        var val = (ValueStruct)_getBodyPartHealthMethod.Invoke(ahc, new object[] { part, false });
                        if (val.Current <= 0f)
                        {
                            ahc.RestoreBodyPart(part, 0f);
                        }
                        if (val.Current < val.Maximum)
                        {
                            float heal = Math.Min(val.Maximum - val.Current, Math.Max(perPart, totalAmount * 0.35f));
                            ahc.ChangeHealth(part, heal, default(DamageInfo));
                        }
                    }
                    else
                    {
                        ahc.ChangeHealth(part, perPart, default(DamageInfo));
                    }
                }
            }
            catch { }
        }

        private static void RemoveBleedsAndHeal(Player player, float amount)
        {
            var ahc = player?.ActiveHealthController;
            if (ahc == null) return;
            try
            {
                for (int i = 0; i < HealableBodyParts.Length; i++)
                {
                    ahc.RemoveBleedingEffects(HealableBodyParts[i]);
                }
            }
            catch { }
            HealPlayer(player, amount);
        }

        private static void RepairAllArmor(Player player, float fraction)
        {
            if (player?.InventoryController?.Inventory == null || fraction <= 0f) return;
            try
            {
                foreach (var item in player.InventoryController.Inventory.AllRealPlayerItems)
                {
                    if (item == null) continue;
                    var armor = item.GetItemComponent<ArmorComponent>();
                    if (armor?.Repairable != null && armor.Repairable.MaxDurability > 0f)
                    {
                        float add = armor.Repairable.MaxDurability * fraction;
                        armor.Repairable.Durability = Math.Min(armor.Repairable.MaxDurability, armor.Repairable.Durability + add);
                    }
                }
            }
            catch { }
        }

        private static void RestoreStamina(Player player, float fraction)
        {
            if (player?.Physical == null || _staminaField == null || _staminaCurrentField == null) return;
            try
            {
                RestoreSingleStamina(_staminaField.GetValue(player.Physical), fraction);
                if (_handsStaminaField != null)
                {
                    RestoreSingleStamina(_handsStaminaField.GetValue(player.Physical), fraction);
                }
            }
            catch { }
        }

        private static void RestoreSingleStamina(object stamObj, float fraction)
        {
            if (stamObj == null) return;
            float maxCap = 100f;
            if (_staminaTotalCapProp != null)
            {
                var capObj = _staminaTotalCapProp.GetValue(stamObj);
                if (capObj != null)
                {
                    var valProp = capObj.GetType().GetProperty("Value");
                    if (valProp != null && valProp.GetValue(capObj) is float f && f > 1f)
                    {
                        maxCap = f;
                    }
                }
            }
            float cur = (float)_staminaCurrentField.GetValue(stamObj);
            float next = Math.Min(maxCap, cur + maxCap * fraction);
            _staminaCurrentField.SetValue(stamObj, next);
        }

        private static void TopOffActiveWeapon(Player player, float fraction)
        {
            var weapon = player?.InventoryController?.ItemInHands as Weapon;
            if (weapon == null) return;
            TopOffWeaponMagazine(player, weapon, fraction, null);
        }

        private static void TopOffWeaponMagazine(Player player, Weapon weapon, float fraction, string fallbackAmmoTpl)
        {
            if (weapon == null || fraction <= 0f) return;
            try
            {
                var mag = weapon.GetCurrentMagazine();
                if (mag == null || mag.Cartridges == null) return;

                int missing = mag.MaxCount - mag.Count;
                if (missing <= 0) return;

                int toAdd = Math.Max(1, Mathf.CeilToInt(missing * fraction));
                toAdd = Math.Min(toAdd, missing);

                string ammoTpl = null;
                var firstAmmo = mag.FirstRealAmmo();
                if (firstAmmo != null) ammoTpl = firstAmmo.TemplateId;
                if (string.IsNullOrEmpty(ammoTpl)) ammoTpl = fallbackAmmoTpl;
                if (string.IsNullOrEmpty(ammoTpl)) ammoTpl = weapon.Template?.DefAmmoTemplate?.StringId;
                if (string.IsNullOrEmpty(ammoTpl)) return;

                var factory = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance : null;
                if (factory == null) return;

                var ammoItem = factory.CreateItem(MongoID.Generate(), ammoTpl, null) as Ammo;
                if (ammoItem == null) return;

                ammoItem.StackObjectsCount = toAdd;
                mag.Cartridges.Add(ammoItem, false);
            }
            catch { }
        }

        private static string GetActiveWeaponName(Player player)
        {
            try
            {
                var w = player?.InventoryController?.ItemInHands;
                if (w != null)
                {
                    string shortName = w.ShortName?.Localized();
                    if (!string.IsNullOrEmpty(shortName)) return shortName;
                }
            }
            catch { }
            return "Weapon";
        }

        // ============================================================
        // Harmony Patches
        // ============================================================
        private static bool ApplyDamageInfo_Prefix(Player __instance, ref DamageInfo damageInfo, EBodyPart bodyPartType)
        {
            var inst = Instance;
            if (inst == null || !inst.Enabled.Value || __instance == null) return true;

            try
            {
                // Respawn Invulnerability shield (strict realtimeSinceStartup expiry — NEVER sticks!)
                if (__instance.IsYourPlayer && Time.realtimeSinceStartup < inst._invulnUntil)
                {
                    return false;
                }

                var attacker = damageInfo.Player?.iPlayer;
                bool attackerIsLocal = attacker != null && attacker.IsYourPlayer;

                // TDM Friendly Fire protection: ONLY blocks true friendly-team hits in TeamDeathmatch once player side is locked!
                // NEVER blocks enemy-vs-enemy, Scavs, or any bot in FreeForAll / WaveSurvival / GunGame / FreePlay.
                if (inst.ModePreset.Value == ArcadeModePreset.TeamDeathmatch
                    && !inst.TdmFriendlyFire.Value
                    && inst._tdmSideLocked
                    && attacker != null
                    && attacker != (IPlayer)__instance
                    && attacker.Side == inst._tdmFriendlySide
                    && __instance.Side == inst._tdmFriendlySide)
                {
                    return false;
                }

                if (attackerIsLocal && !__instance.IsYourPlayer && damageInfo.Damage > 0f)
                {
                    float mult = 1.0f;
                    int gc = inst.GetPerkStacks(PerkId.GlassCannon);
                    if (gc > 0) mult += 0.30f * gc;

                    int sharp = inst.GetPerkStacks(PerkId.Sharpshooter);
                    if (sharp > 0 && bodyPartType == EBodyPart.Head) mult += 0.40f * sharp;

                    if (Time.time < inst._overdriveUntil) mult += 0.25f;

                    if (Math.Abs(mult - 1.0f) > 0.001f)
                    {
                        damageInfo.Damage *= mult;
                    }
                }

                if (__instance.IsYourPlayer && damageInfo.Damage > 0f)
                {
                    float incMult = 1.0f;
                    int gc = inst.GetPerkStacks(PerkId.GlassCannon);
                    if (gc > 0) incMult += 0.25f * gc;

                    int jug = inst.GetPerkStacks(PerkId.Juggernaut);
                    if (jug > 0) incMult *= Math.Max(0.40f, 1.0f - 0.20f * jug);

                    if (Math.Abs(incMult - 1.0f) > 0.001f)
                    {
                        damageInfo.Damage *= incMult;
                    }
                }
            }
            catch { }

            return true;
        }

        private static void ApplyDamageInfo_Postfix(Player __instance, DamageInfo damageInfo, EBodyPart bodyPartType, float absorbed)
        {
            var inst = Instance;
            if (inst == null || !inst.Enabled.Value || __instance == null) return;

            try
            {
                if (__instance.IsYourPlayer && damageInfo.Damage > 0.1f)
                {
                    inst._lastDamagedTime = Time.time;
                }

                var attacker = damageInfo.Player?.iPlayer;
                if (attacker != null && attacker.IsYourPlayer && !__instance.IsYourPlayer)
                {
                    inst._lastHitByLocal[__instance.Id] = new LastHitInfo
                    {
                        Time = Time.time,
                        BodyPart = bodyPartType,
                        WeaponName = damageInfo.Weapon?.ShortName?.Localized() ?? ""
                    };

                    if (!Application.isBatchMode)
                    {
                        bool isHeadshot = bodyPartType == EBodyPart.Head;
                        bool isArmor = !isHeadshot && (absorbed > 0.5f || damageInfo.BlockedBy != null || damageInfo.DeflectedBy != null);

                        if (inst.EnableHitmarkers.Value)
                        {
                            inst.TriggerHitmarker(isHeadshot, isArmor);
                        }

                        if (inst.EnableDamageNumbers.Value && (damageInfo.Damage > 0.5f || absorbed > 0.5f))
                        {
                            float shown = damageInfo.Damage > 0.5f ? damageInfo.Damage : absorbed;
                            var pos = damageInfo.HitPoint != Vector3.zero ? damageInfo.HitPoint : __instance.Position + Vector3.up * 1.4f;
                            inst._damageNumbers.Add(new FloatingDamageItem
                            {
                                WorldPos = pos + Vector3.up * 0.15f,
                                Text = isHeadshot ? $"{shown:0}!" : $"{shown:0}",
                                Color = isHeadshot ? new Color(1f, 0.28f, 0.28f) : isArmor ? new Color(0.35f, 0.85f, 1f) : Color.white,
                                CreatedAt = Time.time,
                                Duration = 0.95f
                            });
                            if (inst._damageNumbers.Count > 28) inst._damageNumbers.RemoveAt(0);
                        }
                    }
                }
            }
            catch { }
        }

        private static void OnDead_Postfix(Player __instance, EDamageType damageType)
        {
            var inst = Instance;
            if (inst == null || !inst.Enabled.Value || __instance == null || __instance.IsYourPlayer) return;

            try
            {
                // Track TDM team scores for ALL bot/player eliminations (works on Solo, Host, AND Fika Client!)
                if (inst.ModePreset.Value == ArcadeModePreset.TeamDeathmatch)
                {
                    bool victimWasFriendly = __instance.Side == inst._tdmFriendlySide;
                    inst.RecordTdmPoint(!victimWasFriendly);
                }

                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var localPlayer = gw?.MainPlayer;
                if (localPlayer == null) return;

                if (inst._lastHitByLocal.TryGetValue(__instance.Id, out var info) && Time.time - info.Time <= 6.0f)
                {
                    inst.HandleLocalPlayerKill(localPlayer, __instance);
                }
            }
            catch (Exception ex)
            {
                Log?.LogWarning($"[{PluginName}] OnDead handler warning: {ex.Message}");
            }
        }

        private static bool BotsGroup_AddEnemy_Prefix(BotsGroup __instance, IPlayer person)
        {
            var inst = Instance;
            if (inst == null || !inst.Enabled.Value || inst.ModePreset.Value != ArcadeModePreset.TeamDeathmatch) return true;
            if (__instance == null || person == null) return true;

            bool grpFriendly = __instance.Side == inst._tdmFriendlySide;
            bool personFriendly = person.Side == inst._tdmFriendlySide;
            if (grpFriendly == personFriendly)
            {
                return false;
            }
            return true;
        }

        private static bool BotsGroup_CheckAndAddEnemy_Prefix(BotsGroup __instance, IPlayer player, ref bool __result)
        {
            var inst = Instance;
            if (inst == null || !inst.Enabled.Value || inst.ModePreset.Value != ArcadeModePreset.TeamDeathmatch) return true;
            if (__instance == null || player == null) return true;

            bool grpFriendly = __instance.Side == inst._tdmFriendlySide;
            bool playerFriendly = player.Side == inst._tdmFriendlySide;
            if (grpFriendly == playerFriendly)
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static bool ActiveHealthController_ApplyDamage_Prefix(ActiveHealthController __instance, EBodyPart bodyPart, float damage, DamageInfo damageInfo, ref float __result)
        {
            var inst = Instance;
            if (inst == null || !inst.Enabled.Value || __instance?.Player == null || !__instance.Player.IsYourPlayer) return true;
            if (damage <= 0f) return true;

            try
            {
                if (Time.realtimeSinceStartup < inst._invulnUntil)
                {
                    __result = 0f;
                    return false;
                }

                // Pre-lethal interception: catch fatal hits BEFORE Head/Chest/Common HP reaches 0 so Fika NEVER desyncs alive state!
                if (_getBodyPartHealthMethod != null)
                {
                    bool lethal = false;
                    if (bodyPart == EBodyPart.Head || bodyPart == EBodyPart.Chest)
                    {
                        var partVal = (ValueStruct)_getBodyPartHealthMethod.Invoke(__instance, new object[] { bodyPart, false });
                        if (partVal.Current - damage <= 1.0f) lethal = true;
                    }
                    if (!lethal)
                    {
                        var commonVal = (ValueStruct)_getBodyPartHealthMethod.Invoke(__instance, new object[] { EBodyPart.Common, false });
                        if (commonVal.Current - damage <= 1.0f) lethal = true;
                    }

                    if (lethal && inst.TryTriggerArenaRespawn(__instance))
                    {
                        __result = 0f;
                        return false;
                    }
                }
            }
            catch { }

            return true;
        }

        private static bool ActiveHealthController_TryApplySideEffects_Prefix(ActiveHealthController __instance, ref bool __result)
        {
            var inst = Instance;
            if (inst == null || !inst.Enabled.Value || __instance?.Player == null || !__instance.Player.IsYourPlayer) return true;

            // Prevent fractures, bleeds, pain, or contusions from applying during respawn/teleport shield!
            if (Time.realtimeSinceStartup < inst._invulnUntil)
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static bool ActiveHealthController_Kill_Prefix(ActiveHealthController __instance, EDamageType damageType)
        {
            var inst = Instance;
            if (inst == null || !inst.Enabled.Value) return true;

            try
            {
                if (inst.TryTriggerArenaRespawn(__instance))
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                Log?.LogWarning($"[{PluginName}] Respawn hook warning: {ex.Message}");
            }
            return true;
        }

        private static void Weapon_AllowMalfunction_Postfix(ref bool __result)
        {
            var inst = Instance;
            if (inst != null && inst.Enabled.Value && inst.EnableNoWeaponJams.Value)
            {
                __result = false;
            }
        }

        // ============================================================
        // Optional Hitmarker Audio & Visual Helpers
        // ============================================================
        private void TriggerHitmarker(bool isHeadshot, bool isArmor)
        {
            _hitmarkerUntil = Time.time + (isHeadshot ? 0.20f : 0.13f);
            _hitmarkerBig = isHeadshot;
            _hitmarkerColor = isHeadshot ? new Color(1f, 0.2f, 0.2f) : isArmor ? new Color(0.3f, 0.85f, 1f) : Color.white;

            try
            {
                EnsureAudio();
                if (_audioSource != null)
                {
                    _audioSource.PlayOneShot(isHeadshot ? _headshotClip : _tickClip, isHeadshot ? 0.45f : 0.30f);
                }
            }
            catch { }
        }

        private void EnsureAudio()
        {
            if (_audioSource == null)
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
                _audioSource.playOnAwake = false;
                _audioSource.spatialBlend = 0f;
            }
            if (_tickClip == null)
            {
                _tickClip = CreateToneClip("ArcadeHitTick", 1450f, 0.045f);
            }
            if (_headshotClip == null)
            {
                _headshotClip = CreateToneClip("ArcadeHeadDing", 2150f, 0.095f);
            }
        }

        private static AudioClip CreateToneClip(string name, float freqHz, float durationSec)
        {
            const int sampleRate = 22050;
            int samples = Math.Max(64, (int)(sampleRate * durationSec));
            var data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                float env = 1f - (i / (float)samples);
                data[i] = Mathf.Sin(2f * Mathf.PI * freqHz * t) * env * env * 0.6f;
            }
            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void ShowBanner(string title, string sub, Color color)
        {
            _bannerTitle = title;
            _bannerSub = sub;
            _bannerColor = color;
            _bannerUntil = Time.time + 4.0f;
        }

        private void PruneVisualQueues()
        {
            for (int i = _damageNumbers.Count - 1; i >= 0; i--)
            {
                if (Time.time - _damageNumbers[i].CreatedAt >= _damageNumbers[i].Duration)
                {
                    _damageNumbers.RemoveAt(i);
                }
            }
            for (int i = _killfeed.Count - 1; i >= 0; i--)
            {
                if (Time.time - _killfeed[i].CreatedAt >= 6.0f)
                {
                    _killfeed.RemoveAt(i);
                }
            }
        }

        // ============================================================
        // OnGUI Rendering (100% Skipped in Headless Batch Mode)
        // ============================================================
        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _solidTex = new Texture2D(1, 1);
            _solidTex.SetPixel(0, 0, Color.white);
            _solidTex.Apply();

            _hudBoxStyle = new GUIStyle(GUI.skin.box);
            _hudBoxStyle.normal.background = MakeTintTex(new Color(0.06f, 0.08f, 0.11f, 0.72f));

            _hudTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold
            };
            _hudTitleStyle.normal.textColor = new Color(1f, 0.8f, 0.25f);

            _hudTextStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                wordWrap = true
            };
            _hudTextStyle.normal.textColor = new Color(0.93f, 0.95f, 0.98f);

            _bannerTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 30,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };

            _bannerSubStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _bannerSubStyle.normal.textColor = Color.white;

            _dmgStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };

            _killfeedStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight
            };

            _cardTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperCenter
            };
            _cardTitleStyle.normal.textColor = new Color(0.85f, 0.65f, 1f);

            _cardDescStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                wordWrap = true,
                alignment = TextAnchor.UpperCenter
            };
            _cardDescStyle.normal.textColor = new Color(0.92f, 0.94f, 0.97f);

            _scoreBlueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight
            };
            _scoreBlueStyle.normal.textColor = new Color(0.32f, 0.82f, 1f);

            _scoreRedStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            _scoreRedStyle.normal.textColor = new Color(1f, 0.35f, 0.35f);

            _allyTagStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            _allyTagStyle.normal.textColor = new Color(0.35f, 0.88f, 1f, 0.92f);
        }

        private static Texture2D MakeTintTex(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private void OnGUI()
        {
            if (Application.isBatchMode || !Enabled.Value || !_inRaid) return;
            EnsureStyles();

            float scale = Mathf.Clamp(HudScale.Value, 0.75f, 1.5f);
            var prevMatrix = GUI.matrix;
            if (Math.Abs(scale - 1f) > 0.01f)
            {
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            }

            float w = Screen.width / scale;
            float h = Screen.height / scale;

            if (ShowTopLeftHud.Value)
            {
                DrawTopLeftHud();
            }

            if (ShowTopCenterHud.Value)
            {
                if (ModePreset.Value == ArcadeModePreset.TeamDeathmatch)
                {
                    DrawTdmScoreboard(w);
                }
                else if (ModePreset.Value == ArcadeModePreset.FreeForAll)
                {
                    DrawFfaScoreboard(w);
                }
                DrawBanner(w);
            }

            if (Time.time < _ammoToastUntil && !string.IsNullOrEmpty(_ammoToastText))
            {
                DrawAmmoToast(w, h);
            }

            if (ModePreset.Value == ArcadeModePreset.TeamDeathmatch && TdmShowAllyMarkers.Value)
            {
                DrawTdmAllyMarkers(scale);
            }

            DrawRespawnOverlay(w, h);
            DrawPerkDraftOverlay(w, h);

            if (EnableHitmarkers.Value && Time.time < _hitmarkerUntil)
            {
                DrawHitmarker(w * 0.5f, h * 0.5f);
            }

            if (EnableDamageNumbers.Value && _damageNumbers.Count > 0)
            {
                DrawDamageNumbers(scale);
            }

            if (EnableKillfeed.Value && _killfeed.Count > 0)
            {
                DrawKillfeed(w);
            }

            GUI.matrix = prevMatrix;
        }

        private void DrawTopLeftHud()
        {
            var lines = new List<string>(8);
            if (ModePreset.Value == ArcadeModePreset.WaveSurvival)
            {
                if (_inIntermission)
                {
                    float left = Math.Max(0f, _intermissionEndTime - Time.time);
                    lines.Add($"WAVE {_currentWave + 1} INCOMING: {left:0.0}s");
                }
                else
                {
                    int alive = _trackedWorld != null ? CountAliveAi(_trackedWorld, GetBotSpawner()) : 0;
                    lines.Add($"WAVE {_currentWave}" + (_isBossWave ? " [BOSS]" : "") + $"  |  Hostiles: {alive}");
                }
            }
            else if (ModePreset.Value == ArcadeModePreset.TeamDeathmatch)
            {
                string teamLabel = _tdmFriendlySide == EPlayerSide.Bear ? "BEAR" : "USEC";
                string goalLabel = IsInfiniteMatchActive() ? "INFINITE" : TdmScoreLimit.Value.ToString();
                lines.Add($"TDM ROUND {_tdmRound} ({teamLabel})  |  Goal: {goalLabel}");
                lines.Add($"K / D: {_totalKills} / {_tdmMyDeaths}   Streak: {_streakKills}" + (Time.time < _overdriveUntil ? $"   [OVERDRIVE {_overdriveUntil - Time.time:0}s]" : ""));
            }
            else if (ModePreset.Value == ArcadeModePreset.FreeForAll)
            {
                string goalLabel = IsInfiniteMatchActive() ? "INFINITE" : FfaScoreLimit.Value.ToString();
                lines.Add($"FFA ROUND {_ffaRound}  |  Goal: {goalLabel}");
                lines.Add($"K / D: {_ffaKills} / {_ffaDeaths}   Streak: {_streakKills}" + (Time.time < _overdriveUntil ? $"   [OVERDRIVE {_overdriveUntil - Time.time:0}s]" : ""));
            }
            else if (ModePreset.Value == ArcadeModePreset.GunGame)
            {
                if (_gunGameWon)
                {
                    lines.Add("GUN GAME: VICTORY!");
                }
                else
                {
                    var t = GunGameTiers[Mathf.Clamp(_gunGameTier, 0, GunGameTiers.Length - 1)];
                    lines.Add($"{t.Label} ({_gunGameKillsInTier}/{GunGameKillsPerTier.Value})");
                }
            }
            else
            {
                lines.Add("FREE PLAY ARCADE");
            }

            if (ModePreset.Value != ArcadeModePreset.TeamDeathmatch && ModePreset.Value != ArcadeModePreset.FreeForAll)
            {
                lines.Add($"Kills: {_totalKills}   Streak: {_streakKills}" + (Time.time < _overdriveUntil ? $"   [OVERDRIVE {_overdriveUntil - Time.time:0}s]" : ""));
            }

            if (EnableArenaRespawn.Value || ModePreset.Value == ArcadeModePreset.TeamDeathmatch || ModePreset.Value == ArcadeModePreset.FreeForAll)
            {
                string rStr = (ModePreset.Value == ArcadeModePreset.TeamDeathmatch || ModePreset.Value == ArcadeModePreset.FreeForAll || MaxRespawns.Value == 0)
                    ? "Unlimited"
                    : $"{Math.Max(0, MaxRespawns.Value + _bonusRespawns - _respawnsUsed)}";
                float shieldLeft = _invulnUntil - Time.realtimeSinceStartup;
                lines.Add($"Respawns Left: {rStr}" + (shieldLeft > 0f ? $"   [SHIELD {shieldLeft:0.0}s]" : ""));
            }

            if (InfiniteBackupAmmo.Value)
            {
                lines.Add("Backup Ammo (In-Place): INFINITE");
            }
            else if (ReserveMagMultiplier.Value > 1)
            {
                lines.Add($"Backup Ammo ({ReserveMagMultiplier.Value}x In-Place): {GetTotalRemainingMagCharges()} refills left");
            }

            if (_perkStacks.Count > 0)
            {
                var pParts = new List<string>(_perkStacks.Count);
                foreach (var kv in _perkStacks)
                {
                    pParts.Add($"{kv.Key} x{kv.Value}");
                }
                lines.Add("Perks: " + string.Join(", ", pParts));
            }

            float boxH = 34f + lines.Count * 20f;
            var rect = new Rect(16f, 16f, 340f, boxH);
            GUI.Box(rect, GUIContent.none, _hudBoxStyle);
            GUI.Label(new Rect(26f, 22f, 320f, 22f), "SPT ARCADE", _hudTitleStyle);

            float y = 44f;
            for (int i = 0; i < lines.Count; i++)
            {
                GUI.Label(new Rect(26f, y, 320f, 20f), lines[i], _hudTextStyle);
                y += 20f;
            }
        }

        private void DrawBanner(float w)
        {
            if (Time.time >= _bannerUntil || string.IsNullOrEmpty(_bannerTitle)) return;

            float alpha = Mathf.Clamp01((_bannerUntil - Time.time) / 0.7f);
            var prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);

            _bannerTitleStyle.normal.textColor = _bannerColor;
            GUI.Label(new Rect(0f, 74f, w, 40f), _bannerTitle, _bannerTitleStyle);
            if (!string.IsNullOrEmpty(_bannerSub))
            {
                GUI.Label(new Rect(0f, 112f, w, 26f), _bannerSub, _bannerSubStyle);
            }

            GUI.color = prev;
        }

        private void DrawRespawnOverlay(float w, float h)
        {
            if (Time.realtimeSinceStartup >= _respawnOverlayUntil) return;
            float left = Math.Max(0f, _respawnOverlayUntil - Time.realtimeSinceStartup);

            var rect = new Rect(w * 0.5f - 220f, h * 0.35f, 440f, 92f);
            GUI.Box(rect, GUIContent.none, _hudBoxStyle);
            _bannerTitleStyle.normal.textColor = new Color(0.3f, 0.95f, 1f);
            GUI.Label(new Rect(rect.x, rect.y + 10f, rect.width, 40f), $"RESPAWNING IN {left:0.0}s", _bannerTitleStyle);
            GUI.Label(new Rect(rect.x, rect.y + 54f, rect.width, 26f), "Invulnerability shield active — gear & ammo restored!", _bannerSubStyle);
        }

        private void DrawPerkDraftOverlay(float w, float h)
        {
            if (_pendingPerkChoices == null) return;

            float cardW = 220f;
            float cardH = 115f;
            float gap = 16f;
            float totalW = cardW * 3f + gap * 2f;
            float startX = (w - totalW) * 0.5f;
            float y = h - cardH - 36f;

            GUI.Label(new Rect(startX, y - 28f, totalW, 24f), "CHOOSE A ROGUELITE PERK (PRESS 1, 2, OR 3)", _bannerSubStyle);

            for (int i = 0; i < _pendingPerkChoices.Length; i++)
            {
                var p = _pendingPerkChoices[i];
                var r = new Rect(startX + i * (cardW + gap), y, cardW, cardH);
                GUI.Box(r, GUIContent.none, _hudBoxStyle);
                GUI.Label(new Rect(r.x + 8f, r.y + 10f, r.width - 16f, 24f), $"[{i + 1}] {p.Name}", _cardTitleStyle);
                GUI.Label(new Rect(r.x + 10f, r.y + 42f, r.width - 20f, 64f), p.Description, _cardDescStyle);
            }
        }

        private void DrawHitmarker(float cx, float cy)
        {
            float size = _hitmarkerBig ? 14f : 10f;
            float gap = 5f;
            var prev = GUI.color;
            GUI.color = _hitmarkerColor;

            // Four short diagonal-style ticks around crosshair center
            for (int i = 0; i < (int)size; i++)
            {
                float d = gap + i;
                GUI.DrawTexture(new Rect(cx - d, cy - d, 2f, 2f), _solidTex);
                GUI.DrawTexture(new Rect(cx + d, cy - d, 2f, 2f), _solidTex);
                GUI.DrawTexture(new Rect(cx - d, cy + d, 2f, 2f), _solidTex);
                GUI.DrawTexture(new Rect(cx + d, cy + d, 2f, 2f), _solidTex);
            }
            GUI.color = prev;
        }

        private void DrawDamageNumbers(float scale)
        {
            var cam = Camera.main;
            if (cam == null) return;

            for (int i = 0; i < _damageNumbers.Count; i++)
            {
                var item = _damageNumbers[i];
                float age = Time.time - item.CreatedAt;
                float t = Mathf.Clamp01(age / item.Duration);
                Vector3 wp = item.WorldPos + Vector3.up * (t * 0.65f);
                Vector3 sp = cam.WorldToScreenPoint(wp);
                if (sp.z <= 0f) continue;

                float x = sp.x / scale;
                float y = (Screen.height - sp.y) / scale;
                _dmgStyle.normal.textColor = new Color(item.Color.r, item.Color.g, item.Color.b, 1f - t);
                GUI.Label(new Rect(x - 36f, y - 14f, 72f, 28f), item.Text, _dmgStyle);
            }
        }

        private void DrawKillfeed(float w)
        {
            float y = 18f;
            for (int i = _killfeed.Count - 1; i >= 0; i--)
            {
                var kf = _killfeed[i];
                float alpha = Mathf.Clamp01((6.0f - (Time.time - kf.CreatedAt)) / 1.5f);
                _killfeedStyle.normal.textColor = new Color(kf.Color.r, kf.Color.g, kf.Color.b, alpha);
                GUI.Label(new Rect(w - 420f, y, 404f, 22f), kf.Text, _killfeedStyle);
                y += 22f;
            }
        }

        private void DrawTdmScoreboard(float w)
        {
            float boxW = 330f;
            float boxH = 44f;
            float x = (w - boxW) * 0.5f;
            GUI.Box(new Rect(x, 12f, boxW, boxH), GUIContent.none, _hudBoxStyle);

            string myTeam = _tdmFriendlySide == EPlayerSide.Bear ? "BEAR" : "USEC";
            string enTeam = _tdmFriendlySide == EPlayerSide.Bear ? "USEC" : "BEAR";

            GUI.Label(new Rect(x + 8f, 16f, 134f, 34f), $"{myTeam}  {_tdmMyScore}", _scoreBlueStyle);
            GUI.Label(new Rect(x + 142f, 18f, 46f, 30f), "VS", _bannerSubStyle);
            GUI.Label(new Rect(x + 188f, 16f, 134f, 34f), $"{_tdmEnemyScore}  {enTeam}", _scoreRedStyle);
        }

        private void DrawFfaScoreboard(float w)
        {
            float boxW = 360f;
            float boxH = 44f;
            float x = (w - boxW) * 0.5f;
            GUI.Box(new Rect(x, 12f, boxW, boxH), GUIContent.none, _hudBoxStyle);
            _bannerSubStyle.normal.textColor = new Color(1f, 0.72f, 0.25f);
            string goalPart = IsInfiniteMatchActive() ? "∞" : FfaScoreLimit.Value.ToString();
            GUI.Label(new Rect(x, 16f, boxW, 34f), $"FFA R{_ffaRound}   |   KILLS: {_ffaKills} / {goalPart}   |   D: {_ffaDeaths}", _bannerSubStyle);
            _bannerSubStyle.normal.textColor = Color.white;
        }

        private void DrawAmmoToast(float w, float h)
        {
            float alpha = Mathf.Clamp01((_ammoToastUntil - Time.time) / 0.6f);
            var prev = GUI.color;
            GUI.color = new Color(0.45f, 1f, 0.7f, alpha);
            GUI.Label(new Rect(0f, h - 185f, w, 26f), _ammoToastText, _bannerSubStyle);
            GUI.color = prev;
        }

        private void DrawTdmAllyMarkers(float scale)
        {
            var cam = Camera.main;
            if (cam == null || _trackedWorld?.AllAlivePlayersList == null) return;

            var camPos = cam.transform.position;
            var list = _trackedWorld.AllAlivePlayersList;
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p == null || p.IsYourPlayer || p.Side != _tdmFriendlySide) continue;
                if (p.HealthController == null || !p.HealthController.IsAlive) continue;

                float dist = Vector3.Distance(camPos, p.Position);
                if (dist > 65f) continue;

                Vector3 sp = cam.WorldToScreenPoint(p.Position + Vector3.up * 2.05f);
                if (sp.z <= 0f) continue;

                float x = sp.x / scale;
                float y = (Screen.height - sp.y) / scale;
                GUI.Label(new Rect(x - 36f, y - 12f, 72f, 22f), $"[ALLY] {dist:0}m", _allyTagStyle);
            }
        }
    }
}
