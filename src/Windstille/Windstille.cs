using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using EFT.Weather;
using HarmonyLib;
using UnityEngine;

namespace Windstille
{
    // Based on Kaanori's Windstille (MIT License).
    // Extended to silence EFT's ambient wind audio loop until heavy rain or a thunderstorm is active,
    // while smoothly ramping storm wind volume up once heavy rain / thunder rolls in.
    [BepInPlugin("com.kaan.windstille", "Windstille", "1.2.0")]
    [BepInDependency("com.SPT.core")]
    public class MainPlugin : BaseUnityPlugin
    {
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> OnlyDuringHeavyRainOrStorm;
        internal static ConfigEntry<float> RainThreshold;
        internal static ConfigEntry<float> ThunderThreshold;
        internal static ConfigEntry<float> CalmWindThreshold;
        internal static ConfigEntry<float> QuietVolume;
        internal static ConfigEntry<float> StormMaxVolume;
        internal static ConfigEntry<bool> DebugLog;

        internal static FieldInfo WindSourceField;
        internal static FieldInfo WindMixSourceField;
        internal static FieldInfo RotHurricaneActiveField;
        internal static FieldInfo RotStormActiveField;

        private void Awake()
        {
            Enabled = Config.Bind("1. General", "Enabled", true,
                "Silence or attenuate EFT's ambient wind loop.");
            OnlyDuringHeavyRainOrStorm = Config.Bind("1. General", "Only Audible During Heavy Rain/Storms", true,
                "When enabled, ambient wind audio stays silent until heavy rain or a thunderstorm is active.");
            RainThreshold = Config.Bind("2. Thresholds", "Rain Threshold for Wind Audio", 0.55f,
                new ConfigDescription("Minimum WeatherCurve.Rain level (0-1) before wind audio fades in. 0.55 = Heavy Rain.",
                    new AcceptableValueRange<float>(0f, 1f)));
            ThunderThreshold = Config.Bind("2. Thresholds", "Thunderstorm Probability Threshold", 0.10f,
                new ConfigDescription("Minimum LightningThunderProbability (0-1) that counts as an active thunderstorm.",
                    new AcceptableValueRange<float>(0f, 1f)));
            CalmWindThreshold = Config.Bind("2. Thresholds", "Calm Wind Threshold", 0.15f,
                new ConfigDescription("Wind magnitude (0-1) considered calm when storm-only gating is disabled.",
                    new AcceptableValueRange<float>(0f, 1f)));
            QuietVolume = Config.Bind("3. Volume", "Quiet Wind Volume", 0f,
                new ConfigDescription("Ambient wind cap outside heavy rain/storms (0 = completely silent).",
                    new AcceptableValueRange<float>(0f, 1f)));
            StormMaxVolume = Config.Bind("3. Volume", "Storm Wind Max Volume", 1f,
                new ConfigDescription("Maximum ambient wind volume during heavy rain or thunderstorms (1 = vanilla max).",
                    new AcceptableValueRange<float>(0f, 1f)));
            DebugLog = Config.Bind("4. Debug", "Log Wind Volume", false,
                "Log calculated ambient wind cap changes to BepInEx log.");

            Type blender = AccessTools.TypeByName("Audio.AmbientSubsystem.WindAmbientBlender");
            if (blender == null)
            {
                Logger.LogError("[Windstille] WindAmbientBlender type not found - plugin inactive.");
                return;
            }
            WindSourceField = AccessTools.Field(blender, "_windSource");
            WindMixSourceField = AccessTools.Field(blender, "_windMixSource");
            MethodInfo updateMethod = AccessTools.Method(blender, "ManualUpdate");
            if (WindSourceField == null || updateMethod == null)
            {
                Logger.LogError("[Windstille] _windSource or ManualUpdate missing.");
                return;
            }

            // Optional integration with Return Of Thunderstorms (static bool fields, not properties)
            Type rotHurricane = AccessTools.TypeByName("ReturnOfThunderstorms.HurricaneDirector");
            if (rotHurricane != null)
            {
                RotHurricaneActiveField = AccessTools.Field(rotHurricane, "Active");
            }
            Type rotPlugin = AccessTools.TypeByName("ReturnOfThunderstorms.Plugin");
            if (rotPlugin != null)
            {
                RotStormActiveField = AccessTools.Field(rotPlugin, "StormActive");
            }

            new Harmony("com.kaan.windstille").Patch(updateMethod,
                postfix: new HarmonyMethod(typeof(WindDamper), nameof(WindDamper.Postfix)));
            Logger.LogInfo("[Windstille v1.2.0] Active (heavy-rain / thunderstorm / RoT hurricane wind gating enabled).");
        }
    }

