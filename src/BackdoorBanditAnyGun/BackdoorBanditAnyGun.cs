using System;
using System.Reflection;
using BepInEx;
using EFT;
using EFT.Ballistics;
using EFT.Interactive;
using HarmonyLib;
using Koenigz.PerfectCulling;
using UnityEngine;

namespace BackdoorBanditAnyGun
{
    [BepInPlugin("com.mrmcclean.backdoorbandit.anygun", "Backdoor Bandit Semi-Pleb Any Gun & SPT 4.1 Fix", "1.2.0")]
    [BepInDependency("com.dvize.BackdoorBandit", BepInDependency.DependencyFlags.HardDependency)]
    public class BackdoorBanditAnyGunPlugin : BaseUnityPlugin
    {
        internal static FieldInfo SemiPlebField;
        internal static BepInEx.Logging.ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            Harmony harmony = new Harmony("com.mrmcclean.backdoorbandit.anygun");

            // 1. Fix SPT 4.1.x AmbiguousMatchException in DoorBreach's ActionMenuDoorPatch & ActionMenuKeyCardPatch.
            PatchTargetMethod(
                harmony,
                "DoorBreach.Patches.ActionMenuDoorPatch",
                nameof(ActionMenuTargetFix.DoorTargetPrefix));

            PatchTargetMethod(
                harmony,
                "DoorBreach.Patches.ActionMenuKeyCardPatch",
                nameof(ActionMenuTargetFix.KeyCardTargetPrefix));

            // 2. Fix SPT 4.1.x renamed-field crash in DoorBreach's PerfectCullingNullRefPatch
            // (looks for obfuscated Int_0 / RuntimeGroupContent_0 which were deobfuscated in SPT 4.1 to
            // runtimeGroupDataSize / _runtimeGroupData). Without skipping it, DoorBreachPlugin.Awake()
            // aborts right before OnGameStartedPatch.Enable(), so doors never get Hitpoints components!
            Type modulePatchType = AccessTools.TypeByName("SPT.Reflection.Patching.ModulePatch");
            MethodInfo enableMethod = modulePatchType != null ? AccessTools.Method(modulePatchType, "Enable") : null;
            if (enableMethod != null)
            {
                harmony.Patch(
                    enableMethod,
                    prefix: new HarmonyMethod(typeof(PerfectCullingSpt41Fix), nameof(PerfectCullingSpt41Fix.SkipBrokenPatchPrefix)));
            }

            // Install clean SPT 4.1 null-safe replacement for PerfectCullingBakeGroup.Toggle(bool).
            MethodInfo toggleMethod = AccessTools.Method(typeof(PerfectCullingBakeGroup), nameof(PerfectCullingBakeGroup.Toggle), new[] { typeof(bool) });
            if (toggleMethod != null)
            {
                harmony.Patch(
                    toggleMethod,
                    prefix: new HarmonyMethod(typeof(PerfectCullingSpt41Fix), nameof(PerfectCullingSpt41Fix.TogglePrefix)));
            }

            // 3. Allow any firearm bullet hit to damage non-blacklisted locked doors when semiPlebMode = true.
            Type pluginType = AccessTools.TypeByName("DoorBreach.DoorBreachPlugin");
            Type dmgUtilType = AccessTools.TypeByName("DoorBreach.DamageUtility");
            if (pluginType == null || dmgUtilType == null)
            {
                Logger.LogError("[BackdoorBanditAnyGun] Could not locate DoorBreach types.");
                return;
            }

            SemiPlebField = AccessTools.Field(pluginType, "SemiPlebMode");
            MethodInfo checkDoor = AccessTools.Method(dmgUtilType, "CheckDoorWeaponAndAmmo",
                new[] { typeof(DamageInfo), typeof(bool).MakeByRefType() });

            if (SemiPlebField == null || checkDoor == null)
            {
                Logger.LogError("[BackdoorBanditAnyGun] Could not locate SemiPlebMode or CheckDoorWeaponAndAmmo.");
                return;
            }

            harmony.Patch(
                checkDoor,
                postfix: new HarmonyMethod(typeof(SemiPlebAnyGunPatch), nameof(SemiPlebAnyGunPatch.Postfix)));

            Logger.LogInfo("[BackdoorBanditAnyGun v1.2.0] Active (SPT 4.1 ActionMenu + PerfectCulling fixes + any firearm works on Semi-Pleb doors; blacklisted high-value rooms remain protected).");
        }

