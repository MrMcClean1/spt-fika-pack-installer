using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using EFT.CameraControl;
using HarmonyLib;
using UnityEngine;

namespace BodycamPresets
{
    public enum BodycamPresetMode
    {
        CustomClear,
        DefaultNoRec
    }

    [BepInPlugin("com.mrmcclean.bodycampresets", "Senze - Bodycam Presets", "1.1.0")]
    [BepInDependency("com.senze.bodycam", BepInDependency.DependencyFlags.HardDependency)]
    public class BodycamPresetsPlugin : BaseUnityPlugin
    {
        private const string BodycamGuid = "com.senze.bodycam";
        internal static BodycamPresetsPlugin Instance;

        private Harmony _harmony;
        private ConfigEntry<BodycamPresetMode> _activePreset;
        private ConfigEntry<KeyboardShortcut> _cyclePresetKey;
        private ConfigEntry<bool> _applyOnStartup;

        // Custom Closer Bodycam FOV (unlocks below Senze's hardcoded 120° floor!)
        private ConfigEntry<bool> _overrideBodycamFov;
        private ConfigEntry<float> _customHorizontalFov;
        private bool _applying;

        private static FieldInfo _cameraField;
        private static FieldInfo _fovOverriddenField;

        private void Awake()
        {
            Instance = this;

            _activePreset = Config.Bind(
                "01 - Presets",
                "Active Preset",
                BodycamPresetMode.CustomClear,
                "Switch live between CustomClear (smooth motion, no lens blur/DoF/fisheye resampling — as crisp as F10 off) and DefaultNoRec (stock Senze Bodycam defaults minus the [REC] HUD).");

            _cyclePresetKey = Config.Bind(
                "01 - Presets",
                "Cycle Preset Key",
                KeyboardShortcut.Empty,
                "Optional hotkey to toggle between CustomClear and DefaultNoRec live in raid.");

            _applyOnStartup = Config.Bind(
                "01 - Presets",
                "Apply Selected Preset On Startup",
                false,
                "If enabled, re-applies the selected preset automatically whenever the game launches (off by default so manual tweaks persist until you switch presets).");

            _overrideBodycamFov = Config.Bind(
                "02 - Custom Bodycam FOV",
                "Override Bodycam FOV",
                false,
                "Enable to bypass Senze Bodycam's 120° minimum Horizontal FOV limit and pull the Bodycam view even closer.");

            _customHorizontalFov = Config.Bind(
                "02 - Custom Bodycam FOV",
                "Custom Horizontal FOV",
                100f,
                new ConfigDescription(
                    "Target Horizontal FOV in degrees when Bodycam is active (60 = very close/zoomed, 90-105 = natural tight bodycam, 120-145 = wide GoPro).",
                    new AcceptableValueRange<float>(60f, 145f)));

            _activePreset.SettingChanged += (_, __) =>
            {
                if (!_applying)
                {
                    ApplyPreset(_activePreset.Value);
                }
            };
        }

        private void Start()
        {
            PatchSenzeFov();
            if (_applyOnStartup.Value)
            {
                ApplyPreset(_activePreset.Value);
            }
            Logger.LogInfo($"[BodycamPresets v1.1.0] Ready (Preset={_activePreset.Value}, CustomFovOverride={_overrideBodycamFov.Value} @ {_customHorizontalFov.Value:0} deg).");
        }

        private void OnDestroy()
        {
            try { _harmony?.UnpatchSelf(); } catch { }
        }

