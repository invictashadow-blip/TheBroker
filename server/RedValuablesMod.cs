using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Modding.Custom;

namespace RedValuables;

/// <summary>Registers the red items, keeps them out of every other loot source, and turns the spawn patches on.</summary>
[Injectable(TypePriority = OnLoadOrder.Preload + 1)]
public class RedValuablesMod(
    ISptLogger<RedValuablesMod> logger,
    ModHelper modHelper,
    TemplateTable templateTable,
    CustomItemService customItemService,
    ItemConfig itemConfig,
    RagfairConfig ragfairConfig,
    PmcConfig pmcConfig,
    RedSpawner spawner,
    SafeKeys safeKeys,
    Luck luck
) : IOnLoad
{
    // Item class, handbook category, and the vanilla item whose general properties are cloned
    private static readonly Dictionary<string, (string Parent, string Handbook, string Base)> Categories = new()
    {
        ["Jewelry"] = ("57864a3d24597754843f8721", "5b47574386f77428ca22b2f1", "59faff1d86f7746c51718c9c"),
        ["Electronics"] = ("57864a66245977548f04a81f", "5b47574386f77428ca22b2ef", "57347ca924597744596b4e71"),
        ["Info"] = ("5448ecbe4bdc2d60728b4568", "5b47574386f77428ca22b341", "5c12613b86f7743bbe2c3f76"),
        ["MedicalSupplies"] = ("57864c8c245977548867e7f1", "5b47574386f77428ca22b2f3", "5c0530ee86f774697952d952"),
    };

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var path = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        var config = modHelper.GetJsonDataFromFile<ModConfig>(path, "config.json");
        var items = modHelper.GetJsonDataFromFile<List<RedItem>>(path, "items.json");
        var rooms = modHelper.GetJsonDataFromFile<Dictionary<string, List<Room>>>(path, "rooms.json");

        var added = items.Where(item => AddItem(item, config)).ToList();
        spawner.Setup(config, added, rooms);
        safeKeys.Setup(modHelper.GetJsonDataFromFile<SafeKeyData>(path, "safekeys.json"), config);

        // Always patched, because the F12 menu can turn spawns on while the server runs
        new LocationLootPatch().Enable();
        new BotLootPatch().Enable();
        new FleaOffersPatch().Enable();
        luck.Setup();

        logger.Success(
            $"[The Broker] {added.Count} contraband items added, spawns {(config.SpawnsEnabled ? "on" : "off")}, {rooms.Values.Sum(r => r.Count)} high-value rooms"
        );
        return Task.CompletedTask;
    }

    private bool AddItem(RedItem item, ModConfig config)
    {
        if (!Categories.TryGetValue(item.Category, out var category))
        {
            logger.Error($"[The Broker] {item.Name} skipped: unknown category {item.Category}");
            return false;
        }

        if (!templateTable.Items.TryGetValue(item.ModelFrom, out var model) || model.Properties?.Prefab is null)
        {
            logger.Error($"[The Broker] {item.Name} skipped: model item {item.ModelFrom} does not exist");
            return false;
        }

        MongoId id = item.Id;
        var value = Math.Round(item.Value * config.ValueMultiplier);
        var result = customItemService.CreateItemFromClone(
            new NewItemFromCloneDetails
            {
                NewItemName = $"red_{item.ShortName.ToLowerInvariant().Replace(' ', '_')}",
                ItemTplToClone = category.Base,
                ParentId = category.Parent,
                NewId = id,
                HandbookParentId = category.Handbook,
                HandbookPriceRoubles = value,
                FleaPriceRoubles = value,
                Locales = new Dictionary<string, LocaleDetails>
                {
                    ["en"] = new()
                    {
                        Name = item.Name,
                        ShortName = item.ShortName,
                        Description = "Contraband. " + item.Description,
                    },
                },
            }
        );
        if (!result.Success)
        {
            logger.Error($"[The Broker] {item.Name} skipped: {string.Join(", ", result.Errors)}");
            return false;
        }

        var props = templateTable.Items[id].Properties!;
        var custom = config.UseCustomModels && item.Bundle != "";
        props.Prefab = new Prefab { Path = custom ? item.Bundle : model.Properties.Prefab.Path, Rcid = custom ? "" : model.Properties.Prefab.Rcid };
        // The icon is drawn from the model, so the grid size has to stay the model's own
        props.Width = model.Properties.Width;
        props.Height = model.Properties.Height;
        props.Weight = model.Properties.Weight;
        props.ItemSound = model.Properties.ItemSound;
        props.BackgroundColor = "red";
        props.RarityPvE = "Superrare";
        props.QuestItem = false;
        props.StackMaxSize = 1;
        props.ExaminedByDefault = false;
        props.LootExperience = 150;
        props.ExamineExperience = 100;
        props.CanSellOnRagfair = config.SellableOnFlea;
        props.CanRequireOnRagfair = false;

        // Safes, high-value rooms and bosses should be the only way to get one
        itemConfig.RewardItemBlacklist.Add(id); // Fence, scav case, cultist circle, daily tasks
        ragfairConfig.Dynamic.Blacklist.Custom.Add(id); // Offers the server makes on the flea
        pmcConfig.GlobalLootBlacklist.Add(id); // PMC bots
        return true;
    }
}