    internal static class WindDamper
    {
        private static float _lastCap = -1f;

        public static void Postfix(object __instance)
        {
            if (!MainPlugin.Enabled.Value || __instance == null)
            {
                return;
            }
            try
            {
                float windMag = 0f;
                float rain = 0f;
                float thunderProb = 0f;
                WeatherController w = WeatherController.Instance;
                if (w != null && w.WeatherCurve != null)
                {
                    windMag = w.WeatherCurve.Wind.magnitude;
                    rain = w.WeatherCurve.Rain;
                    thunderProb = w.WeatherCurve.LightningThunderProbability;
                }

                bool hurricaneActive = false;
                if (MainPlugin.RotHurricaneActiveField != null)
                {
                    try
                    {
                        hurricaneActive = MainPlugin.RotHurricaneActiveField.GetValue(null) is bool b && b;
                    }
                    catch { }
                }
                if (!hurricaneActive && MainPlugin.RotStormActiveField != null)
                {
                    try
                    {
                        hurricaneActive = MainPlugin.RotStormActiveField.GetValue(null) is bool b2 && b2;
                    }
                    catch { }
                }

                float cap;
                if (MainPlugin.OnlyDuringHeavyRainOrStorm.Value)
                {
                    float rainThresh = MainPlugin.RainThreshold.Value;
                    bool isStorm = thunderProb >= MainPlugin.ThunderThreshold.Value || hurricaneActive;
                    bool isHeavyRain = rain >= rainThresh;

                    if (!isHeavyRain && !isStorm)
                    {
                        cap = MainPlugin.QuietVolume.Value;
                    }
                    else
                    {
                        float rainFactor = isHeavyRain
                            ? (rainThresh >= 1f ? 1f : Mathf.Clamp01((rain - rainThresh) / (1f - rainThresh)))
                            : 0f;
                        float stormFactor = isStorm ? Mathf.Clamp01(Mathf.Max(windMag, 0.35f)) : 0f;
                        float factor = Mathf.Max(rainFactor, stormFactor);
                        cap = Mathf.Lerp(MainPlugin.QuietVolume.Value, MainPlugin.StormMaxVolume.Value, factor);
                    }
                }
                else
                {
                    float thresh = MainPlugin.CalmWindThreshold.Value;
                    if (windMag <= thresh)
                    {
                        cap = MainPlugin.QuietVolume.Value;
                    }
                    else
                    {
                        float ratio = thresh >= 1f ? 1f : Mathf.Clamp01((windMag - thresh) / (1f - thresh));
                        cap = Mathf.Lerp(MainPlugin.QuietVolume.Value, MainPlugin.StormMaxVolume.Value, ratio);
                    }
                }

                ClampSource(MainPlugin.WindSourceField, __instance, cap);
                ClampSource(MainPlugin.WindMixSourceField, __instance, cap);

                if (MainPlugin.DebugLog.Value && Mathf.Abs(cap - _lastCap) > 0.02f)
                {
                    _lastCap = cap;
                    Debug.Log($"[Windstille] rain={rain:0.00} thunder={thunderProb:0.00} hurricane={hurricaneActive} wind={windMag:0.00} -> cap={cap:0.00}");
                }
            }
            catch
            {
            }
        }

        private static void ClampSource(FieldInfo field, object instance, float cap)
        {
            if (field == null) return;
            AudioSource src = field.GetValue(instance) as AudioSource;
            if (src != null && src.volume > cap)
            {
                src.volume = cap;
            }
        }
    }
}
