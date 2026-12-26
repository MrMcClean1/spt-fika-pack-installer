using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Ragfair;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace PackTweaks;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.mrmcclean.packtweaks";
    public string Name { get; init; } = "PackTweaks (No Scav Karma Loss, No Frostbite, No FiR, Lv1 Flea, No Weight Limits, 3x Skills + No Fatigue, 3x XP, 1x Food/Water Decay, 3x Hideout, 1-2h Insurance, +15m Raids, All Outfits Unlocked, Toggleable Perfect 100% Repair)";
    public string Author { get; init; } = "MrMcClean1";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new(1, 10, 0);
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; } = "https://github.com/MrMcClean1/spt-fika-pack-installer";
    public bool? IsBundleMod { get; init; } = false;
    public string License { get; init; } = "MIT";
}

public record PerfectRepairSyncPayload : IRequestData
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
}

internal static class PackTweaksRepairState
{
    // Enabled by default; synced live from client F12 toggle via /packtweaks/repair/set
    public static volatile bool PerfectRepairEnabled = true;
    private static Harmony? _harmony;

    public static bool EnsurePatched(ISptLogger<PackTweaksMod> logger)
    {
        if (_harmony is not null) return true;
        try
        {
            _harmony = new Harmony("com.mrmcclean.packtweaks.perfectrepair");
            var target = typeof(RepairHelper).GetMethod(
                nameof(RepairHelper.UpdateItemDurability),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (target is null)
            {
                logger.Error("[PackTweaks] Could not locate RepairHelper.UpdateItemDurability for Perfect Repair patch.");
                return false;
            }

            var prefix = new HarmonyMethod(typeof(PackTweaksRepairState), nameof(UpdateItemDurability_Prefix));
            var postfix = new HarmonyMethod(typeof(PackTweaksRepairState), nameof(UpdateItemDurability_Postfix));
            _harmony.Patch(target, prefix: prefix, postfix: postfix);
            return true;
        }
        catch (Exception ex)
        {
            logger.Error($"[PackTweaks] Failed to patch RepairHelper.UpdateItemDurability: {ex.Message}");
            return false;
        }
    }

    private static double GetTemplateMaxDurability(TemplateItem? details, UpdRepairable? rep)
    {
        double tplMax = details?.Properties?.MaxDurability ?? details?.Properties?.Durability ?? 0d;
        if (tplMax <= 0d) tplMax = rep?.MaxDurability ?? 100d;
        return tplMax > 0d ? tplMax : 100d;
    }

    private static void UpdateItemDurability_Prefix(
        Item itemToRepair,
        TemplateItem itemToRepairDetails,
        double amountToRepair,
        ref bool applyMaxDurabilityDegradation,
        out double __state)
    {
        __state = 0d;
        if (!PerfectRepairEnabled) return;
        var rep = itemToRepair?.Upd?.Repairable;
        if (rep is null) return;

        // Disable new max durability degradation completely
        applyMaxDurabilityDegradation = false;

        double tplMax = GetTemplateMaxDurability(itemToRepairDetails, rep);
        double curDur = rep.Durability ?? 0d;
        double curMax = rep.MaxDurability ?? tplMax;
        double desired = Math.Min(tplMax, Math.Round(curDur + amountToRepair, 2));
        if (desired >= tplMax - 0.15d) desired = tplMax;

        // Raise MaxDurability past any existing red area up to TemplateDurability
        double newMax = Math.Max(curMax, desired);
        if (newMax >= tplMax - 0.15d) newMax = tplMax;
        rep.MaxDurability = newMax;
        __state = newMax;
    }

    private static void UpdateItemDurability_Postfix(
        Item itemToRepair,
        TemplateItem itemToRepairDetails,
        double __state)
    {
        if (!PerfectRepairEnabled) return;
        var rep = itemToRepair?.Upd?.Repairable;
        if (rep is null) return;

        double tplMax = GetTemplateMaxDurability(itemToRepairDetails, rep);
        double targetMax = Math.Max(__state, rep.MaxDurability ?? 0d);
        if (targetMax > tplMax) targetMax = tplMax;
        if (targetMax >= tplMax - 0.15d) targetMax = tplMax;

        rep.MaxDurability = targetMax;
        double curDur = rep.Durability ?? 0d;
        if (curDur >= targetMax - 0.15d)
        {
            rep.Durability = targetMax;
        }
    }
}

[Injectable]
public class PackTweaksRepairRouter(JsonUtil jsonUtil, ISptLogger<PackTweaksMod> logger) : StaticRouter(jsonUtil, [
    new RouteAction<EmptyRequestData>("/packtweaks/repair/get", (_, _, _, _, _) =>
        ValueTask.FromResult(JsonSerializer.Serialize(new PerfectRepairSyncPayload { Enabled = PackTweaksRepairState.PerfectRepairEnabled }))),
    new RouteAction<PerfectRepairSyncPayload>("/packtweaks/repair/set", (_, info, _, _, _) =>
    {
        if (info is not null)
        {
            PackTweaksRepairState.PerfectRepairEnabled = info.Enabled;
            logger.Info($"[PackTweaks] Perfect 100% Repair set to {(info.Enabled ? "ENABLED" : "DISABLED")} via client toggle.");
        }
        return ValueTask.FromResult(JsonSerializer.Serialize(new PerfectRepairSyncPayload { Enabled = PackTweaksRepairState.PerfectRepairEnabled }));
    })
]);

[Injectable(TypePriority = OnLoadOrder.PostLoad + 50)]
public class PackTweaksMod(
    ISptLogger<PackTweaksMod> logger,
    BotTable botTable,
    GlobalTable globalTable,
    TemplateTable templateTable,
    HideoutTable hideoutTable,
    LocationTable locationTable,
    TradersTable tradersTable,
    SeasonalEventConfig seasonalEventConfig,
    QuestConfig questConfig,
    RagfairConfig ragfairConfig,
    SaveServer saveServer) : IOnLoad
{
    private const double HideoutSpeedMultiplier = 3.0d;
    private const double SkillRateMultiplier = 3.0d;
    private const double XpMultiplier = 3.0d;
    private const int RaidTimerBonusMinutes = 15;

    private static int ClearQuestConditionsFir(IEnumerable<QuestCondition>? conditions)
    {
        if (conditions is null) return 0;
        int cleared = 0;
        foreach (var cond in conditions)
        {
            if (cond is null) continue;
            if (cond.OnlyFoundInRaid == true)
            {
                cond.OnlyFoundInRaid = false;
                cleared++;
            }
        }
        return cleared;
    }

    private static (int firCleared, int timersSpedUp) UpdateHideoutAreas(IEnumerable<HideoutArea>? areas)
    {
        if (areas is null) return (0, 0);
        int firCleared = 0;
        int timersSpedUp = 0;
        foreach (var area in areas)
        {
            if (area?.Stages is null) continue;
            foreach (var stage in area.Stages.Values)
            {
                if (stage is null) continue;
                if (stage.ConstructionTime is > 0d)
                {
                    stage.ConstructionTime = Math.Max(1d, Math.Round(stage.ConstructionTime.Value / HideoutSpeedMultiplier));
                    timersSpedUp++;
                }
                if (stage.Requirements is not null)
                {
                    foreach (var req in stage.Requirements)
                    {
                        if (req?.IsSpawnedInSession == true)
                        {
                            req.IsSpawnedInSession = false;
                            firCleared++;
                        }
                    }
                }
                if (stage.Improvements is not null)
                {
                    foreach (var imp in stage.Improvements)
                    {
                        if (imp is null) continue;
                        if (imp.ImprovementTime is > 0d)
                        {
                            imp.ImprovementTime = Math.Max(1d, Math.Round(imp.ImprovementTime.Value / HideoutSpeedMultiplier));
                            timersSpedUp++;
                        }
                        if (imp.Requirements is null) continue;
                        foreach (var req in imp.Requirements)
                        {
                            if (req?.IsSpawnedInSession == true)
                            {
                                req.IsSpawnedInSession = false;
                                firCleared++;
                            }
                        }
                    }
                }
            }
        }
        return (firCleared, timersSpedUp);
    }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        // 1. Clamp all negative Scav Karma penalties to 0 (karma can only go up, never down)
        int clampedBots = 0;
        int clampedEntries = 0;
        foreach (var (_, botType) in botTable.Types)
        {
            var standing = botType?.BotExperience?.StandingForKill;
            if (standing is null) continue;

            bool botModified = false;
            foreach (var key in standing.Keys.ToList())
            {
                if (standing[key] < 0d)
                {
                    standing[key] = 0d;
                    clampedEntries++;
                    botModified = true;
                }
            }
            if (botModified) clampedBots++;
        }

        // 2. Disable Frostbite debuffs completely (zero chance/duration/value on every Frostbite buff)
        int clearedBuffs = 0;
        var buffs = globalTable.Configuration?.Health?.Effects?.Stimulator?.Buffs;
        if (buffs is not null && buffs.TryGetValue("Buffs_Frostbite", out var frostbiteBuffs) && frostbiteBuffs is not null)
        {
            foreach (Buff buff in frostbiteBuffs)
            {
                buff.Chance = 0d;
                buff.Duration = 0d;
                buff.Value = 0d;
                clearedBuffs++;
            }
        }

        // 3. Disable Christmas Khorovod frostbite seasonal event flag
        int disabledKhorovod = 0;
        if (seasonalEventConfig?.Events is not null)
        {
            foreach (var ev in seasonalEventConfig.Events)
            {
                if (ev?.Settings?.EnableKhorvodEvent == true)
                {
                    ev.Settings.EnableKhorvodEvent = false;
                    disabledKhorovod++;
                }
            }
        }

        // 4. Remove Found-in-Raid (FiR) requirement from all quests, achievements, and prestige conditions
        int clearedQuestFir = 0;
        if (templateTable.Quests is not null)
        {
            foreach (var quest in templateTable.Quests.Values)
            {
                var c = quest?.Conditions;
                if (c is null) continue;
                clearedQuestFir += ClearQuestConditionsFir(c.AvailableForStart);
                clearedQuestFir += ClearQuestConditionsFir(c.AvailableForFinish);
                clearedQuestFir += ClearQuestConditionsFir(c.Fail);
                clearedQuestFir += ClearQuestConditionsFir(c.Started);
                clearedQuestFir += ClearQuestConditionsFir(c.Success);
            }
        }

        int clearedAchPrestigeFir = 0;
        foreach (var achList in new[] { templateTable.Achievements, templateTable.CustomAchievements })
        {
            if (achList is null) continue;
            foreach (var ach in achList)
            {
                var c = ach?.Conditions;
                if (c is null) continue;
                clearedAchPrestigeFir += ClearQuestConditionsFir(c.AvailableForStart);
                clearedAchPrestigeFir += ClearQuestConditionsFir(c.AvailableForFinish);
                clearedAchPrestigeFir += ClearQuestConditionsFir(c.Fail);
                clearedAchPrestigeFir += ClearQuestConditionsFir(c.Started);
                clearedAchPrestigeFir += ClearQuestConditionsFir(c.Success);
            }
        }
        if (templateTable.Prestige?.Elements is not null)
        {
            foreach (var pe in templateTable.Prestige.Elements)
            {
                clearedAchPrestigeFir += ClearQuestConditionsFir(pe?.Conditions);
            }
        }

        // 5. Remove FiR requirement from daily/weekly/scav repeatable quest generation
        int clearedRepeatableFir = 0;
        if (questConfig?.RepeatableQuests is not null)
        {
            foreach (var rq in questConfig.RepeatableQuests)
            {
                var completions = rq?.QuestConfig?.CompletionConfig;
                if (completions is null) continue;
                foreach (var cc in completions)
                {
                    if (cc is not null && cc.RequiredItemsAreFiR)
                    {
                        cc.RequiredItemsAreFiR = false;
                        clearedRepeatableFir++;
                    }
                }
            }
        }

        // 6. Remove FiR requirement AND speed up Hideout build/improvement/craft timers (3x faster)
        int clearedHideoutFir = 0;
        int spedUpHideoutTimers = 0;
        var a1 = UpdateHideoutAreas(hideoutTable.Areas);
        clearedHideoutFir += a1.firCleared;
        spedUpHideoutTimers += a1.timersSpedUp;
        var a2 = UpdateHideoutAreas(hideoutTable.CustomAreas);
        clearedHideoutFir += a2.firCleared;
        spedUpHideoutTimers += a2.timersSpedUp;

        if (hideoutTable.Customisation?.Globals is not null)
        {
            foreach (var g in hideoutTable.Customisation.Globals)
            {
                clearedHideoutFir += ClearQuestConditionsFir(g?.Conditions);
            }
        }
        if (hideoutTable.Customisation?.Slots is not null)
        {
            foreach (var s in hideoutTable.Customisation.Slots)
            {
                clearedHideoutFir += ClearQuestConditionsFir(s?.Conditions);
            }
        }
        if (hideoutTable.Production?.Recipes is not null)
        {
            foreach (var recipe in hideoutTable.Production.Recipes)
            {
                if (recipe is null) continue;
                if (recipe.ProductionTime is > 0d)
                {
                    recipe.ProductionTime = Math.Max(1d, Math.Round(recipe.ProductionTime.Value / HideoutSpeedMultiplier));
                    spedUpHideoutTimers++;
                }
                if (recipe.Requirements is null) continue;
                foreach (var req in recipe.Requirements)
                {
                    if (req?.IsSpawnedInSession == true)
                    {
                        req.IsSpawnedInSession = false;
                        clearedHideoutFir++;
                    }
                }
            }
        }

        // 7. Unlock Flea Market at Level 1, disable Tiered Flea level locks, and remove Flea FiR listing restriction
        if (globalTable.Configuration?.RagFair is not null)
        {
            globalTable.Configuration.RagFair.MinUserLevel = 1;
            globalTable.Configuration.RagFair.IsOnlyFoundInRaidAllowed = false;
        }
        if (ragfairConfig?.TieredFlea is not null)
        {
            ragfairConfig.TieredFlea.Enabled = false;
            ragfairConfig.TieredFlea.AmmoTiersEnabled = false;
        }

        // 8. Faster Insurance return (1-2 hours for all insuring traders)
        int tunedInsurers = 0;
        foreach (var trader in tradersTable.Values)
        {
            var ins = trader?.Base?.Insurance;
            if (ins?.Availability == true)
            {
                ins.MinReturnHour = 1;
                ins.MaxReturnHour = 2;
                tunedInsurers++;
            }
        }

        // 9. Longer Raid Timers (+15 minutes on all playable maps)
        int extendedMaps = 0;
        var playableLocations = new Location?[]
        {
            locationTable.Bigmap,
            locationTable.Factory4Day,
            locationTable.Factory4Night,
            locationTable.Interchange,
            locationTable.Laboratory,
            locationTable.Lighthouse,
            locationTable.RezervBase,
            locationTable.Shoreline,
            locationTable.TarkovStreets,
            locationTable.Labyrinth,
            locationTable.Woods,
            locationTable.Sandbox,
            locationTable.SandboxHigh
        };
        foreach (var loc in playableLocations)
        {
            var b = loc?.Base;
            if (b is null) continue;
            bool modified = false;
            if (b.EscapeTimeLimit is > 0d) { b.EscapeTimeLimit += RaidTimerBonusMinutes; modified = true; }
            if (b.EscapeTimeLimitPVE is > 0) { b.EscapeTimeLimitPVE += RaidTimerBonusMinutes; modified = true; }
            if (b.EscapeTimeLimitCoop is > 0) { b.EscapeTimeLimitCoop += RaidTimerBonusMinutes; modified = true; }
            if (modified) extendedMaps++;
        }

        // 10. Disable carry weight / overweight limits (no yellow/red overweight, walk/sprint speed or stamina penalties)
        int weightVectorsUpdated = 0;
        var noWeight = new Vector3 { X = 9999f, Y = 99999f, Z = 0f };
        var stamina = globalTable.Configuration?.Stamina;
        if (stamina is not null)
        {
            stamina.BaseOverweightLimits = noWeight;
            stamina.SprintOverweightLimits = noWeight;
            stamina.WalkOverweightLimits = noWeight;
            stamina.WalkSpeedOverweightLimits = noWeight;
            weightVectorsUpdated += 4;
        }
        var inertia = globalTable.Configuration?.Inertia;
        if (inertia is not null)
        {
            inertia.InertiaLimits = noWeight;
            weightVectorsUpdated++;
        }
        if (globalTable.Configuration is not null)
        {
            globalTable.Configuration.SkillEnduranceWeightThreshold = 1d;

            // 11. All skills level up 3x faster + disable all skill fatigue completely
            globalTable.Configuration.WeaponSkillProgressRate *= SkillRateMultiplier;
            globalTable.Configuration.SkillFreshPoints *= SkillRateMultiplier;
            globalTable.Configuration.SkillFatiguePerPoint = 0d;
            globalTable.Configuration.SkillMinEffectiveness = 1d;
            globalTable.Configuration.SkillPointsBeforeFatigue = 9999d;
            globalTable.Configuration.SkillFatigueReset = 1d;
            if (globalTable.Configuration.SkillsSettings is not null)
            {
                globalTable.Configuration.SkillsSettings.SkillProgressRate *= SkillRateMultiplier;
                globalTable.Configuration.SkillsSettings.WeaponSkillProgressRate *= SkillRateMultiplier;
            }

            // 12. Total XP gain 3x (all in-raid MatchEnd multipliers + quest rewards + repeatable quest scaling)
            var matchEnd = globalTable.Configuration.Exp?.MatchEnd;
            if (matchEnd is not null)
            {
                matchEnd.SurvivedMultiplier = Math.Round(matchEnd.SurvivedMultiplier * XpMultiplier, 2);
                matchEnd.KilledMultiplier = Math.Round(matchEnd.KilledMultiplier * XpMultiplier, 2);
                matchEnd.MiaMultiplier = Math.Round(matchEnd.MiaMultiplier * XpMultiplier, 2);
                matchEnd.RunnerMultiplier = Math.Round(matchEnd.RunnerMultiplier * XpMultiplier, 2);
            }
        }

        int scaledQuestXp = 0;
        if (templateTable.Quests is not null)
        {
            foreach (var quest in templateTable.Quests.Values)
            {
                if (quest?.Rewards is null) continue;
                foreach (var rewardList in quest.Rewards.Values)
                {
                    if (rewardList is null) continue;
                    foreach (var reward in rewardList)
                    {
                        if (reward?.Type == RewardType.Experience && reward.Value is > 0d)
                        {
                            reward.Value = Math.Round(reward.Value.Value * XpMultiplier);
                            scaledQuestXp++;
                        }
                    }
                }
            }
        }
        int scaledRepeatableXp = 0;
        if (questConfig?.RepeatableQuests is not null)
        {
            foreach (var rq in questConfig.RepeatableQuests)
            {
                var expList = rq?.RewardScaling?.Experience;
                if (expList is null) continue;
                for (int i = 0; i < expList.Count; i++)
                {
                    expList[i] = Math.Round(expList[i] * XpMultiplier);
                    scaledRepeatableXp++;
                }
            }
        }

        // 13. Unlock ALL outfits automatically across traders, templates, and all player profiles
        var unlockedSuiteIds = new HashSet<MongoId>();
        int freeTraderSuits = 0;

        foreach (var trader in tradersTable.Values)
        {
            if (trader?.Suits is null) continue;
            foreach (var suit in trader.Suits)
            {
                if (suit is null) continue;
                if (!string.IsNullOrEmpty(suit.SuiteId))
                {
                    unlockedSuiteIds.Add(suit.SuiteId);
                }
                suit.IsHiddenInPVE = false;
                if (suit.Requirements is not null)
                {
                    suit.Requirements.LoyaltyLevel = 0;
                    suit.Requirements.ProfileLevel = 1;
                    suit.Requirements.Standing = 0;
                    suit.Requirements.PrestigeLevel = 0;
                    suit.Requirements.SkillRequirements?.Clear();
                    suit.Requirements.QuestRequirements?.Clear();
                    suit.Requirements.AchievementRequirements?.Clear();
                    suit.Requirements.ItemRequirements?.Clear();
                }
                freeTraderSuits++;
            }
        }

        if (templateTable.Customization is not null)
        {
            foreach (var (custId, custItem) in templateTable.Customization)
            {
                var props = custItem?.Properties;
                if (props is null) continue;
                bool isSuit = (props.Body is not null || props.Feet is not null) && string.IsNullOrEmpty(props.BodyPart);
                if (!isSuit && !unlockedSuiteIds.Contains(custId)) continue;

                if (isSuit)
                {
                    unlockedSuiteIds.Add(custId);
                }

                props.AvailableAsDefault = true;
                props.Side ??= new List<string>();
                if (!props.Side.Contains("Usec")) props.Side.Add("Usec");
                if (!props.Side.Contains("Bear")) props.Side.Add("Bear");
            }
        }

        if (templateTable.CustomisationStorage is not null)
        {
            var existingStorage = new HashSet<MongoId>(
                templateTable.CustomisationStorage
                    .Where(s => s is not null && s.Type == CustomisationType.SUITE)
                    .Select(s => s.Id));
            foreach (var sid in unlockedSuiteIds)
            {
                if (existingStorage.Add(sid))
                {
                    templateTable.CustomisationStorage.Add(new CustomisationStorage
                    {
                        Id = sid,
                        Source = CustomisationSource.DEFAULT,
                        Type = CustomisationType.SUITE
                    });
                }
            }
        }

        int profilesUpdated = 0;
        int totalProfileSuitesAdded = 0;
        foreach (var profile in saveServer.GetProfiles().Values)
        {
            if (profile is null) continue;
            var username = profile.ProfileInfo?.Username ?? "";
            if (username.StartsWith("headless_", StringComparison.OrdinalIgnoreCase)) continue;

            profile.CustomisationUnlocks ??= new List<CustomisationStorage>();
            var owned = new HashSet<MongoId>(
                profile.CustomisationUnlocks
                    .Where(u => u is not null && u.Type == CustomisationType.SUITE)
                    .Select(u => u.Id));

            int added = 0;
            foreach (var sid in unlockedSuiteIds)
            {
                if (owned.Add(sid))
                {
                    profile.CustomisationUnlocks.Add(new CustomisationStorage
                    {
                        Id = sid,
                        Source = CustomisationSource.UNLOCKED_IN_GAME,
                        Type = CustomisationType.SUITE
                    });
                    added++;
                }
            }

            if (added > 0)
            {
                profilesUpdated++;
                totalProfileSuitesAdded += added;
            }
        }

        // 14. Patch RepairHelper.UpdateItemDurability for toggleable Perfect 100% Repair (restores red max durability loss)
        bool repairPatched = PackTweaksRepairState.EnsurePatched(logger);

        double skillRate = globalTable.Configuration?.SkillsSettings?.SkillProgressRate ?? 0d;
        double metE = globalTable.Configuration?.SkillsSettings?.Metabolism?.EnergyRecoveryRate ?? 0d;
        double metH = globalTable.Configuration?.SkillsSettings?.Metabolism?.HydrationRecoveryRate ?? 0d;
        double eDmg = globalTable.Configuration?.Health?.Effects?.Existence?.EnergyDamage ?? 0d;
        double hDmg = globalTable.Configuration?.Health?.Effects?.Existence?.HydrationDamage ?? 0d;
        logger.Info(
            $"[PackTweaks v1.10.0] Scav Karma loss disabled ({clampedEntries} clamped across {clampedBots} bot types); " +
            $"Frostbite disabled ({clearedBuffs} buffs, {disabledKhorovod} Khorovod); " +
            $"FiR disabled ({clearedQuestFir} quest, {clearedAchPrestigeFir} ach/prestige, {clearedRepeatableFir} repeatable, {clearedHideoutFir} hideout); " +
            $"Flea Lv1 + No-FiR + No-TierLocks; Weight limits disabled ({weightVectorsUpdated} vectors); " +
            $"All skills incl. Metabolism 3x faster ({metE:0}/{metH:0}) + No Fatigue (SkillProgressRate={skillRate:0.##}); " +
            $"XP 3x (MatchEnd + {scaledQuestXp} quests + {scaledRepeatableXp} repeatable tiers); " +
            $"Energy/Hydration decay 1x vanilla ({eDmg:0.###}/{hDmg:0.###}); " +
            $"Hideout 3x faster ({spedUpHideoutTimers} timers); Insurance 1-2h ({tunedInsurers} traders); Raid timers +{RaidTimerBonusMinutes}m ({extendedMaps} maps); " +
            $"All Outfits Unlocked ({unlockedSuiteIds.Count} suites, {freeTraderSuits} trader offers free, +{totalProfileSuitesAdded} unlocks across {profilesUpdated} profiles); " +
            $"Perfect 100% Repair patched={repairPatched} (default=ON, live-synced via /packtweaks/repair/set).");
        return Task.CompletedTask;
    }
}
