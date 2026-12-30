using System.Reflection;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Generators.Loot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Models.Spt.Config;

using SPTarkov.Server.Core.Generators.Ragfair;

namespace RedValuables;

public class LocationLootPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(LocationLootGenerator).GetMethod(nameof(LocationLootGenerator.GenerateLocationLoot))
            ?? throw new InvalidOperationException("GenerateLocationLoot not found");
    }

    [PatchPostfix]
    public static void Postfix(string locationId, List<SpawnpointTemplate> __result)
    {
        try
        {
            SafeKeys.Instance?.Thin(locationId, __result, RedSpawner.Instance?.Config.SafeKeysFound ?? 100);
            RedSpawner.Instance?.AddToMap(locationId, __result);
        }
        catch (Exception ex)
        {
            RedSpawner.Instance?.LogFailure(ex);
        }
    }
}

/// <summary>Sets the prices of the safe keys just before the flea market makes its offers.</summary>
public class FleaOffersPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(RagfairOfferGenerator).GetMethod(nameof(RagfairOfferGenerator.GenerateDynamicOffers))
            ?? throw new InvalidOperationException("GenerateDynamicOffers not found");
    }

    [PatchPrefix]
    public static void Prefix()
    {
        try
        {
            SafeKeys.Instance?.Refresh();
        }
        catch (Exception ex)
        {
            RedSpawner.Instance?.LogFailure(ex);
        }
    }
}

public class BotLootPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(BotLootGenerator).GetMethod(nameof(BotLootGenerator.GenerateLoot))
            ?? throw new InvalidOperationException("GenerateLoot not found");
    }

    [PatchPostfix]
    public static void Postfix(MongoId botId, BotGenerationDetails botGenerationDetails, BotBaseInventory botInventory)
    {
        try
        {
            // Bosses keep theirs, some keys only come from them
            if (RedSpawner.Instance is { } spawner && !spawner.IsBoss(botGenerationDetails))
                SafeKeys.Instance?.Thin(botInventory, spawner.Config.SafeKeysFound);
            // First, so the contraband can make room for itself but never pushes the tag out
            if (Hunters.Instance?.Carries(botGenerationDetails) is { Length: > 0 } item)
                Hunters.Instance.AddCarried(botId, botInventory, item);
            if (Hunters.Instance?.CarriesTag(botGenerationDetails) == true)
                Hunters.Instance.AddTag(botId, botInventory);
            var hunter = Hunters.Instance?.IsHunter(botGenerationDetails) == true;
            if (hunter)
            {
                Hunters.Instance!.SwapGoggles(botInventory);
                Hunters.Instance.AddKey(botId, botInventory, botGenerationDetails.Location ?? "");
            }

            RedSpawner.Instance?.AddToBot(botId, botGenerationDetails, botInventory, hunter ? RedSpawner.Instance.Config.HuntersContraband : null);
        }
        catch (Exception ex)
        {
            RedSpawner.Instance?.LogFailure(ex);
        }
    }
}

/// <summary>Puts the built guns into the gun packs when one is opened.</summary>
public class CratePatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(LootGenerator).GetMethod(nameof(LootGenerator.GetRandomLootContainerLoot))
            ?? throw new InvalidOperationException("GetRandomLootContainerLoot not found");
    }

    [PatchPostfix]
    public static void Postfix(RewardDetails rewardContainerDetails, List<List<Item>> __result)
    {
        Broker.Instance?.AddGun(rewardContainerDetails.Type, __result);
    }
}
