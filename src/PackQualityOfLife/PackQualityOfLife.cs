using System;
using System.Collections;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.Animations;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI;
using Fika.Core.Main.Components;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using HarmonyLib;
using SPT.Common.Http;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PackQualityOfLife
{
    public enum VrBulletTimeTrigger
    {
        DoubleTapLeftStick,
        DoubleTapRightStick,
        HoldButtonY,
        Disabled
    }

    public struct SoloTimeControlPacket : INetSerializable
    {
        public bool IsPaused;
        public float TargetTimeScale;
        public bool AllowMultiplayer;

        public void Serialize(NetDataWriter writer)
        {
            writer.Put(IsPaused);
            writer.Put(TargetTimeScale);
            writer.Put(AllowMultiplayer);
        }

        public void Deserialize(NetDataReader reader)
        {
            IsPaused = reader.GetBool();
            TargetTimeScale = reader.GetFloat();
            AllowMultiplayer = reader.AvailableBytes > 0 && reader.GetBool();
        }
    }

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class PackQualityOfLifePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.mrmcclean.packqol";
        public const string PluginName = "Pack Quality of Life (100% Repair + Solo Pause + Bullet Time)";
        public const string PluginVersion = "1.3.0";

        internal static PackQualityOfLifePlugin Instance;
        internal static ManualLogSource Log;

        private Harmony _harmony;

        // ---- 1. Perfect 100% Repair Config ----
        public ConfigEntry<bool> EnablePerfectRepair;

        // ---- 2. Solo-Lobby Raid Pause Config ----
        public ConfigEntry<bool> EnableSoloPause;
        public ConfigEntry<bool> AutoPauseOnEscapeMenu;
        public ConfigEntry<bool> EnableVrStickComboPause;
        public ConfigEntry<KeyboardShortcut> PauseHotkey;
        public ConfigEntry<bool> MuteAudioWhilePaused;
        public ConfigEntry<bool> ShowPauseBanner;

        // ---- 3. Bullet Time (Slow-Mo) Config ----
        public ConfigEntry<bool> EnableBulletTime;
        public ConfigEntry<bool> AutoDisableBulletTimeInMultiplayer;
        public ConfigEntry<bool> PlayerNormalSpeedMode;
        public ConfigEntry<float> PlayerSpeedMultiplier;
        public ConfigEntry<float> BulletTimeScale;
        public ConfigEntry<KeyboardShortcut> BulletTimeHotkey;
        public ConfigEntry<bool> BulletTimeHoldMode;
        public ConfigEntry<VrBulletTimeTrigger> VrBulletTimeBinding;
        public ConfigEntry<bool> UnlimitedBulletTime;
        public ConfigEntry<float> MaxFocusSeconds;
        public ConfigEntry<float> FocusRechargeRate;
        public ConfigEntry<float> FocusKillRefillSeconds;
        public ConfigEntry<bool> BulletTimeSoundEffects;
        public ConfigEntry<float> BulletTimeSoundVolume;
        public ConfigEntry<bool> ShowBulletTimeHud;

        // ---- Pause State ----
        internal static bool IsRaidPaused;
        private static bool _pausedByMenu;
        private static bool _pausedByManual;
        private static bool _inputCurrentlyIgnored;
        private static float _baseFixedDeltaTime = 0.02f;
        private static bool _capturedBaseFixedDt;
        private static DateTime _pauseStartUtc;
        private static TimeSpan _frozenPastTime;
        private static bool _hasFrozenPastTime;

        // ---- Bullet Time State ----
        internal static bool IsBulletTimeActive;
        private static bool _bulletTimeTriggeredBySelf;
        private static bool _bulletTimeActiveInMultiplayer;
        private static float _targetTimeScale = 1f;
        private static float _currentTimeScale = 1f;
        private static float _focusSeconds = 8f;
        private static double _accumulatedSlowTimeLossSec;
        private static float _lastBroadcastScale = 1f;

        // ---- Sandevistan (Player 100% Speed) Animator Tracking ----
        private static bool _sandevistanAnimatorsActive;
        private static Player _sandevistanPlayer;
        private static IAnimator _savedArmsAnim;
        private static AnimatorUpdateMode _savedArmsUpdateMode;
        private static IAnimator _savedBodyAnim;
        private static AnimatorUpdateMode _savedBodyUpdateMode;
        private static IAnimator _savedUbAnim;
        private static AnimatorUpdateMode _savedUbUpdateMode;

        // ---- Bullet Time Synthesized Audio ----
        private AudioSource _btAudioSource;
        private AudioClip _btEnterClip;
        private AudioClip _btExitClip;

        // ---- Toast State ----
        private static float _toastUntilRealtime;
        private static string _toastMessage = "";

        // ---- Fika Networking Bridge ----
        private static IFikaNetworkManager _fikaNet;
        private static bool _fikaHooked;

        // ---- Soft-Bound SteamVR Reflection (SPT-VR) ----
        private static bool _steamVrChecked;
        private static bool _steamVrAvailable;
        private static PropertyInfo _steamVrLeftClickProp;
        private static PropertyInfo _steamVrRightClickProp;
        private static PropertyInfo _steamVrButtonYProp;
        private static PropertyInfo _steamVrBoolStateProp;
        private static PropertyInfo _steamVrBoolStateDownProp;
        private static float _vrPauseHoldStart = -1f;
        private static bool _vrPauseConsumed;
        private static float _vrLastLeftStickTap = -10f;
        private static float _vrLastRightStickTap = -10f;
        private static float _vrButtonYHoldStart = -1f;
        private static bool _vrButtonYConsumed;

        // ---- Cached Reflection Fields ----
        private static FieldInfo _sliderDurabilitySliderField;
        private static FieldInfo _defaultRepairableField;
        private static FieldInfo _armorRepairItemsField;
        private static FieldInfo _armorInfoRepairableField;
        private static FieldInfo _gameTimerStartField;
        private static FieldInfo _gameTimerEscapeField;
        private static FieldInfo _gameDateTimeStatedRealField;
        private static FieldInfo _baseLocalGameDateTimeField;
        private static MethodInfo _gamePlayerOwnerSetIgnoreInput;

        // ---- Cached GUI Styles ----
        private GUIStyle _bannerBoxStyle;
        private GUIStyle _bannerTitleStyle;
        private GUIStyle _bannerSubStyle;
        private GUIStyle _toastStyle;
        private GUIStyle _btLabelStyle;
        private Texture2D _darkTex;
        private Texture2D _cyanTex;
        private Texture2D _barBgTex;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            const string secRepair = "1. Perfect 100% Repair";
            EnablePerfectRepair = Config.Bind(
                secRepair,
                "Enable Perfect 100% Repair",
                true,
                "Repairs guns, armor vests, helmets, and plates all the way to 100% max durability (including removing existing red max-durability loss) for both Traders and Repair Kits. Disable anytime for vanilla repair.");

            const string secPause = "2. Solo-Lobby Raid Pause";
            EnableSoloPause = Config.Bind(
                secPause,
                "Enable Solo-Lobby Pause",
                true,
                "Allow freezing/pausing the raid mid-raid (bots, physics, timer, stamina, bleeding, audio) when only 1 human player is in the lobby. Works in both Solo SPT and Fika Headless.");
            AutoPauseOnEscapeMenu = Config.Bind(
                secPause,
                "Auto-Pause On Escape Menu",
                true,
                "Automatically freeze the raid when you open the in-raid Escape/Pause menu (VR Menu button or Esc key) and auto-resume when you close it. Works with VR laser pointer clicks!");
            EnableVrStickComboPause = Config.Bind(
                secPause,
                "Enable VR Controller Combo (Hold L3+R3)",
                true,
                "In SPT-VR, click and hold BOTH thumbsticks (Left + Right joystick click) for 0.45s to pause/resume directly without opening a menu or touching the keyboard.");
            PauseHotkey = Config.Bind(
                secPause,
                "Pause Toggle Key",
                new KeyboardShortcut(KeyCode.F9),
                "Keyboard hotkey to pause/resume the raid when only 1 human player is in the lobby.");
            MuteAudioWhilePaused = Config.Bind(
                secPause,
                "Mute Audio While Paused",
                true,
                "Mute game audio while the raid is paused (client only).");
            ShowPauseBanner = Config.Bind(
                secPause,
                "Show Pause Banner",
                true,
                "Show a clean PAUSED banner at the top of the screen while frozen.");

            const string secBt = "3. Bullet Time (Slow-Mo)";
            EnableBulletTime = Config.Bind(
                secBt,
                "Enable Bullet Time",
                true,
                "Enable smooth Max Payne / Sandevistan / VR-safe Bullet Time slow motion (scales Time.fixedDeltaTime for silky 90+ FPS VR hand-tracking and syncs cleanly with Fika Headless).");
            AutoDisableBulletTimeInMultiplayer = Config.Bind(
                secBt,
                "Auto-Disable In 2+ Player Lobbies",
                true,
                "ON (default): Automatically disables and cancels Bullet Time whenever 2 or more human players are in the lobby (Solo + Fika Headless still works). Turn OFF to enable full Fika Co-op Multiplayer Bullet Time for all players in the lobby!");
            PlayerNormalSpeedMode = Config.Bind(
                secBt,
                "Player Normal Speed (Sandevistan Mode)",
                true,
                "ON: Keep your player moving, aiming, reloading, and firing at 100% real-time speed while bots, physics, and projectiles crawl in slow motion! (Awesome in both Desktop and VR.) OFF: Classic Max Payne slow-mo where everything slows down equally.");
            PlayerSpeedMultiplier = Config.Bind(
                secBt,
                "Player Speed In Sandevistan Mode",
                1.0f,
                new ConfigDescription("Your player speed during Bullet Time when Sandevistan Mode is ON (1.0 = 100% full real-time speed while the world is slowed).", new AcceptableValueRange<float>(0.50f, 1.0f)));
            BulletTimeScale = Config.Bind(
                secBt,
                "World Bullet Time Speed",
                0.35f,
                new ConfigDescription("World time scale during Bullet Time (0.35 = bots and world at 35% speed). Lower is slower.", new AcceptableValueRange<float>(0.10f, 0.85f)));
            BulletTimeHotkey = Config.Bind(
                secBt,
                "Bullet Time Key",
                new KeyboardShortcut(KeyCode.F8),
                "Keyboard/mouse key to trigger Bullet Time on Desktop/Arcade (e.g. F8, Mouse4, V).");
            BulletTimeHoldMode = Config.Bind(
                secBt,
                "Hold Mode (Desktop Key)",
                false,
                "If true, hold the Bullet Time Key for slow-mo and release to resume. If false (default), tap to toggle on/off.");
            VrBulletTimeBinding = Config.Bind(
                secBt,
                "VR Controller Trigger",
                VrBulletTimeTrigger.DoubleTapLeftStick,
                "In SPT-VR, controller gesture to toggle Bullet Time without touching the keyboard (DoubleTapLeftStick = quick double-click L3, DoubleTapRightStick = double-click R3, HoldButtonY = hold Y 0.35s).");
            UnlimitedBulletTime = Config.Bind(
                secBt,
                "Unlimited Bullet Time",
                false,
                "If true, Bullet Time never drains Focus and can stay active indefinitely.");
            MaxFocusSeconds = Config.Bind(
                secBt,
                "Max Focus Duration (Seconds)",
                8.0f,
                new ConfigDescription("Maximum real-time seconds of Bullet Time on a full Focus bar (when Unlimited is OFF).", new AcceptableValueRange<float>(2.0f, 30.0f)));
            FocusRechargeRate = Config.Bind(
                secBt,
                "Focus Recharge Rate",
                0.40f,
                new ConfigDescription("Focus seconds recharged per real-time second while at normal speed.", new AcceptableValueRange<float>(0.05f, 3.0f)));
            FocusKillRefillSeconds = Config.Bind(
                secBt,
                "Focus Refill On Kill (Seconds)",
                2.5f,
                new ConfigDescription("Bonus Focus seconds restored whenever you kill a bot/enemy (Max Payne style!).", new AcceptableValueRange<float>(0f, 15.0f)));
            BulletTimeSoundEffects = Config.Bind(
                secBt,
                "Enable Enter/Exit Sound Cue",
                true,
                "Play a subtle synthesized low-frequency time-warp whoosh when entering and exiting Bullet Time.");
            BulletTimeSoundVolume = Config.Bind(
                secBt,
                "Sound Cue Volume",
                0.35f,
                new ConfigDescription("Volume of the Bullet Time enter/exit sound cue.", new AcceptableValueRange<float>(0.05f, 1.0f)));
            ShowBulletTimeHud = Config.Bind(
                secBt,
                "Show Bullet Time Focus Bar",
                true,
                "Show a sleek bottom-center cyan Focus bar while Bullet Time is active or recharging (auto-hides when full).");

            _focusSeconds = MaxFocusSeconds.Value;

            EnablePerfectRepair.SettingChanged += (_, _) => PushPerfectRepairSettingToServer();
            EnableSoloPause.SettingChanged += (_, _) =>
            {
                if (!EnableSoloPause.Value && IsRaidPaused)
                {
                    _pausedByMenu = false;
                    _pausedByManual = false;
                    RequestSetPaused(false, broadcast: true);
                }
            };
            AutoPauseOnEscapeMenu.SettingChanged += (_, _) =>
            {
                if (!AutoPauseOnEscapeMenu.Value && _pausedByMenu)
                {
                    _pausedByMenu = false;
                    if (!_pausedByManual && IsRaidPaused)
                    {
                        RequestSetPaused(false, broadcast: true);
                    }
                }
            };
            EnableBulletTime.SettingChanged += (_, _) =>
            {
                if (!EnableBulletTime.Value && IsBulletTimeActive)
                {
                    SetBulletTimeActive(false, broadcast: true);
                }
            };
            AutoDisableBulletTimeInMultiplayer.SettingChanged += (_, _) =>
            {
                if (AutoDisableBulletTimeInMultiplayer.Value && IsBulletTimeActive && GetFikaHumanCount(out int h) && h > 1)
                {
                    SetBulletTimeActive(false, broadcast: true);
                }
            };
            PlayerNormalSpeedMode.SettingChanged += (_, _) =>
            {
                if (!PlayerNormalSpeedMode.Value)
                {
                    RestoreSandevistanAnimators();
                }
            };
            BulletTimeScale.SettingChanged += (_, _) =>
            {
                if (IsBulletTimeActive && !IsRaidPaused)
                {
                    _targetTimeScale = Mathf.Clamp(BulletTimeScale.Value, 0.10f, 0.85f);
                    BroadcastTimeState(false, _targetTimeScale, !AutoDisableBulletTimeInMultiplayer.Value);
                }
            };
            MaxFocusSeconds.SettingChanged += (_, _) =>
            {
                _focusSeconds = Mathf.Min(_focusSeconds, MaxFocusSeconds.Value);
            };

            InitReflection();
            ApplyPatches();
            TryHookFikaEvents();

            SceneManager.sceneUnloaded += OnSceneUnloaded;

            if (!Application.isBatchMode)
            {
                StartCoroutine(DelayedInitialRepairSync());
            }

            Log.LogInfo($"[{PluginName} v{PluginVersion}] Loaded (PerfectRepair={EnablePerfectRepair.Value}, SoloPause={EnableSoloPause.Value}, BulletTime={EnableBulletTime.Value}@{BulletTimeScale.Value:0.##}x, Sandevistan={PlayerNormalSpeedMode.Value}@{PlayerSpeedMultiplier.Value:0.##}x, AutoDisableMP={AutoDisableBulletTimeInMultiplayer.Value}, VRTrigger={VrBulletTimeBinding.Value}, Headless={Application.isBatchMode}).");
        }

        private IEnumerator DelayedInitialRepairSync()
        {
            yield return new WaitForSecondsRealtime(3f);
            PushPerfectRepairSettingToServer();
        }

        private void PushPerfectRepairSettingToServer()
        {
            if (Application.isBatchMode) return;
            try
            {
                string json = EnablePerfectRepair.Value ? "{\"enabled\":true}" : "{\"enabled\":false}";
                _ = RequestHandler.PostJsonAsync("/packtweaks/repair/set", json);
            }
            catch { }
        }

        private void OnDestroy()
        {
            try { SceneManager.sceneUnloaded -= OnSceneUnloaded; } catch { }
            ForceResetAllTimeControl();
            try { _harmony?.UnpatchSelf(); } catch { }
            try { UnhookFikaEvents(); } catch { }
            if (_darkTex != null) { Destroy(_darkTex); _darkTex = null; }
            if (_cyanTex != null) { Destroy(_cyanTex); _cyanTex = null; }
            if (_barBgTex != null) { Destroy(_barBgTex); _barBgTex = null; }
            if (_btEnterClip != null) { Destroy(_btEnterClip); _btEnterClip = null; }
            if (_btExitClip != null) { Destroy(_btExitClip); _btExitClip = null; }
        }

        private void OnSceneUnloaded(Scene _)
        {
            if ((IsRaidPaused || IsBulletTimeActive || Math.Abs(_currentTimeScale - 1f) > 0.01f) && !IsInActiveRaid())
            {
                ForceResetAllTimeControl();
            }
        }

        private void Update()
        {
            bool inRaid = IsInActiveRaid();

            if (!inRaid)
            {
                if (IsRaidPaused || IsBulletTimeActive || Math.Abs(_currentTimeScale - 1f) > 0.01f)
                {
                    ForceResetAllTimeControl();
                }
                _focusSeconds = MaxFocusSeconds.Value;
                _pausedByMenu = false;
                _pausedByManual = false;
                _vrPauseHoldStart = -1f;
                _vrPauseConsumed = false;
                _vrButtonYHoldStart = -1f;
                _vrButtonYConsumed = false;
                return;
            }

            // Capture baseline fixedDeltaTime once in-raid at normal speed
            if (!_capturedBaseFixedDt && Time.timeScale > 0.95f && Time.fixedDeltaTime > 0.005f)
            {
                _baseFixedDeltaTime = Time.fixedDeltaTime;
                _capturedBaseFixedDt = true;
            }

            // Safety: handle 2+ player lobbies cleanly
            bool isMultiLobby = GetFikaHumanCount(out int humans) && humans > 1;
            if (isMultiLobby)
            {
                // Solo Pause is ALWAYS strictly 1-player only
                if (IsRaidPaused)
                {
                    ShowToast($"Pause disabled: {humans} players in lobby");
                    _pausedByMenu = false;
                    _pausedByManual = false;
                    RequestSetPaused(false, broadcast: !IsHeadlessHost());
                }

                // Bullet Time auto-disables in 2+ player lobbies when Auto-Disable is ON (default),
                // unless Co-op Multiplayer Bullet Time was explicitly activated.
                if (IsBulletTimeActive && !IsHeadlessHost() && AutoDisableBulletTimeInMultiplayer.Value && !_bulletTimeActiveInMultiplayer)
                {
                    ShowToast($"Bullet Time auto-disabled ({humans} players in lobby)");
                    SetBulletTimeActive(false, broadcast: true);
                }
            }

            // Smoothly ramp Time.timeScale + Time.fixedDeltaTime when not hard-paused (runs on BOTH Client & Headless!)
            if (!IsRaidPaused)
            {
                UpdateBulletTimeScaleRamp();
            }

            // Keep Sandevistan (Player 100% Speed) auto-mode animators synced on local client
            if (!Application.isBatchMode && !IsHeadlessHost())
            {
                UpdateSandevistanAnimators();
            }

            // Headless host only responds to Fika packets & ramps smoothly — skip local keyboard/VR/UI handling
            if (Application.isBatchMode || IsHeadlessHost()) return;

            bool escapeMenuOpen = IsInRaidEscapeMenuOpen();

            // ---- A. Solo-Lobby Pause Handling ----
            if (EnableSoloPause.Value)
            {
                if (AutoPauseOnEscapeMenu.Value)
                {
                    if (escapeMenuOpen && !_pausedByMenu)
                    {
                        if (!GetFikaHumanCount(out int hCount) || hCount <= 1)
                        {
                            _pausedByMenu = true;
                            if (_inputCurrentlyIgnored) SetPlayerInputIgnored(false);
                            if (!IsRaidPaused)
                            {
                                RequestSetPaused(true, broadcast: true, lockPlayerInput: false);
                            }
                        }
                    }
                    else if (!escapeMenuOpen && _pausedByMenu)
                    {
                        _pausedByMenu = false;
                        if (_pausedByManual)
                        {
                            if (!_inputCurrentlyIgnored) SetPlayerInputIgnored(true);
                        }
                        else if (IsRaidPaused)
                        {
                            RequestSetPaused(false, broadcast: true);
                        }
                    }
                }
                else if (_pausedByMenu)
                {
                    _pausedByMenu = false;
                    if (!_pausedByManual && IsRaidPaused) RequestSetPaused(false, broadcast: true);
                }

                bool manualPauseToggle = PauseHotkey.Value.IsDown() || CheckVrPauseComboToggle();
                if (manualPauseToggle)
                {
                    if (_pausedByManual)
                    {
                        _pausedByManual = false;
                        if (!_pausedByMenu && IsRaidPaused)
                        {
                            RequestSetPaused(false, broadcast: true);
                        }
                    }
                    else
                    {
                        if (GetFikaHumanCount(out int h2) && h2 > 1)
                        {
                            ShowToast($"Pause unavailable: {h2} players in lobby");
                        }
                        else
                        {
                            _pausedByManual = true;
                            if (!IsRaidPaused)
                            {
                                RequestSetPaused(true, broadcast: true, lockPlayerInput: !escapeMenuOpen);
                            }
                        }
                    }
                }
            }

            // ---- B. Bullet Time Handling (only when not paused and menu isn't open) ----
            if (EnableBulletTime.Value && !IsRaidPaused)
            {
                float dtReal = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

                // Focus pool drain / recharge (only drain if WE triggered it or we're solo)
                if (IsBulletTimeActive)
                {
                    if (!UnlimitedBulletTime.Value && _bulletTimeTriggeredBySelf)
                    {
                        _focusSeconds = Mathf.Max(0f, _focusSeconds - dtReal);
                        if (_focusSeconds <= 0.001f)
                        {
                            SetBulletTimeActive(false, broadcast: true);
                        }
                    }
                }
                else
                {
                    if (_focusSeconds < MaxFocusSeconds.Value)
                    {
                        _focusSeconds = Mathf.Min(MaxFocusSeconds.Value, _focusSeconds + dtReal * FocusRechargeRate.Value);
                    }
                }

                // Auto-cancel Bullet Time if the triggering player dies
                if (IsBulletTimeActive && _bulletTimeTriggeredBySelf && IsLocalPlayerDead())
                {
                    SetBulletTimeActive(false, broadcast: true);
                    return;
                }

                if (!escapeMenuOpen)
                {
                    // Desktop keyboard/mouse input
                    if (BulletTimeHoldMode.Value)
                    {
                        bool held = BulletTimeHotkey.Value.IsPressed();
                        if (held && !IsBulletTimeActive)
                        {
                            TryActivateBulletTime();
                        }
                        else if (!held && IsBulletTimeActive)
                        {
                            SetBulletTimeActive(false, broadcast: true);
                        }
                    }
                    else if (BulletTimeHotkey.Value.IsDown())
                    {
                        ToggleBulletTime();
                    }

                    // VR controller gesture (always toggle so your hands stay completely free!)
                    if (CheckVrBulletTimeToggle())
                    {
                        ToggleBulletTime();
                    }
                }
            }
        }

        private void ToggleBulletTime()
        {
            if (IsBulletTimeActive)
            {
                SetBulletTimeActive(false, broadcast: true);
            }
            else
            {
                TryActivateBulletTime();
            }
        }

        private void TryActivateBulletTime()
        {
            bool isMulti = GetFikaHumanCount(out int humans) && humans > 1;
            if (isMulti && AutoDisableBulletTimeInMultiplayer.Value)
            {
                ShowToast($"Bullet Time auto-disabled ({humans} players) — toggle in F12 for Co-op");
                return;
            }
            if (!UnlimitedBulletTime.Value && _focusSeconds < 0.35f)
            {
                ShowToast("Bullet Time recharging...");
                return;
            }
            SetBulletTimeActive(true, broadcast: true, triggeredBySelf: true, multiplayerApproved: isMulti && !AutoDisableBulletTimeInMultiplayer.Value);
        }

        private static void SetBulletTimeActive(bool active, bool broadcast, bool triggeredBySelf = false, bool multiplayerApproved = false)
        {
            if (active == IsBulletTimeActive) return;

            IsBulletTimeActive = active;
            _bulletTimeTriggeredBySelf = active && triggeredBySelf;
            _bulletTimeActiveInMultiplayer = active && multiplayerApproved;
            float newTarget = active ? Mathf.Clamp(Instance != null ? Instance.BulletTimeScale.Value : 0.35f, 0.10f, 0.85f) : 1f;
            _targetTimeScale = newTarget;

            if (!active)
            {
                RestoreSandevistanAnimators();
            }

            if (!Application.isBatchMode && !IsHeadlessHost())
            {
                Instance?.PlayBulletTimeCue(active);
            }

            // Flush accumulated slowed raid-timer drift cleanly when exiting Bullet Time
            if (!active && _accumulatedSlowTimeLossSec > 0.25)
            {
                var game = Singleton<AbstractGame>.Instantiated ? Singleton<AbstractGame>.Instance : null;
                ShiftRaidTimersForward(game, TimeSpan.FromSeconds(_accumulatedSlowTimeLossSec));
                _accumulatedSlowTimeLossSec = 0d;
            }

            if (broadcast)
            {
                bool allowMp = multiplayerApproved || (Instance != null && !Instance.AutoDisableBulletTimeInMultiplayer.Value);
                BroadcastTimeState(IsRaidPaused, newTarget, allowMp);
            }

            Log.LogInfo($"[{PluginName}] Bullet Time {(active ? $"ON ({newTarget:0.##}x, Sandevistan={Instance?.PlayerNormalSpeedMode.Value}, MP={_bulletTimeActiveInMultiplayer})" : "OFF (1.0x)")} (Fika={_fikaNet != null}, Headless={IsHeadlessHost()}).");
        }

        private static void UpdateBulletTimeScaleRamp()
        {
            float dtReal = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            float desired = IsBulletTimeActive ? _targetTimeScale : 1f;

            if (Mathf.Abs(_currentTimeScale - desired) > 0.002f)
            {
                // Smooth 0.14s transition in/out
                float speed = 1f / 0.14f;
                _currentTimeScale = Mathf.MoveTowards(_currentTimeScale, desired, dtReal * speed);
                ApplyEngineTimeScale(_currentTimeScale);
            }
            else if (Mathf.Abs(_currentTimeScale - desired) > 0f || Mathf.Abs(Time.timeScale - desired) > 0.005f)
            {
                _currentTimeScale = desired;
                ApplyEngineTimeScale(desired);
            }

            // Track slowed raid-clock delta so raid timer matches slow-mo pace
            if (_currentTimeScale < 0.99f)
            {
                _accumulatedSlowTimeLossSec += (1.0 - _currentTimeScale) * dtReal;
            }
        }

        private static void ApplyEngineTimeScale(float scale)
        {
            scale = Mathf.Clamp(scale, 0f, 1f);
            Time.timeScale = scale;
            if (scale > 0.01f && _capturedBaseFixedDt)
            {
                // Keep physics & VR hand-tracking silky smooth at 90+ FPS during slow motion
                Time.fixedDeltaTime = Mathf.Clamp(_baseFixedDeltaTime * scale, 0.004f, _baseFixedDeltaTime);
            }
            else if (scale >= 0.99f && _capturedBaseFixedDt)
            {
                Time.fixedDeltaTime = _baseFixedDeltaTime;
            }
        }

        private static bool IsLocalPlayerDead()
        {
            try
            {
                if (!Singleton<GameWorld>.Instantiated || Singleton<GameWorld>.Instance == null) return false;
                var mp = Singleton<GameWorld>.Instance.MainPlayer;
                return mp != null && mp.HealthController != null && !mp.HealthController.IsAlive;
            }
            catch { return false; }
        }

        private static void InitReflection()
        {
            _sliderDurabilitySliderField = AccessTools.Field(typeof(ConditionCharacteristicsSlider), "_durabilitySlider");
            _defaultRepairableField = AccessTools.Field(typeof(DefaultRepairStrategy), "_repairableItem");
            _armorRepairItemsField = AccessTools.Field(typeof(ArmorRepairStrategy), "_repairableItems");
            if (_armorRepairItemsField != null)
            {
                var elemType = _armorRepairItemsField.FieldType.GetElementType();
                if (elemType != null)
                {
                    _armorInfoRepairableField = AccessTools.Field(elemType, "Repairable");
                }
            }

            _gameTimerStartField = AccessTools.Field(typeof(GameTimer), "_startDateTime");
            _gameTimerEscapeField = AccessTools.Field(typeof(GameTimer), "_escapeDateTime");
            _gameDateTimeStatedRealField = AccessTools.Field(typeof(GameDateTime), "<StatedRealDateTime>k__BackingField");
            _gamePlayerOwnerSetIgnoreInput = AccessTools.Method(typeof(GamePlayerOwner), "SetIgnoreInput", new[] { typeof(bool) });
        }

        private void ApplyPatches()
        {
            _harmony = new Harmony(PluginGuid);

            // ---- 1. Perfect 100% Repair Patches ----
            PatchSafe(typeof(DefaultRepairStrategy), "HowMuchRepairScoresCanAccept",
                prefix: nameof(DefaultHowMuch_Prefix));
            PatchSafe(typeof(ArmorRepairStrategy), "HowMuchRepairScoresCanAccept",
                prefix: nameof(ArmorHowMuch_Prefix));

            PatchSafe(typeof(DefaultRepairStrategy), "GetDegradationValues",
                prefix: nameof(ZeroDegradation_Prefix));
            PatchSafe(typeof(ArmorRepairStrategy), "GetDegradationValues",
                prefix: nameof(ZeroDegradation_Prefix));
            PatchSafe(typeof(Trader), "GetDegradationValues",
                prefix: nameof(ZeroDegradation_Prefix));
            PatchSafe(typeof(RepairKitsCollection), "GetDegradationValues",
                prefix: nameof(ZeroDegradation_Prefix));

            PatchSafe(typeof(DefaultRepairStrategy), "BrokenItemError",
                prefix: nameof(NoBrokenItemError_Prefix));
            PatchSafe(typeof(ArmorRepairStrategy), "BrokenItemError",
                prefix: nameof(NoBrokenItemError_Prefix));

            PatchSafe(typeof(ConditionCharacteristicsSlider), "SetSliderValues",
                postfix: nameof(SetSliderValues_Postfix));

            PatchSafe(typeof(DefaultRepairStrategy), "RepairItem",
                prefix: nameof(DefaultRepairItem_Prefix));
            PatchSafe(typeof(ArmorRepairStrategy), "RepairItem",
                prefix: nameof(ArmorRepairItem_Prefix));

            // ---- 2. Solo-Lobby Pause & Bullet Time Patches ----
            PatchSafe(typeof(GameTimer), "GetPastTime",
                prefix: nameof(GameTimerGetPastTime_Prefix));
            PatchSafe(typeof(AbstractGame), "Dispose",
                prefix: nameof(AbstractGameDispose_Prefix));
            PatchSafe(typeof(Player), "OnBeenKilledByAggressor",
                postfix: nameof(PlayerKilled_Postfix));

            // ---- 3. Sandevistan (Player 100% Speed, World Slowed) Patches ----
            PatchSafe(typeof(Player), "ComplexUpdate",
                prefix: nameof(PlayerComplexUpdate_Prefix),
                paramTypes: new[] { typeof(EUpdateQueue), typeof(float) });
            PatchSafe(typeof(Player), "ComplexLateUpdate",
                prefix: nameof(PlayerComplexLateUpdate_Prefix),
                paramTypes: new[] { typeof(EUpdateQueue), typeof(float) });
            PatchSafe(typeof(ProceduralWeaponAnimation), "ProcessEffectors",
                prefix: nameof(PwaProcessEffectors_Prefix),
                paramTypes: new[] { typeof(float), typeof(int), typeof(Vector3), typeof(Vector3) });
            PatchSafe(typeof(ProceduralWeaponAnimation), "LateTransformations",
                prefix: nameof(PwaLateTransformations_Prefix),
                paramTypes: new[] { typeof(float) });
            PatchSafe(typeof(Player.AbstractHandsController), "ManualLateUpdate",
                prefix: nameof(HandsManualLateUpdate_Prefix),
                paramTypes: new[] { typeof(float) });
        }

        private void PatchSafe(Type targetType, string methodName, string prefix = null, string postfix = null, Type[] paramTypes = null)
        {
            try
            {
                var m = paramTypes != null
                    ? AccessTools.Method(targetType, methodName, paramTypes)
                    : AccessTools.Method(targetType, methodName);
                if (m == null)
                {
                    Log.LogWarning($"[{PluginName}] Method not found: {targetType.Name}.{methodName}");
                    return;
                }
                _harmony.Patch(
                    m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(PackQualityOfLifePlugin), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(PackQualityOfLifePlugin), postfix) : null);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] Failed patching {targetType.Name}.{methodName}: {ex.Message}");
            }
        }

        // ============================================================
        // Perfect 100% Repair Patch Handlers
        // ============================================================

        private static bool IsPerfectRepairActive() => Instance != null && Instance.EnablePerfectRepair.Value;

        private static bool DefaultHowMuch_Prefix(DefaultRepairStrategy __instance, ref float __result)
        {
            if (!IsPerfectRepairActive() || __instance == null) return true;
            __result = Mathf.Max(0f, __instance.TemplateDurability() - __instance.Durability());
            return false;
        }

        private static bool ArmorHowMuch_Prefix(ArmorRepairStrategy __instance, ref float __result)
        {
            if (!IsPerfectRepairActive() || __instance == null) return true;
            __result = Mathf.Max(0f, __instance.TemplateDurability() - __instance.Durability());
            return false;
        }

        private static bool ZeroDegradation_Prefix(ref Vector2 __result)
        {
            if (!IsPerfectRepairActive()) return true;
            __result = Vector2.zero;
            return false;
        }

        private static bool NoBrokenItemError_Prefix(ref bool __result)
        {
            if (!IsPerfectRepairActive()) return true;
            __result = false;
            return false;
        }

        private static void SetSliderValues_Postfix(ConditionCharacteristicsSlider __instance)
        {
            if (!IsPerfectRepairActive() || __instance == null || _sliderDurabilitySliderField == null) return;
            try
            {
                var slider = _sliderDurabilitySliderField.GetValue(__instance) as Slider;
                if (slider == null) return;
                var rt = slider.transform as RectTransform;
                if (rt != null)
                {
                    rt.anchorMax = new Vector2(1f, rt.anchorMax.y);
                }
            }
            catch { }
        }

        private static void DefaultRepairItem_Prefix(DefaultRepairStrategy __instance, float repairAmount)
        {
            if (!IsPerfectRepairActive() || __instance == null || _defaultRepairableField == null) return;
            try
            {
                var rep = _defaultRepairableField.GetValue(__instance) as RepairableComponent;
                if (rep == null) return;
                float tplMax = rep.TemplateDurability;
                if (tplMax <= 0f) return;
                float desired = Mathf.Min(tplMax, rep.Durability + repairAmount);
                if (desired >= tplMax - 0.15f) desired = tplMax;
                if (desired > rep.MaxDurability)
                {
                    rep.MaxDurability = desired;
                }
            }
            catch { }
        }

        private static void ArmorRepairItem_Prefix(ArmorRepairStrategy __instance, float repairAmount)
        {
            if (!IsPerfectRepairActive() || __instance == null || _armorRepairItemsField == null || _armorInfoRepairableField == null) return;
            try
            {
                var arr = _armorRepairItemsField.GetValue(__instance) as Array;
                if (arr == null) return;
                float remaining = repairAmount;
                foreach (var entry in arr)
                {
                    if (entry == null || remaining <= 0.001f) break;
                    var rep = _armorInfoRepairableField.GetValue(entry) as RepairableComponent;
                    if (rep == null) continue;
                    float tplMax = rep.TemplateDurability;
                    if (tplMax <= 0f) continue;
                    float needed = Mathf.Max(0f, tplMax - rep.Durability);
                    if (needed <= 0.001f) continue;
                    float take = Mathf.Min(remaining, needed);
                    float desired = Mathf.Min(tplMax, rep.Durability + take);
                    if (desired >= tplMax - 0.15f) desired = tplMax;
                    if (desired > rep.MaxDurability)
                    {
                        rep.MaxDurability = desired;
                    }
                    remaining -= take;
                }
            }
            catch { }
        }

        // Refill Bullet Time Focus on Kill (Max Payne style!)
        private static void PlayerKilled_Postfix(Player __instance, IPlayer aggressor)
        {
            try
            {
                var inst = Instance;
                if (inst == null || !inst.EnableBulletTime.Value || inst.FocusKillRefillSeconds.Value <= 0f) return;
                if (Application.isBatchMode || IsHeadlessHost()) return;
                if (aggressor == null || __instance == null) return;
                if (!Singleton<GameWorld>.Instantiated || Singleton<GameWorld>.Instance == null) return;
                var mp = Singleton<GameWorld>.Instance.MainPlayer;
                if (mp == null || aggressor.ProfileId != mp.ProfileId || __instance.ProfileId == mp.ProfileId) return;

                _focusSeconds = Mathf.Min(inst.MaxFocusSeconds.Value, _focusSeconds + inst.FocusKillRefillSeconds.Value);
            }
            catch { }
        }

        // ============================================================
        // Sandevistan (Player 100% Speed, World Slowed) Engine Hooks
        // ============================================================

        private static bool TryGetSandevistanBoost(out float boost, out float targetPlayerScale)
        {
            boost = 1f;
            targetPlayerScale = 1f;
            var inst = Instance;
            if (inst == null || !inst.PlayerNormalSpeedMode.Value) return false;
            if (IsRaidPaused || Application.isBatchMode || IsHeadlessHost()) return false;
            float worldScale = _currentTimeScale;
            if (worldScale <= 0.02f || worldScale >= 0.99f) return false;

            targetPlayerScale = Mathf.Clamp(inst.PlayerSpeedMultiplier.Value, worldScale, 1.0f);
            if (targetPlayerScale <= worldScale + 0.01f) return false;

            boost = Mathf.Clamp(targetPlayerScale / worldScale, 1f, 10f);
            return true;
        }

        private static void PlayerComplexUpdate_Prefix(Player __instance, EUpdateQueue queue, ref float deltaTime)
        {
            if (__instance == null || !__instance.IsYourPlayer) return;
            if (!TryGetSandevistanBoost(out float boost, out float targetPlayerScale)) return;

            if (queue == EUpdateQueue.Update)
            {
                deltaTime = Mathf.Min(deltaTime * boost, 0.1f);
            }
            else if (queue == EUpdateQueue.FixedUpdate)
            {
                // Player.FixedUpdateTick passes Time.fixedUnscaledDeltaTime (~0.02s real time), so scale by targetPlayerScale
                deltaTime = Mathf.Min(deltaTime * targetPlayerScale, 0.05f);
            }
        }

        private static void PlayerComplexLateUpdate_Prefix(Player __instance, EUpdateQueue queue, ref float deltaTime)
        {
            if (__instance == null || !__instance.IsYourPlayer) return;
            if (queue != EUpdateQueue.Update) return;
            if (!TryGetSandevistanBoost(out float boost, out _)) return;

            deltaTime = Mathf.Min(deltaTime * boost, 0.1f);
        }

        private static void PwaProcessEffectors_Prefix(ProceduralWeaponAnimation __instance, ref float deltaTime)
        {
            if (__instance == null) return;
            if (!TryGetSandevistanBoost(out float boost, out _)) return;
            if (!Singleton<GameWorld>.Instantiated || Singleton<GameWorld>.Instance == null) return;
            var mp = Singleton<GameWorld>.Instance.MainPlayer;
            if (mp == null || !ReferenceEquals(mp.ProceduralWeaponAnimation, __instance)) return;

            deltaTime = Mathf.Min(deltaTime * boost, 0.1f);
        }

        private static void PwaLateTransformations_Prefix(ProceduralWeaponAnimation __instance, ref float dt)
        {
            if (__instance == null) return;
            if (!TryGetSandevistanBoost(out float boost, out _)) return;
            if (!Singleton<GameWorld>.Instantiated || Singleton<GameWorld>.Instance == null) return;
            var mp = Singleton<GameWorld>.Instance.MainPlayer;
            if (mp == null || !ReferenceEquals(mp.ProceduralWeaponAnimation, __instance)) return;

            dt = Mathf.Min(dt * boost, 0.1f);
        }

        private static void HandsManualLateUpdate_Prefix(Player.AbstractHandsController __instance, ref float deltaTime)
        {
            if (__instance == null) return;
            if (!TryGetSandevistanBoost(out float boost, out _)) return;
            if (!Singleton<GameWorld>.Instantiated || Singleton<GameWorld>.Instance == null) return;
            var mp = Singleton<GameWorld>.Instance.MainPlayer;
            if (mp == null || !ReferenceEquals(mp.HandsController, __instance)) return;

            deltaTime = Mathf.Min(deltaTime * boost, 0.1f);
        }

        private static void UpdateSandevistanAnimators()
        {
            bool shouldBeActive = TryGetSandevistanBoost(out _, out _);
            if (!shouldBeActive)
            {
                if (_sandevistanAnimatorsActive) RestoreSandevistanAnimators();
                return;
            }

            try
            {
                if (!Singleton<GameWorld>.Instantiated || Singleton<GameWorld>.Instance == null) return;
                var mp = Singleton<GameWorld>.Instance.MainPlayer;
                if (mp == null || !mp.IsYourPlayer)
                {
                    if (_sandevistanAnimatorsActive) RestoreSandevistanAnimators();
                    return;
                }

                if (_sandevistanPlayer != null && !ReferenceEquals(_sandevistanPlayer, mp))
                {
                    RestoreSandevistanAnimators();
                }

                _sandevistanPlayer = mp;
                _sandevistanAnimatorsActive = true;

                // Only switch Animators to UnscaledTime when EFT runs them in Auto mode (Manual mode already gets our boosted deltaTime!)
                if (mp.ArmsUpdateMode == Player.EUpdateMode.Auto)
                {
                    ApplyUnscaledAnimator(mp.ArmsAnimatorCommon, ref _savedArmsAnim, ref _savedArmsUpdateMode);
                    ApplyUnscaledAnimator(mp.UnderbarrelWeaponArmsAnimator, ref _savedUbAnim, ref _savedUbUpdateMode);
                }
                if (mp.BodyUpdateMode == Player.EUpdateMode.Auto)
                {
                    ApplyUnscaledAnimator(mp.BodyAnimatorCommon, ref _savedBodyAnim, ref _savedBodyUpdateMode);
                }
            }
            catch { }
        }

        private static void ApplyUnscaledAnimator(IAnimator anim, ref IAnimator savedRef, ref AnimatorUpdateMode savedMode)
        {
            if (anim == null) return;
            if (!ReferenceEquals(savedRef, anim))
            {
                if (savedRef != null)
                {
                    try { savedRef.updateMode = savedMode; } catch { }
                }
                savedRef = anim;
                savedMode = anim.updateMode;
            }
            if (anim.updateMode != AnimatorUpdateMode.UnscaledTime)
            {
                anim.updateMode = AnimatorUpdateMode.UnscaledTime;
            }
        }

        private static void RestoreSandevistanAnimators()
        {
            try { if (_savedArmsAnim != null) _savedArmsAnim.updateMode = _savedArmsUpdateMode; } catch { }
            try { if (_savedBodyAnim != null) _savedBodyAnim.updateMode = _savedBodyUpdateMode; } catch { }
            try { if (_savedUbAnim != null) _savedUbAnim.updateMode = _savedUbUpdateMode; } catch { }
            _savedArmsAnim = null;
            _savedBodyAnim = null;
            _savedUbAnim = null;
            _sandevistanPlayer = null;
            _sandevistanAnimatorsActive = false;
        }

        // ============================================================
        // Synthesized Bullet Time Enter/Exit Audio Cue (Zero .ogg Files)
        // ============================================================

        private void PlayBulletTimeCue(bool entering)
        {
            if (!BulletTimeSoundEffects.Value) return;
            try
            {
                EnsureBulletTimeAudio();
                if (_btAudioSource == null) return;
                var clip = entering ? _btEnterClip : _btExitClip;
                if (clip != null)
                {
                    _btAudioSource.PlayOneShot(clip, Mathf.Clamp01(BulletTimeSoundVolume.Value));
                }
            }
            catch { }
        }

        private void EnsureBulletTimeAudio()
        {
            if (_btAudioSource == null)
            {
                _btAudioSource = gameObject.AddComponent<AudioSource>();
                _btAudioSource.playOnAwake = false;
                _btAudioSource.spatialBlend = 0f;
                _btAudioSource.bypassEffects = true;
                _btAudioSource.bypassListenerEffects = true;
                _btAudioSource.bypassReverbZones = true;
            }
            if (_btEnterClip == null)
            {
                _btEnterClip = BuildSweepClip("PackQoL_BTEnter", 0.28f, 250f, 52f);
            }
            if (_btExitClip == null)
            {
                _btExitClip = BuildSweepClip("PackQoL_BTExit", 0.20f, 60f, 230f);
            }
        }

        private static AudioClip BuildSweepClip(string name, float durationSec, float startHz, float endHz)
        {
            const int sampleRate = 44100;
            int samples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * durationSec));
            var data = new float[samples];
            double phase = 0.0;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                // Exponential pitch sweep for smooth cinematic time-dilation feel
                float freq = startHz * Mathf.Pow(endHz / startHz, t);
                phase += (2.0 * Math.PI * freq) / sampleRate;
                float env = Mathf.Sin(t * Mathf.PI) * (1f - 0.35f * t);
                float wave = (float)(Math.Sin(phase) * 0.72 + Math.Sin(phase * 0.5) * 0.28);
                data[i] = wave * env * 0.65f;
            }
            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ============================================================
        // VR & Escape Menu Helpers
        // ============================================================

        private static bool IsInRaidEscapeMenuOpen()
        {
            try
            {
                if (!MonoBehaviourSingleton<CommonUI>.Instantiated) return false;
                var ui = MonoBehaviourSingleton<CommonUI>.Instance;
                if (ui == null) return false;
                if (ui.MenuScreen != null && ui.MenuScreen.gameObject.activeInHierarchy) return true;
                if (ui.SettingsScreen != null && ui.SettingsScreen.gameObject.activeInHierarchy) return true;
            }
            catch { }
            return false;
        }

        private bool CheckVrPauseComboToggle()
        {
            if (!EnableVrStickComboPause.Value) return false;
            if (!EnsureSteamVrActions()) return false;

            try
            {
                var leftAction = _steamVrLeftClickProp.GetValue(null);
                var rightAction = _steamVrRightClickProp.GetValue(null);
                if (leftAction == null || rightAction == null) return false;

                bool bothHeld = (bool)_steamVrBoolStateProp.GetValue(leftAction) &&
                                (bool)_steamVrBoolStateProp.GetValue(rightAction);

                if (bothHeld)
                {
                    if (_vrPauseHoldStart < 0f)
                    {
                        _vrPauseHoldStart = Time.realtimeSinceStartup;
                        _vrPauseConsumed = false;
                    }
                    else if (!_vrPauseConsumed && (Time.realtimeSinceStartup - _vrPauseHoldStart) >= 0.45f)
                    {
                        _vrPauseConsumed = true;
                        return true;
                    }
                }
                else
                {
                    _vrPauseHoldStart = -1f;
                    _vrPauseConsumed = false;
                }
            }
            catch { }
            return false;
        }

        private bool CheckVrBulletTimeToggle()
        {
            var binding = VrBulletTimeBinding.Value;
            if (binding == VrBulletTimeTrigger.Disabled) return false;
            if (!EnsureSteamVrActions()) return false;

            try
            {
                float now = Time.realtimeSinceStartup;
                if (binding == VrBulletTimeTrigger.DoubleTapLeftStick)
                {
                    var leftAction = _steamVrLeftClickProp.GetValue(null);
                    var rightAction = _steamVrRightClickProp.GetValue(null);
                    if (leftAction == null) return false;
                    // Ignore if right stick is also held (user is doing L3+R3 pause hold!)
                    bool rightHeld = rightAction != null && (bool)_steamVrBoolStateProp.GetValue(rightAction);
                    if (!rightHeld && (bool)_steamVrBoolStateDownProp.GetValue(leftAction))
                    {
                        if (now - _vrLastLeftStickTap <= 0.35f)
                        {
                            _vrLastLeftStickTap = -10f;
                            return true;
                        }
                        _vrLastLeftStickTap = now;
                    }
                }
                else if (binding == VrBulletTimeTrigger.DoubleTapRightStick)
                {
                    var leftAction = _steamVrLeftClickProp.GetValue(null);
                    var rightAction = _steamVrRightClickProp.GetValue(null);
                    if (rightAction == null) return false;
                    bool leftHeld = leftAction != null && (bool)_steamVrBoolStateProp.GetValue(leftAction);
                    if (!leftHeld && (bool)_steamVrBoolStateDownProp.GetValue(rightAction))
                    {
                        if (now - _vrLastRightStickTap <= 0.35f)
                        {
                            _vrLastRightStickTap = -10f;
                            return true;
                        }
                        _vrLastRightStickTap = now;
                    }
                }
                else if (binding == VrBulletTimeTrigger.HoldButtonY && _steamVrButtonYProp != null)
                {
                    var yAction = _steamVrButtonYProp.GetValue(null);
                    if (yAction == null) return false;
                    bool yHeld = (bool)_steamVrBoolStateProp.GetValue(yAction);
                    if (yHeld)
                    {
                        if (_vrButtonYHoldStart < 0f)
                        {
                            _vrButtonYHoldStart = now;
                            _vrButtonYConsumed = false;
                        }
                        else if (!_vrButtonYConsumed && (now - _vrButtonYHoldStart) >= 0.35f)
                        {
                            _vrButtonYConsumed = true;
                            return true;
                        }
                    }
                    else
                    {
                        _vrButtonYHoldStart = -1f;
                        _vrButtonYConsumed = false;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool EnsureSteamVrActions()
        {
            if (_steamVrChecked) return _steamVrAvailable;
            _steamVrChecked = true;
            try
            {
                Type actionsType = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("Valve.VR.SteamVR_Actions", false);
                    if (t != null) { actionsType = t; break; }
                }
                if (actionsType == null) return false;

                _steamVrLeftClickProp = actionsType.GetProperty("default_ClickLeftJoystick", BindingFlags.Public | BindingFlags.Static);
                _steamVrRightClickProp = actionsType.GetProperty("default_ClickRightJoystick", BindingFlags.Public | BindingFlags.Static);
                _steamVrButtonYProp = actionsType.GetProperty("default_ButtonY", BindingFlags.Public | BindingFlags.Static);
                if (_steamVrLeftClickProp == null || _steamVrRightClickProp == null) return false;

                var boolType = _steamVrLeftClickProp.PropertyType;
                _steamVrBoolStateProp = boolType.GetProperty("state", BindingFlags.Public | BindingFlags.Instance);
                _steamVrBoolStateDownProp = boolType.GetProperty("stateDown", BindingFlags.Public | BindingFlags.Instance);
                _steamVrAvailable = _steamVrBoolStateProp != null && _steamVrBoolStateDownProp != null;
                if (_steamVrAvailable)
                {
                    Log.LogInfo($"[{PluginName}] SteamVR detected — VR Pause (Menu button / Hold L3+R3) & VR Bullet Time ({Instance?.VrBulletTimeBinding.Value}) enabled.");
                }
            }
            catch { _steamVrAvailable = false; }
            return _steamVrAvailable;
        }

        // ============================================================
        // Solo-Lobby Pause & Fika Lockstep Sync
        // ============================================================

        private static void TryHookFikaEvents()
        {
            if (_fikaHooked) return;
            try
            {
                FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(OnFikaNetCreated);
                FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnFikaNetDestroyed);
                _fikaHooked = true;
            }
            catch (Exception ex)
            {
                Log.LogInfo($"[{PluginName}] Fika not active/hooked (Solo mode still enabled): {ex.Message}");
            }
        }

        private static void UnhookFikaEvents()
        {
            if (!_fikaHooked) return;
            try
            {
                FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerCreatedEvent>(OnFikaNetCreated);
                FikaEventDispatcher.UnsubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnFikaNetDestroyed);
            }
            catch { }
            _fikaHooked = false;
            _fikaNet = null;
        }

        private static void OnFikaNetCreated(FikaNetworkManagerCreatedEvent ev)
        {
            try
            {
                _fikaNet = ev.Manager;
                _fikaNet?.RegisterPacket<SoloTimeControlPacket>(OnTimeControlPacketReceived);
                Log.LogInfo($"[{PluginName}] Registered SoloTimeControlPacket on Fika network manager (Headless={IsHeadlessHost()}).");
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] Failed registering Fika time-control packet: {ex.Message}");
            }
        }

        private static void OnFikaNetDestroyed(FikaNetworkManagerDestroyedEvent _)
        {
            _fikaNet = null;
            if (IsRaidPaused || IsBulletTimeActive || Math.Abs(_currentTimeScale - 1f) > 0.01f)
            {
                ForceResetAllTimeControl();
            }
        }

        private static void OnTimeControlPacketReceived(SoloTimeControlPacket pkt)
        {
            try
            {
                bool isMulti = GetFikaHumanCount(out int humans) && humans > 1;

                // Solo Pause is ALWAYS rejected in 2+ player lobbies
                if (pkt.IsPaused && isMulti)
                {
                    Log.LogInfo($"[{PluginName}] Rejected remote pause request ({humans} humans in lobby).");
                    BroadcastTimeState(false, 1f, false);
                    return;
                }

                // Bullet Time in 2+ player lobbies: allowed ONLY when pkt.AllowMultiplayer is true
                bool wantsSlow = !pkt.IsPaused && pkt.TargetTimeScale < 0.99f;
                if (wantsSlow && isMulti && !pkt.AllowMultiplayer)
                {
                    Log.LogInfo($"[{PluginName}] Rejected remote Bullet Time request ({humans} humans, multiplayer Bullet Time not enabled).");
                    BroadcastTimeState(false, 1f, false);
                    return;
                }

                // Apply pause state
                if (pkt.IsPaused != IsRaidPaused)
                {
                    ApplyPauseState(pkt.IsPaused, lockPlayerInput: false);
                }

                // Apply bullet-time scale (stays in lockstep across Headless + all clients)
                float clampedScale = Mathf.Clamp(pkt.TargetTimeScale, 0.10f, 1f);
                bool btOn = !pkt.IsPaused && clampedScale < 0.99f;
                bool changed = btOn != IsBulletTimeActive;
                IsBulletTimeActive = btOn;
                if (btOn)
                {
                    _bulletTimeTriggeredBySelf = false;
                    _bulletTimeActiveInMultiplayer = isMulti && pkt.AllowMultiplayer;
                }
                else
                {
                    _bulletTimeTriggeredBySelf = false;
                    _bulletTimeActiveInMultiplayer = false;
                    RestoreSandevistanAnimators();
                }

                _targetTimeScale = btOn ? clampedScale : 1f;

                if (changed && !Application.isBatchMode && !IsHeadlessHost())
                {
                    Instance?.PlayBulletTimeCue(btOn);
                    if (isMulti && btOn)
                    {
                        ShowToast($"Co-op Bullet Time ON ({clampedScale:0.##}x)");
                    }
                }

                if (!btOn && _accumulatedSlowTimeLossSec > 0.25)
                {
                    var game = Singleton<AbstractGame>.Instantiated ? Singleton<AbstractGame>.Instance : null;
                    ShiftRaidTimersForward(game, TimeSpan.FromSeconds(_accumulatedSlowTimeLossSec));
                    _accumulatedSlowTimeLossSec = 0d;
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] Error handling SoloTimeControlPacket: {ex.Message}");
            }
        }

        private static void BroadcastTimeState(bool isPaused, float targetScale, bool allowMultiplayer = false)
        {
            try
            {
                if (_fikaNet == null) return;
                _lastBroadcastScale = targetScale;
                var pkt = new SoloTimeControlPacket
                {
                    IsPaused = isPaused,
                    TargetTimeScale = targetScale,
                    AllowMultiplayer = allowMultiplayer
                };
                _fikaNet.SendData(ref pkt, DeliveryMethod.ReliableOrdered, true);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] Failed sending SoloTimeControlPacket: {ex.Message}");
            }
        }

        private static bool IsHeadlessHost()
        {
            try { return FikaBackendUtils.IsHeadless; }
            catch { return Application.isBatchMode; }
        }

        private static bool GetFikaHumanCount(out int humans)
        {
            humans = 1;
            try
            {
                if (CoopHandler.TryGetCoopHandler(out var coop) && coop != null)
                {
                    humans = coop.AmountOfHumans;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static bool IsInActiveRaid()
        {
            try
            {
                if (!Singleton<AbstractGame>.Instantiated) return false;
                var game = Singleton<AbstractGame>.Instance;
                if (game == null || !game.InRaid) return false;
                if (game.Status != GameStatus.Started && game.Status != GameStatus.Running) return false;
                if (!Singleton<GameWorld>.Instantiated || Singleton<GameWorld>.Instance == null) return false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void RequestSetPaused(bool pause, bool broadcast, bool lockPlayerInput = true)
        {
            if (pause == IsRaidPaused) return;

            if (broadcast && _fikaNet != null)
            {
                BroadcastTimeState(pause, IsBulletTimeActive ? _targetTimeScale : 1f);
            }

            ApplyPauseState(pause, lockPlayerInput);
        }

        private static void ApplyPauseState(bool pause, bool lockPlayerInput = true)
        {
            if (pause == IsRaidPaused) return;

            var game = Singleton<AbstractGame>.Instantiated ? Singleton<AbstractGame>.Instance : null;

            if (pause)
            {
                _pauseStartUtc = DateTime.UtcNow;

                if (game?.GameTimer != null)
                {
                    _frozenPastTime = game.GameTimer.GetPastTime();
                    _hasFrozenPastTime = true;
                }
                else
                {
                    _hasFrozenPastTime = false;
                }

                IsRaidPaused = true;
                Time.timeScale = 0f;

                if (!Application.isBatchMode && !IsHeadlessHost())
                {
                    if (Instance != null && Instance.MuteAudioWhilePaused.Value)
                    {
                        AudioListener.pause = true;
                    }
                    if (lockPlayerInput)
                    {
                        SetPlayerInputIgnored(true);
                    }
                }

                Log.LogInfo($"[{PluginName}] Raid PAUSED (Fika={_fikaNet != null}, Headless={IsHeadlessHost()}, Menu={_pausedByMenu}).");
            }
            else
            {
                TimeSpan pausedDuration = DateTime.UtcNow - _pauseStartUtc;
                if (pausedDuration.TotalSeconds > 0.01 && pausedDuration.TotalHours < 12)
                {
                    ShiftRaidTimersForward(game, pausedDuration);
                }

                IsRaidPaused = false;
                _hasFrozenPastTime = false;
                float resumeScale = IsBulletTimeActive ? _targetTimeScale : 1f;
                _currentTimeScale = resumeScale;
                ApplyEngineTimeScale(resumeScale);

                if (!Application.isBatchMode && !IsHeadlessHost())
                {
                    AudioListener.pause = false;
                    SetPlayerInputIgnored(false);
                }

                Log.LogInfo($"[{PluginName}] Raid RESUMED after {pausedDuration.TotalSeconds:0.1}s (Scale={resumeScale:0.##}x, Fika={_fikaNet != null}, Headless={IsHeadlessHost()}).");
            }
        }

        private static void ForceResetAllTimeControl()
        {
            RestoreSandevistanAnimators();
            _pausedByMenu = false;
            _pausedByManual = false;
            IsRaidPaused = false;
            IsBulletTimeActive = false;
            _bulletTimeTriggeredBySelf = false;
            _bulletTimeActiveInMultiplayer = false;
            _hasFrozenPastTime = false;
            _targetTimeScale = 1f;
            _currentTimeScale = 1f;
            _accumulatedSlowTimeLossSec = 0d;
            Time.timeScale = 1f;
            if (_capturedBaseFixedDt)
            {
                Time.fixedDeltaTime = _baseFixedDeltaTime;
            }
            if (!Application.isBatchMode)
            {
                try { AudioListener.pause = false; } catch { }
                SetPlayerInputIgnored(false);
            }
        }

        private static void ShiftRaidTimersForward(AbstractGame game, TimeSpan delta)
        {
            if (game == null) return;
            try
            {
                var timer = game.GameTimer;
                if (timer != null)
                {
                    if (_gameTimerStartField != null)
                    {
                        var startObj = _gameTimerStartField.GetValue(timer) as DateTime?;
                        if (startObj.HasValue)
                        {
                            _gameTimerStartField.SetValue(timer, (DateTime?)(startObj.Value + delta));
                        }
                    }
                    if (_gameTimerEscapeField != null)
                    {
                        var escObj = _gameTimerEscapeField.GetValue(timer) as DateTime?;
                        if (escObj.HasValue)
                        {
                            _gameTimerEscapeField.SetValue(timer, (DateTime?)(escObj.Value + delta));
                        }
                    }
                }

                var gdt = FindGameDateTime(game);
                if (gdt != null && _gameDateTimeStatedRealField != null)
                {
                    var statedReal = (DateTime)_gameDateTimeStatedRealField.GetValue(gdt);
                    _gameDateTimeStatedRealField.SetValue(gdt, statedReal + delta);
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[{PluginName}] Timer shift warning: {ex.Message}");
            }
        }

        private static GameDateTime FindGameDateTime(AbstractGame game)
        {
            try
            {
                if (_baseLocalGameDateTimeField == null)
                {
                    var cur = game.GetType();
                    while (cur != null && cur != typeof(object))
                    {
                        var f = cur.GetField("_gameDateTime", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        if (f != null && f.FieldType == typeof(GameDateTime))
                        {
                            _baseLocalGameDateTimeField = f;
                            break;
                        }
                        cur = cur.BaseType;
                    }
                }
                if (_baseLocalGameDateTimeField != null && _baseLocalGameDateTimeField.DeclaringType.IsInstanceOfType(game))
                {
                    return _baseLocalGameDateTimeField.GetValue(game) as GameDateTime;
                }
            }
            catch { }
            return null;
        }

        private static void SetPlayerInputIgnored(bool ignore)
        {
            _inputCurrentlyIgnored = ignore;
            try
            {
                if (_gamePlayerOwnerSetIgnoreInput == null) return;
                var owner = FindObjectOfType<GamePlayerOwner>();
                if (owner != null)
                {
                    _gamePlayerOwnerSetIgnoreInput.Invoke(owner, new object[] { ignore });
                }
            }
            catch { }
        }

        private static bool GameTimerGetPastTime_Prefix(ref TimeSpan __result)
        {
            if (IsRaidPaused && _hasFrozenPastTime)
            {
                __result = _frozenPastTime;
                return false;
            }
            return true;
        }

        private static void AbstractGameDispose_Prefix()
        {
            ForceResetAllTimeControl();
        }

        private static void ShowToast(string msg)
        {
            _toastMessage = msg;
            _toastUntilRealtime = Time.realtimeSinceStartup + 3.5f;
        }

        // ============================================================
        // Minimal Translucent HUD (Pause Banner + Bullet Time Focus Bar)
        // ============================================================

        private void EnsureGuiStyles()
        {
            if (_bannerBoxStyle != null) return;
            _darkTex = new Texture2D(1, 1);
            _darkTex.SetPixel(0, 0, new Color(0.05f, 0.08f, 0.14f, 0.86f));
            _darkTex.Apply();

            _cyanTex = new Texture2D(1, 1);
            _cyanTex.SetPixel(0, 0, new Color(0.22f, 0.78f, 0.98f, 0.92f));
            _cyanTex.Apply();

            _barBgTex = new Texture2D(1, 1);
            _barBgTex.SetPixel(0, 0, new Color(0.06f, 0.10f, 0.16f, 0.72f));
            _barBgTex.Apply();

            _bannerBoxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _darkTex }
            };
            _bannerTitleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 22,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.95f, 0.78f, 0.25f, 1f) }
            };
            _bannerSubStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                normal = { textColor = new Color(0.88f, 0.92f, 0.96f, 0.95f) }
            };
            _toastStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { background = _darkTex, textColor = new Color(1f, 0.72f, 0.35f, 1f) }
            };
            _btLabelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.75f, 0.94f, 1f, 0.95f) }
            };
        }

        private void OnGUI()
        {
            if (Application.isBatchMode || IsHeadlessHost()) return;

            bool showToast = !string.IsNullOrEmpty(_toastMessage) && Time.realtimeSinceStartup < _toastUntilRealtime;
            bool showBanner = IsRaidPaused && ShowPauseBanner.Value;
            bool showFocus = !IsRaidPaused && EnableBulletTime.Value && ShowBulletTimeHud.Value && IsInActiveRaid()
                && (IsBulletTimeActive || (!UnlimitedBulletTime.Value && _focusSeconds < MaxFocusSeconds.Value - 0.05f));

            if (!showToast && !showBanner && !showFocus) return;

            EnsureGuiStyles();

            if (showBanner)
            {
                float w = 480f;
                float h = 68f;
                float x = (Screen.width - w) * 0.5f;
                float y = 34f;
                GUI.Box(new Rect(x, y, w, h), GUIContent.none, _bannerBoxStyle);
                string modeTag = _fikaNet != null ? "RAID PAUSED (FIKA SOLO LOCKSTEP)" : "RAID PAUSED";
                string hint = _pausedByMenu
                    ? "Close Menu / Click Resume to Unpause"
                    : (_steamVrAvailable ? $"Hold Both Thumbsticks (L3+R3) or Press [{PauseHotkey.Value}] to Resume" : $"Press [{PauseHotkey.Value}] to Resume");
                GUI.Label(new Rect(x, y + 6f, w, 30f), modeTag, _bannerTitleStyle);
                GUI.Label(new Rect(x, y + 36f, w, 24f), hint, _bannerSubStyle);
            }
            else if (showToast)
            {
                float w = 400f;
                float h = 36f;
                float x = (Screen.width - w) * 0.5f;
                float y = 34f;
                GUI.Box(new Rect(x, y, w, h), _toastMessage, _toastStyle);
            }

            if (showFocus)
            {
                float w = 220f;
                float h = 10f;
                float x = (Screen.width - w) * 0.5f;
                float y = Screen.height - 54f;
                float frac = UnlimitedBulletTime.Value ? 1f : Mathf.Clamp01(_focusSeconds / Mathf.Max(0.1f, MaxFocusSeconds.Value));

                GUI.DrawTexture(new Rect(x - 2f, y - 2f, w + 4f, h + 4f), _barBgTex);
                GUI.DrawTexture(new Rect(x, y, w * frac, h), _cyanTex);

                string modeLabel = PlayerNormalSpeedMode.Value ? "SANDEVISTAN" : "BULLET TIME";
                string btText = IsBulletTimeActive
                    ? (UnlimitedBulletTime.Value
                        ? $"{modeLabel} {_currentTimeScale:0.##}x (INF)"
                        : $"{modeLabel} {_currentTimeScale:0.##}x  ({_focusSeconds:0.0}s)")
                    : $"FOCUS {_focusSeconds:0.0}s";
                GUI.Label(new Rect(x - 20f, y - 18f, w + 40f, 16f), btText, _btLabelStyle);
            }
        }
    }
}
