using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace ArcadeServerTweaks;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.mrmcclean.arcadeservertweaks";
    public string Name { get; init; } = "ArcadeServerTweaks (Keep Gear On Death, All Traders LL4 + Unlimited Buys + Cash Barters, 3rd Primary Holster Slot, Instant Hideout, Live Mode Sync)";
    public string Author { get; init; } = "MrMcClean1";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new(1, 3, 0);
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; } = "https://github.com/MrMcClean1/spt-fika-pack-installer";
    public bool? IsBundleMod { get; init; } = false;
    public string License { get; init; } = "MIT";
}

public record ArcadeSyncPayload : IRequestData
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "FreeForAll";
    [JsonPropertyName("tdmFriendlyFire")] public bool TdmFriendlyFire { get; set; } = false;
    [JsonPropertyName("tdmTeamSize")] public int TdmTeamSize { get; set; } = 4;
    [JsonPropertyName("ffaMaxBots")] public int FfaMaxBots { get; set; } = 9;
    [JsonPropertyName("infiniteMatchLength")] public bool InfiniteMatchLength { get; set; } = false;
    [JsonPropertyName("waveBaseBots")] public int WaveBaseBots { get; set; } = 4;
    [JsonPropertyName("waveMaxBots")] public int WaveMaxBots { get; set; } = 12;
}

internal static class ArcadeSyncStore
{
    public static volatile ArcadeSyncPayload Current = new();
}

[Injectable]
public class ArcadeSyncRouter(JsonUtil jsonUtil) : StaticRouter(jsonUtil, [
    new RouteAction<EmptyRequestData>("/arcade/sync/get", (_, _, _, _, _) =>
        ValueTask.FromResult(JsonSerializer.Serialize(ArcadeSyncStore.Current))),
    new RouteAction<ArcadeSyncPayload>("/arcade/sync/set", (_, info, _, _, _) =>
    {
        if (info is not null && !string.IsNullOrWhiteSpace(info.Mode))
        {
            ArcadeSyncStore.Current = info;
        }
        return ValueTask.FromResult(JsonSerializer.Serialize(ArcadeSyncStore.Current));
    })
]);