        private void PatchSenzeFov()
        {
            try
            {
                if (!Chainloader.PluginInfos.TryGetValue(BodycamGuid, out PluginInfo info) || info?.Instance == null)
                {
                    return;
                }

                var asm = info.Instance.GetType().Assembly;
                var ctrlType = asm.GetType("SenzeBodycam.BodyCameraController");
                if (ctrlType == null)
                {
                    Logger.LogWarning("[BodycamPresets] SenzeBodycam.BodyCameraController not found for FOV override.");
                    return;
                }

                // Locate private Camera field and _fieldOfViewOverridden field
                foreach (var f in ctrlType.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (f.FieldType == typeof(Camera) && _cameraField == null) _cameraField = f;
                    if (f.Name == "_fieldOfViewOverridden") _fovOverriddenField = f;
                }

                var applyFov = AccessTools.Method(ctrlType, "ApplyFieldOfView");
                if (applyFov != null)
                {
                    _harmony = new Harmony("com.mrmcclean.bodycampresets");
                    _harmony.Patch(applyFov, postfix: new HarmonyMethod(typeof(BodycamPresetsPlugin), nameof(ApplyFieldOfView_Postfix)));
                    Logger.LogInfo("[BodycamPresets] Patched SenzeBodycam.BodyCameraController.ApplyFieldOfView (60°-145° Horizontal FOV unlocked).");
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[BodycamPresets] FOV patch warning: {ex.Message}");
            }
        }

        private static void ApplyFieldOfView_Postfix(object __instance)
        {
            var inst = Instance;
            if (inst == null || !inst._overrideBodycamFov.Value || __instance == null) return;

            try
            {
                Camera cam = _cameraField?.GetValue(__instance) as Camera;
                if (cam == null) cam = Camera.main;
                if (cam == null) return;

                float hFovDeg = Mathf.Clamp(inst._customHorizontalFov.Value, 60f, 145f);
                float aspect = cam.aspect > 0.1f ? cam.aspect : ((float)Screen.width / Math.Max(1, Screen.height));
                float hRad = hFovDeg * Mathf.Deg2Rad;
                float vRad = 2f * Mathf.Atan(Mathf.Tan(hRad * 0.5f) / aspect);
                float vFovDeg = Mathf.Clamp(vRad * Mathf.Rad2Deg, 35f, 115f);

                cam.fieldOfView = vFovDeg;
                try { cam.GetComponent<CameraLodBiasController>()?.SetBiasByFov(vFovDeg); } catch { }
                if (_fovOverriddenField != null) _fovOverriddenField.SetValue(__instance, true);
            }
            catch { }
        }

        private void Update()
        {
            if (_cyclePresetKey != null && _cyclePresetKey.Value.MainKey != KeyCode.None && _cyclePresetKey.Value.IsDown())
            {
                BodycamPresetMode next = _activePreset.Value == BodycamPresetMode.CustomClear
                    ? BodycamPresetMode.DefaultNoRec
                    : BodycamPresetMode.CustomClear;
                _activePreset.Value = next;
            }
        }

        private void ApplyPreset(BodycamPresetMode mode)
        {
            if (!Chainloader.PluginInfos.TryGetValue(BodycamGuid, out PluginInfo info) || info?.Instance == null)
            {
                Logger.LogWarning("[BodycamPresets] Senze - Bodycam plugin not loaded.");
                return;
            }

            ConfigFile cfg = info.Instance.Config;
            if (cfg == null)
            {
                Logger.LogWarning("[BodycamPresets] Senze - Bodycam ConfigFile is null.");
                return;
            }

            _applying = true;
            bool prevSave = cfg.SaveOnConfigSet;
            try
            {
                cfg.SaveOnConfigSet = false;

                object savedEnabled = TryGetValue(cfg, "00 - General", "Enabled");
                object savedToggleKey = TryGetValue(cfg, "10 - Bodycam", "Toggle Key");

                foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> kvp in cfg)
                {
                    kvp.Value.BoxedValue = kvp.Value.DefaultValue;
                }

                if (mode == BodycamPresetMode.CustomClear)
                {
                    SetEntry(cfg, "12 - Bodycam Motion", "Camera Weight", 0.2f);
                    SetEntry(cfg, "12 - Bodycam Motion", "Movement Intensity", 0.2f);
                    SetEntry(cfg, "12 - Bodycam Motion", "Shot Reaction", 0.15f);
                    SetEntry(cfg, "12.2 - Camera Movement", "Enabled", false);
                    SetEntry(cfg, "12.3 - Camera Shot Roll", "Enabled", false);
                    SetEntry(cfg, "12.3.1 - Camera Impacts", "Enabled", false);
                    SetEntry(cfg, "12.4 - Weapon Movement", "Idle and Walk Motion", 0.15f);

                    SetEntry(cfg, "14 - Bodycam Overlay", "Enabled", false);
                    SetEntry(cfg, "14 - Bodycam Overlay", "Sensor Noise Strength", 0f);
                    SetEntry(cfg, "14.1 - Bodycam Lens", "Enabled", false);
                    SetEntry(cfg, "14.1 - Bodycam Lens", "Fisheye Effect", false);
                    SetEntry(cfg, "14.1 - Bodycam Lens", "Fisheye Strength", 0f);
                    SetEntry(cfg, "14.1 - Bodycam Lens", "Fisheye Edge Crop", 1f);
                    SetEntry(cfg, "14.1 - Bodycam Lens", "Chromatic Aberration", 0f);
                    SetEntry(cfg, "14.1 - Bodycam Lens", "Motion Blur", 0f);
                    SetEntry(cfg, "14.1 - Bodycam Lens", "Edge Vignette", 0f);
                    SetEntry(cfg, "14.3 - Lens Surface", "Milky Lens Smear Visibility", 0f);
                    SetEntry(cfg, "14.4 - Recording HUD", "Enabled", false);
                    SetEntry(cfg, "14.7 - Censorship", "Enabled", false);
                    SetEntry(cfg, "15 - Bodycam Damage Effects", "Enabled", false);
                    SetEntry(cfg, "15 - Bodycam Damage Effects", "Lens Cracks Visibility", 0f);
                }
                else
                {
                    SetEntry(cfg, "14.4 - Recording HUD", "Enabled", false);
                }

                if (savedEnabled != null) SetEntry(cfg, "00 - General", "Enabled", savedEnabled);
                if (savedToggleKey != null) SetEntry(cfg, "10 - Bodycam", "Toggle Key", savedToggleKey);

                cfg.Save();
                Logger.LogInfo($"[BodycamPresets] Applied preset: {mode}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[BodycamPresets] Failed to apply preset {mode}: {ex}");
            }
            finally
            {
                cfg.SaveOnConfigSet = prevSave;
                _applying = false;
            }
        }

        private static object TryGetValue(ConfigFile cfg, string section, string key)
        {
            ConfigDefinition def = new ConfigDefinition(section, key);
            return cfg.TryGetEntry<object>(def, out _) ? cfg[def].BoxedValue : (cfg.ContainsKey(def) ? cfg[def].BoxedValue : null);
        }

        private static void SetEntry(ConfigFile cfg, string section, string key, object value)
        {
            ConfigDefinition def = new ConfigDefinition(section, key);
            if (cfg.ContainsKey(def))
            {
                cfg[def].BoxedValue = value;
            }
        }
    }
}
