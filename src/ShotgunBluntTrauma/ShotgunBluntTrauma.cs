using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace ShotgunBluntTrauma
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class ShotgunBluntTraumaPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.mrmcclean.shotgunblunttrauma";
        public const string PluginName = "Shotgun Blunt Force Trauma";
        public const string PluginVersion = "1.0.0";

        internal static ShotgunBluntTraumaPlugin Instance;
        internal static ManualLogSource Log;

        private Harmony _harmony;

        public ConfigEntry<bool> EnableForPlayers;
        public ConfigEntry<bool> EnableForBots;
        public ConfigEntry<float> BluntDamageRatio;
        public ConfigEntry<float> MaxBluntPerPellet;
        public ConfigEntry<float> StaminaShockRatio;
        public ConfigEntry<bool> EnableHelmetContusion;

        private static FieldInfo _staminaField;
        private static FieldInfo _staminaCurrentField;
        private static MethodInfo _doContusionMethod;
        private static bool _inBluntApply;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            const string sec = "1. Blunt Force Trauma";
            EnableForPlayers = Config.Bind(sec, "Enable For Players", true,
                "Apply realistic blunt force trauma (extra HP bruising + stamina shock) when human player shotgun hits are stopped by armor.");
            EnableForBots = Config.Bind(sec, "Enable For Bots", false,
                "Optional (OFF by default): Also allow AI bot shotguns to deal enhanced blunt force trauma.");
            BluntDamageRatio = Config.Bind(sec, "Blunt Damage Ratio", 0.22f,
                new ConfigDescription("Fraction of blocked/absorbed shotgun impact energy transferred as blunt force trauma damage.", new AcceptableValueRange<float>(0.05f, 0.60f)));
            MaxBluntPerPellet = Config.Bind(sec, "Max Blunt Damage Per Hit", 45f,
                new ConfigDescription("Hard cap on bonus blunt trauma damage from a single slug or pellet.", new AcceptableValueRange<float>(5f, 100f)));
            StaminaShockRatio = Config.Bind(sec, "Stamina Shock Multiplier", 0.14f,
                new ConfigDescription("Stamina knocked out of the armored target relative to blocked shotgun damage.", new AcceptableValueRange<float>(0f, 0.5f)));
            EnableHelmetContusion = Config.Bind(sec, "Helmet Impact Concussion", true,
                "Apply brief concussion when a helmet stops a heavy shotgun slug or pellet.");

            InitReflection();

            _harmony = new Harmony(PluginGuid);
            var applyDmg = AccessTools.Method(
                typeof(Player),
                "ApplyDamageInfo",
                new[] { typeof(DamageInfo), typeof(EBodyPart), typeof(EBodyPartColliderType), typeof(float) });

            if (applyDmg != null)
            {
                _harmony.Patch(applyDmg, postfix: new HarmonyMethod(typeof(ShotgunBluntTraumaPlugin), nameof(ApplyDamageInfo_Postfix)));
                Log.LogInfo($"[{PluginName} v{PluginVersion}] Loaded (Players={EnableForPlayers.Value}, Bots={EnableForBots.Value}, Ratio={BluntDamageRatio.Value:0.##}).");
            }
            else
            {
                Log.LogError($"[{PluginName}] Could not locate Player.ApplyDamageInfo!");
            }
        }

        private void OnDestroy()
        {
            try { _harmony?.UnpatchSelf(); } catch { }
        }

        private static void InitReflection()
        {
            try
            {
                var physField = AccessTools.Field(typeof(Player), "Physical");
                if (physField != null)
                {
                    _staminaField = AccessTools.Field(physField.FieldType, "Stamina");
                    if (_staminaField != null)
                    {
                        _staminaCurrentField = AccessTools.Field(_staminaField.FieldType, "Current");
                    }
                }
                _doContusionMethod = AccessTools.Method(typeof(ActiveHealthController), "DoContusion", new[] { typeof(float), typeof(float) });
            }
            catch { }
        }

        private static bool IsShotgunWeapon(Item weaponItem)
        {
            if (weaponItem is Weapon w && w.Template != null)
            {
                if (!string.IsNullOrEmpty(w.Template.weapClass) &&
                    w.Template.weapClass.Equals("shotgun", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                string cal = w.Template.ammoCaliber ?? "";
                if (cal.IndexOf("12g", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cal.IndexOf("20g", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cal.IndexOf("23x75", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cal.IndexOf("410", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cal.IndexOf("10g", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cal.IndexOf("4g", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cal.IndexOf("700", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static void ApplyDamageInfo_Postfix(Player __instance, DamageInfo damageInfo, EBodyPart bodyPartType, float absorbed)
        {
            var inst = Instance;
            if (inst == null || _inBluntApply || __instance == null) return;
            if (__instance.HealthController == null || !__instance.HealthController.IsAlive) return;

            // Only apply when armor actually absorbed/blocked a shotgun hit
            bool armorBlocked = absorbed > 0.5f || damageInfo.BlockedBy != null || damageInfo.DeflectedBy != null;
            if (!armorBlocked) return;

            if (!IsShotgunWeapon(damageInfo.Weapon)) return;

            var attacker = damageInfo.Player?.iPlayer;
            if (attacker == null || attacker == (IPlayer)__instance) return;

            bool attackerIsBot = attacker.IsAI;
            if (attackerIsBot && !inst.EnableForBots.Value) return;
            if (!attackerIsBot && !inst.EnableForPlayers.Value) return;

            try
            {
                _inBluntApply = true;

                float impactEnergy = Math.Max(absorbed, damageInfo.Damage);
                if (impactEnergy <= 0.5f) return;

                float bonusBlunt = Mathf.Clamp(
                    impactEnergy * inst.BluntDamageRatio.Value,
                    1.5f,
                    inst.MaxBluntPerPellet.Value);

                var ahc = __instance.ActiveHealthController;
                if (ahc != null)
                {
                    ahc.ChangeHealth(bodyPartType, -bonusBlunt, default(DamageInfo));

                    if (inst.EnableHelmetContusion.Value && bodyPartType == EBodyPart.Head && impactEnergy >= 20f && _doContusionMethod != null)
                    {
                        try { _doContusionMethod.Invoke(ahc, new object[] { 2.5f, 0.45f }); } catch { }
                    }
                }

                // Kinetic stamina shock on armored target
                float shock = impactEnergy * inst.StaminaShockRatio.Value;
                if (shock > 0.5f && __instance.Physical != null && _staminaField != null && _staminaCurrentField != null)
                {
                    var stamObj = _staminaField.GetValue(__instance.Physical);
                    if (stamObj != null)
                    {
                        float cur = (float)_staminaCurrentField.GetValue(stamObj);
                        _staminaCurrentField.SetValue(stamObj, Math.Max(0f, cur - shock));
                    }
                }
            }
            catch { }
            finally
            {
                _inBluntApply = false;
            }
        }
    }
}
