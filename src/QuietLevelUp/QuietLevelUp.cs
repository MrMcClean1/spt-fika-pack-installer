using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using EFT.Communications;
using EFT.UI;
using HarmonyLib;

namespace QuietLevelUp
{
    [BepInPlugin("com.mrmcclean.quietlevelup", "Quiet Level Up", "1.0.0")]
    [BepInDependency("com.SPT.core")]
    public class QuietLevelUpPlugin : BaseUnityPlugin
    {
        internal static ConfigEntry<bool> MuteLevelUpSound;

        private void Awake()
        {
            MuteLevelUpSound = Config.Bind("General", "Mute Level-Up Notification Sound", true,
                "Suppresses the sound played when skill or character level-up notifications appear while keeping the visual toast.");

            MethodInfo playSound = AccessTools.Method(typeof(NotifierView), nameof(NotifierView.PlaySound), new[] { typeof(Notification) });
            if (playSound == null)
            {
                Logger.LogError("[QuietLevelUp] Could not locate NotifierView.PlaySound(Notification).");
                return;
            }

            new Harmony("com.mrmcclean.quietlevelup").Patch(
                playSound,
                prefix: new HarmonyMethod(typeof(PlaySoundPatch), nameof(PlaySoundPatch.Prefix)));

            Logger.LogInfo("[QuietLevelUp v1.0.0] Active (level-up notification audio muted, visual toast preserved).");
        }
    }

    internal static class PlaySoundPatch
    {
        public static bool Prefix(Notification notification)
        {
            if (!QuietLevelUpPlugin.MuteLevelUpSound.Value || notification == null)
            {
                return true;
            }

            if (notification is SkillLevelUpNotification || notification is NotificationProfileLevel)
            {
                return false;
            }

            return true;
        }
    }
}