        private static void PatchTargetMethod(Harmony harmony, string patchTypeName, string prefixMethodName)
        {
            Type patchType = AccessTools.TypeByName(patchTypeName);
            MethodInfo getTarget = patchType != null
                ? AccessTools.Method(patchType, "GetTargetMethod")
                : null;

            if (getTarget == null)
            {
                Log.LogWarning($"[BackdoorBanditAnyGun] Could not find {patchTypeName}.GetTargetMethod");
                return;
            }

            harmony.Patch(
                getTarget,
                prefix: new HarmonyMethod(typeof(ActionMenuTargetFix), prefixMethodName));
        }
    }

    internal static class PerfectCullingSpt41Fix
    {
        public static bool SkipBrokenPatchPrefix(object __instance)
        {
            if (__instance != null && __instance.GetType().FullName == "DoorBreach.Patches.PerfectCullingNullRefPatch")
            {
                BackdoorBanditAnyGunPlugin.Log?.LogInfo("[BackdoorBanditAnyGun] Replaced outdated DoorBreach.PerfectCullingNullRefPatch with SPT 4.1 version so OnGameStartedPatch enables cleanly.");
                return false;
            }
            return true;
        }

        public static bool TogglePrefix(
            PerfectCullingBakeGroup __instance,
            ref int ___runtimeGroupDataSize,
            PerfectCullingBakeGroup.RuntimeGroupContent[] ____runtimeGroupData,
            bool rendererEnabled)
        {
            if (__instance.runtimeProxies != null)
            {
                for (int i = 0; i < __instance.runtimeProxies.Length; i++)
                {
                    Renderer r = __instance.runtimeProxies[i];
                    if (r != null) r.enabled = !rendererEnabled;
                }
            }

            if (__instance.cullingLightObjects != null)
            {
                for (int i = 0; i < __instance.cullingLightObjects.Length; i++)
                {
                    CullingObject c = __instance.cullingLightObjects[i];
                    if (c != null) c.SetAutocullVisibility(rendererEnabled);
                }
            }

            if (__instance.analyticSources != null)
            {
                for (int i = 0; i < __instance.analyticSources.Length; i++)
                {
                    AnalyticSource s = __instance.analyticSources[i];
                    if (s != null) s.IsAutocullVisible = rendererEnabled;
                }
            }

            if (__instance.screenDistanceSwitcher != null)
            {
                __instance.screenDistanceSwitcher.IsBakedAutocullVisible = rendererEnabled;
            }

            if (____runtimeGroupData != null)
            {
                if (___runtimeGroupDataSize > ____runtimeGroupData.Length)
                {
                    ___runtimeGroupDataSize = ____runtimeGroupData.Length;
                }

                for (int i = 0; i < ___runtimeGroupDataSize; i++)
                {
                    Renderer r = ____runtimeGroupData[i].Renderer;
                    if (r != null) r.enabled = rendererEnabled;
                }
            }

            return false;
        }
    }

    internal static class ActionMenuTargetFix
    {
        public static bool DoorTargetPrefix(ref MethodBase __result)
        {
            MethodInfo target = AccessTools.Method(
                typeof(InteractionContextHelper),
                nameof(InteractionContextHelper.GetAvailableActions),
                new[] { typeof(GamePlayerOwner), typeof(Door) });

            if (target != null)
            {
                __result = target;
                return false;
            }

            BackdoorBanditAnyGunPlugin.Log?.LogWarning("[BackdoorBanditAnyGun] Could not resolve InteractionContextHelper.GetAvailableActions(GamePlayerOwner, Door)");
            return true;
        }

        public static bool KeyCardTargetPrefix(ref MethodBase __result)
        {
            MethodInfo target = AccessTools.Method(
                typeof(InteractionContextHelper),
                nameof(InteractionContextHelper.GetAvailableActions),
                new[] { typeof(GamePlayerOwner), typeof(KeycardDoor), typeof(bool) });

            if (target != null)
            {
                __result = target;
                return false;
            }

            BackdoorBanditAnyGunPlugin.Log?.LogWarning("[BackdoorBanditAnyGun] Could not resolve InteractionContextHelper.GetAvailableActions(GamePlayerOwner, KeycardDoor, bool)");
            return true;
        }
    }

    internal static class SemiPlebAnyGunPatch
    {
        public static void Postfix(DamageInfo damageInfo, ref bool validDamage)
        {
            if (validDamage) return;
            if (BackdoorBanditAnyGunPlugin.SemiPlebField == null) return;

            bool semiPleb = BackdoorBanditAnyGunPlugin.SemiPlebField.GetValue(null) is bool b && b;
            if (!semiPleb) return;

            if (damageInfo.Weapon != null && damageInfo.DamageType == EDamageType.Bullet)
            {
                validDamage = true;
            }
        }
    }
}
