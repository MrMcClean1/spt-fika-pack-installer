using System;
using System.Reflection;
using System.Threading.Tasks;
using BepInEx;
using EFT;
using EFT.Hideout;
using HarmonyLib;

namespace HideoutInitFix
{
    [BepInPlugin("com.mrmcclean.hideoutinitfix", "Hideout Init Race Fix", "1.0.0")]
    [BepInDependency("com.SPT.core")]
    public class HideoutInitFixPlugin : BaseUnityPlugin
    {
        internal static BepInEx.Logging.ManualLogSource Log;
        internal static Task ActiveHideoutInitTask;
        internal static MethodInfo MainMenuInitMethod;

        private void Awake()
        {
            Log = Logger;

            MethodInfo hideoutInit = AccessTools.Method(typeof(HideoutRepresentation), nameof(HideoutRepresentation.Init), new[] { typeof(IEftSession) });
            MainMenuInitMethod = AccessTools.Method(typeof(MainMenuShowOperation), nameof(MainMenuShowOperation.Init), Type.EmptyTypes);

            if (hideoutInit == null || MainMenuInitMethod == null)
            {
                Logger.LogError("[HideoutInitFix] Failed to find HideoutRepresentation.Init or MainMenuShowOperation.Init.");
                return;
            }

            var harmony = new Harmony("com.mrmcclean.hideoutinitfix");
            harmony.Patch(hideoutInit,
                postfix: new HarmonyMethod(typeof(HideoutInitCapturePatch), nameof(HideoutInitCapturePatch.Postfix)));
            harmony.Patch(MainMenuInitMethod,
                prefix: new HarmonyMethod(typeof(MainMenuAwaitHideoutPatch), nameof(MainMenuAwaitHideoutPatch.Prefix)));

            Logger.LogInfo("[HideoutInitFix v1.0.0] Active (ensures HideoutRepresentation.Init finishes before MainMenuShowOperation.Init).");
        }
    }

    internal static class HideoutInitCapturePatch
    {
        public static void Postfix(Task __result)
        {
            if (__result != null)
            {
                HideoutInitFixPlugin.ActiveHideoutInitTask = __result;
            }
        }
    }

    internal static class MainMenuAwaitHideoutPatch
    {
        private static bool _bypass;

        public static bool Prefix(MainMenuShowOperation __instance, ref Task __result)
        {
            if (_bypass)
            {
                return true;
            }

            Task pending = HideoutInitFixPlugin.ActiveHideoutInitTask;
            if (pending == null || pending.IsCompleted)
            {
                return true;
            }

            HideoutInitFixPlugin.Log.LogInfo("[HideoutInitFix] HideoutRepresentation.Init still in flight — awaiting completion before MainMenuShowOperation.Init...");
            __result = AwaitThenInitAsync(__instance, pending);
            return false;
        }

        private static async Task AwaitThenInitAsync(MainMenuShowOperation instance, Task hideoutTask)
        {
            try
            {
                Task completed = await Task.WhenAny(hideoutTask, Task.Delay(30000));
                if (completed == hideoutTask)
                {
                    await hideoutTask;
                    HideoutInitFixPlugin.Log.LogInfo("[HideoutInitFix] HideoutRepresentation.Init completed — resuming MainMenuShowOperation.Init.");
                }
                else
                {
                    HideoutInitFixPlugin.Log.LogWarning("[HideoutInitFix] Timed out waiting 30s for HideoutRepresentation.Init — continuing anyway.");
                }
            }
            catch (Exception ex)
            {
                HideoutInitFixPlugin.Log.LogWarning($"[HideoutInitFix] HideoutRepresentation.Init faulted: {ex.Message}");
            }

            Task inner;
            _bypass = true;
            try
            {
                inner = (Task)HideoutInitFixPlugin.MainMenuInitMethod.Invoke(instance, null);
            }
            finally
            {
                _bypass = false;
            }

            if (inner != null)
            {
                await inner;
            }
        }
    }
}