[Injectable(TypePriority = OnLoadOrder.PostLoad + 50)]
public class ArcadeServerTweaksMod(
    ISptLogger<ArcadeServerTweaksMod> logger,
    TradersTable tradersTable,
    GlobalTable globalTable,
    TemplateTable templateTable,
    LostOnDeathConfig lostOnDeathConfig,
    InRaidConfig inRaidConfig,
    HideoutConfig hideoutConfig) : IOnLoad
{
    private static readonly MongoId RoublesTpl = new("5449016a4bdc2d6f028b456f");
    private static readonly HashSet<MongoId> CurrencyTpls =
    [
        new("5449016a4bdc2d6f028b456f"), // Roubles
        new("5696686a4bdc2da3298b456a"), // Dollars
        new("569668774bdc2da2298b4568"), // Euros
        new("5d235b4d86f7742e017bc88a"), // GP Coins
        new("6656560053eaaa7a23349c86")  // Lega Medals
    ];
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        // 1. Keep all gear on death (Arena / Arcade zero gear-fear)
        int keptSlots = 0;
        if (lostOnDeathConfig is not null)
        {
            lostOnDeathConfig.SpecialSlotItems = false;
            lostOnDeathConfig.QuestItems = false;
            var eq = lostOnDeathConfig.Equipment;
            if (eq is not null)
            {
                eq.ArmBand = false;
                eq.Headwear = false;
                eq.Earpiece = false;
                eq.FaceCover = false;
                eq.ArmorVest = false;
                eq.Eyewear = false;
                eq.TacticalVest = false;
                eq.PocketItems = false;
                eq.Backpack = false;
                eq.Holster = false;
                eq.FirstPrimaryWeapon = false;
                eq.SecondPrimaryWeapon = false;
                eq.Scabbard = false;
                eq.Compass = false;
                eq.SecuredContainer = false;
                keptSlots = 15;
            }
        }

        if (inRaidConfig is not null)
        {
            inRaidConfig.KeepFiRSecureContainerOnDeath = true;
            inRaidConfig.AlwaysKeepFoundInRaidOnRaidEnd = true;
        }

        // 2. Unlock all traders LL1-LL4 at Level 1, remove ALL purchase/stock limits, and convert barter-only offers to Roubles!
        var handbookPrices = new Dictionary<MongoId, double>();
        if (templateTable.Handbook?.Items is not null)
        {
            foreach (var hb in templateTable.Handbook.Items)
            {
                if (hb is not null && hb.Price is > 0)
                {
                    handbookPrices[hb.Id] = hb.Price.Value;
                }
            }
        }

        int unlockedTraders = 0;
        int unlockedAssortItems = 0;
        int clearedQuestLocks = 0;
        int unlimitedOffers = 0;
        int convertedBarters = 0;
        foreach (var trader in tradersTable.Values)
        {
            if (trader is null) continue;

            if (trader.Base?.LoyaltyLevels is not null)
            {
                foreach (var ll in trader.Base.LoyaltyLevels)
                {
                    if (ll is null) continue;
                    ll.MinLevel = 1;
                    ll.MinSalesSum = 0;
                    ll.MinStanding = 0d;
                }
                unlockedTraders++;
            }

            if (trader.Assort?.Items is not null)
            {
                foreach (var assortItem in trader.Assort.Items)
                {
                    if (assortItem?.Upd is null) continue;
                    if (assortItem.ParentId == "hideout" || assortItem.Upd.BuyRestrictionMax is > 0 || assortItem.Upd.UnlimitedCount != true)
                    {
                        assortItem.Upd.UnlimitedCount = true;
                        assortItem.Upd.BuyRestrictionMax = null;
                        assortItem.Upd.BuyRestrictionCurrent = null;
                        if (assortItem.Upd.StackObjectsCount is null or < 999999)
                        {
                            assortItem.Upd.StackObjectsCount = 999999;
                        }
                        unlimitedOffers++;
                    }
                }
            }

            if (trader.Assort?.BarterScheme is not null && trader.Assort.Items is not null)
            {
                var itemTplByOfferId = new Dictionary<MongoId, MongoId>();
                foreach (var it in trader.Assort.Items)
                {
                    if (it is not null) itemTplByOfferId[it.Id] = it.Template;
                }

                foreach (var (offerId, schemes) in trader.Assort.BarterScheme)
                {
                    if (schemes is null || schemes.Count == 0) continue;

                    bool alreadyUsesMoney = schemes.Any(s =>
                        s is not null && s.Count > 0 && s.All(req => req is not null && CurrencyTpls.Contains(req.Template)));

                    if (alreadyUsesMoney) continue;

                    // Compute clean Roubles price from traded item handbook value (or sum of barter items)
                    double price = 0d;
                    if (itemTplByOfferId.TryGetValue(offerId, out var offerTpl) && handbookPrices.TryGetValue(offerTpl, out var itemVal) && itemVal > 0)
                    {
                        price = itemVal;
                    }
                    else
                    {
                        var firstScheme = schemes[0];
                        if (firstScheme is not null)
                        {
                            foreach (var req in firstScheme)
                            {
                                if (req is null) continue;
                                double unitVal = handbookPrices.TryGetValue(req.Template, out var v) && v > 0 ? v : 15000d;
                                price += unitVal * Math.Max(1d, req.Count ?? 1d);
                            }
                        }
                    }

                    double finalRoubles = Math.Max(5000d, Math.Round(price > 0 ? price : 45000d));
                    schemes.Clear();
                    schemes.Add([new BarterScheme { Template = RoublesTpl, Count = finalRoubles }]);
                    convertedBarters++;
                }
            }

            if (trader.Assort?.LoyalLevelItems is not null)
            {
                foreach (var key in trader.Assort.LoyalLevelItems.Keys.ToList())
                {
                    if (trader.Assort.LoyalLevelItems[key] > 1)
                    {
                        trader.Assort.LoyalLevelItems[key] = 1;
                        unlockedAssortItems++;
                    }
                }
            }

            if (trader.QuestAssort is not null)
            {
                foreach (var bucket in trader.QuestAssort.Values)
                {
                    if (bucket is not null && bucket.Count > 0)
                    {
                        clearedQuestLocks += bucket.Count;
                        bucket.Clear();
                    }
                }
            }
        }

        // 3. Instant Hideout builds & crafts for quick Arena testing
        if (hideoutConfig is not null)
        {
            hideoutConfig.OverrideBuildTimeSeconds = 1;
            hideoutConfig.OverrideCraftTimeSeconds = 1;
        }

        // 4. Snappier Arena stamina pool & regeneration (+40% capacity, +50% regen)
        var stamina = globalTable.Configuration?.Stamina;
        if (stamina is not null)
        {
            stamina.Capacity = Math.Round(stamina.Capacity * 1.4d, 1);
            stamina.BaseRestorationRate = Math.Round(stamina.BaseRestorationRate * 1.5d, 2);
        }

        // 5. Allow ALL primary weapons (rifles, shotguns, SMGs, DMRs, snipers, LMGs) in the Holster slot (3rd Primary Weapon on key 3!)
        int holsterFiltersAdded = 0;
        var invId = new MongoId("55d7217a4bdc2d86028b456d");
        if (templateTable.Items is not null && templateTable.Items.TryGetValue(invId, out var defaultInv) && defaultInv?.Properties?.Slots is not null)
        {
            var primarySlot = defaultInv.Properties.Slots.FirstOrDefault(s => s?.Name == "FirstPrimaryWeapon");
            var holsterSlot = defaultInv.Properties.Slots.FirstOrDefault(s => s?.Name == "Holster");
            var primaryFilter = primarySlot?.Properties?.Filters?.FirstOrDefault()?.Filter;
            var holsterFilter = holsterSlot?.Properties?.Filters?.FirstOrDefault()?.Filter;
            if (primaryFilter is not null && holsterFilter is not null)
            {
                foreach (var tplId in primaryFilter)
                {
                    if (holsterFilter.Add(tplId))
                    {
                        holsterFiltersAdded++;
                    }
                }
            }
        }

        logger.Info(
            $"[ArcadeServerTweaks v1.3.0] Keep gear on death enabled ({keptSlots} slots protected); " +
            $"All traders LL4 unlocked ({unlockedTraders} traders, {unlockedAssortItems} assort items LL1, {clearedQuestLocks} quest locks cleared, {unlimitedOffers} buy limits removed, {convertedBarters} barter-only offers converted to Roubles); " +
            $"3rd Primary Holster unlocked (+{holsterFiltersAdded} weapon filters); " +
            $"Instant Hideout builds/crafts (1s); Arena stamina tuned (+40% cap, +50% regen); Live Client<->Headless Mode Sync (/arcade/sync) active.");

        return Task.CompletedTask;
    }
}
