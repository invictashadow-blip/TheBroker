using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Services.InRaid;
using System.Reflection;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Services.Modding.Custom;

namespace RedValuables;

/// <summary>Shape of story.json. Quests are in the game's own format. The ids are saved in profiles, so they must never change.</summary>
public record StoryData
{
    public string ChapterId { get; set; } = "";
    public string IconId { get; set; } = "";
    public List<Quest> Quests { get; set; } = [];
    public List<MainQuestNotes> Notes { get; set; } = [];
    public Dictionary<string, string> Texts { get; set; } = [];
    public StoryHunters Hunters { get; set; } = new();
    public List<StoryWait> Waits { get; set; } = [];
    public List<StoryRest> Rests { get; set; } = [];
    public List<StoryItem> Extras { get; set; } = [];
    public string AchievementId { get; set; } = "";
    public List<StoryEnding> Endings { get; set; } = [];
}

/// <summary>The step between two parts that says a call will come.</summary>
public record StoryWait
{
    public string Quest { get; set; } = "";
    public string Call { get; set; } = "";
}

/// <summary>An item of the story, made from one of the game's.</summary>
public record StoryItem
{
    public string Id { get; set; } = "";
    public string From { get; set; } = "";
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string Description { get; set; } = "";
    public double Price { get; set; }
    /// <summary>Plain item that borrows this one's model. Without it, the new item does everything the old one does.</summary>
    public string Look { get; set; } = "";
    /// <summary>Fits the Hall of Fame.</summary>
    public bool Trophy { get; set; }
    public bool Preset { get; set; }
    /// <summary>The red background of the contraband.</summary>
    public bool Red { get; set; }
    /// <summary>Protection class of a mask that stops bullets. 0 for all others.</summary>
    public int FaceArmor { get; set; }
    /// <summary>A model of its own, shipped with the mod.</summary>
    public string Bundle { get; set; } = "";
    /// <summary>Red, green and blue of the night vision picture.</summary>
    public List<int> Color { get; set; } = [];
    public double Bright { get; set; } = 1;
}

/// <summary>What the player told The Broker to do with the ledger, and the achievement for it.</summary>
public record StoryEnding
{
    public string Variable { get; set; } = "";
    public double Value { get; set; }
    /// <summary>The last call. The answer counts once it is over.</summary>
    public string Call { get; set; } = "";
    public string AchievementId { get; set; } = "";
    public string Condition { get; set; } = "";
    public string Image { get; set; } = "";
}

/// <summary>A part that ends with something handed over on the laptop.</summary>
public record StoryHandIn
{
    public string Part { get; set; } = "";
    /// <summary>The call in which it changes hands.</summary>
    public string Delivery { get; set; } = "";
    /// <summary>The call after the next raid, when it has arrived.</summary>
    public string Call { get; set; } = "";
    /// <summary>The part after that call.</summary>
    public string Next { get; set; } = "";
    /// <summary>Profile variable: a raid has passed since it was handed over.</summary>
    public string Arrived { get; set; } = "";
}

/// <summary>A part after which The Broker needs a whole raid before he calls.</summary>
public record StoryRest
{
    public string Part { get; set; } = "";
    public string Call { get; set; } = "";
    /// <summary>The part after that call. Whoever runs it already, from an older build, does not wait.</summary>
    public string Next { get; set; } = "";
    /// <summary>Profile variable: that raid has passed.</summary>
    public string Passed { get; set; } = "";
}

/// <summary>One part of a build: the item, its slot, and the number of the part it sits on. The first is the item itself.</summary>
public record StoryPart
{
    public string Tpl { get; set; } = "";
    public string Slot { get; set; } = "";
    public int On { get; set; }

    public static List<Item> Make(List<StoryPart> build)
    {
        List<Item> items = [];
        foreach (var part in build)
            items.Add(
                part.Slot == ""
                    ? new Item { Id = new MongoId(), Template = part.Tpl }
                    : new Item { Id = new MongoId(), Template = part.Tpl, ParentId = items[part.On].Id.ToString(), SlotId = part.Slot }
            );
        return items;
    }
}

/// <summary>Clothes and the vest that goes with them, with its plates.</summary>
public record HunterOutfit
{
    public string Body { get; set; } = "";
    public string Feet { get; set; } = "";
    public string Vest { get; set; } = "";
    public List<StoryPart> Build { get; set; } = [];
}

public record StoryHunters
{
    /// <summary>The part that asks for hunters. They show up from the moment it starts.</summary>
    public string KillQuest { get; set; } = "";
    public List<StoryHandIn> HandIns { get; set; } = [];
    /// <summary>One of the hunters carries the ledger while this part runs.</summary>
    public string LedgerPart { get; set; } = "";
    public string LedgerId { get; set; } = "";
    /// <summary>The hunters always come to this map while this part runs, and attack.</summary>
    public string BaitPart { get; set; } = "";
    public string BaitMap { get; set; } = "";
    /// <summary>The whole squad waits here with its leader.</summary>
    public string SquadPart { get; set; } = "";
    public string SquadMap { get; set; } = "";
    /// <summary>Somebody carries the old tag again if the player left it behind.</summary>
    public string LastPart { get; set; } = "";
    public string OldTagId { get; set; } = "";
    /// <summary>The step after the bait: the drive one of them carries is decoded in the Intelligence Center.</summary>
    public string DecodePart { get; set; } = "";
    /// <summary>The messages go to The Broker in this step, during this call.</summary>
    public string GivePart { get; set; } = "";
    public string GiveCall { get; set; } = "";
    public string DriveId { get; set; } = "";
    public string DecodedId { get; set; } = "";
    public string RecipeId { get; set; } = "";
    public string LeaderName { get; set; } = "";
    public string LeaderMask { get; set; } = "";
    public string LeaderGoggles { get; set; } = "";
    public string LeaderGun { get; set; } = "";
    /// <summary>What the leader wears and carries, one item per slot, and what each of them is put together from.</summary>
    public Dictionary<SPTarkov.Server.Core.Models.Enums.EquipmentSlots, string> LeaderGear { get; set; } = [];
    public List<List<StoryPart>> LeaderBuilds { get; set; } = [];
    public string LeaderCaliber { get; set; } = "";
    public string LeaderAmmo { get; set; } = "";
    public List<string> Maps { get; set; } = [];
    /// <summary>Two hunters instead of three or four.</summary>
    public List<string> SmallMaps { get; set; } = [];
    public List<string> AvoidZones { get; set; } = [];
    public List<string> Names { get; set; } = [];
    public Dictionary<SPTarkov.Server.Core.Models.Enums.EquipmentSlots, List<string>> Gear { get; set; } = [];
    /// <summary>What they wear: first the light one, then the heavy one that about one in each squad has.</summary>
    public List<HunterOutfit> Outfits { get; set; } = [];
    public string TagId { get; set; } = "";
    public string TagName { get; set; } = "";
    public string TagShortName { get; set; } = "";
    public string TagDescription { get; set; } = "";
    /// <summary>Vanilla item whose model the tag uses.</summary>
    public string TagLook { get; set; } = "";
    public string GogglesId { get; set; } = "";
    /// <summary>Per map: keys to its safes and storage rooms, with how often each is picked.</summary>
    public Dictionary<string, Dictionary<string, int>> Keys { get; set; } = [];
    /// <summary>The same for keycards of The Lab, on every map.</summary>
    public Dictionary<string, int> Keycards { get; set; } = [];
    public List<StoryPaper> Papers { get; set; } = [];
    public string GogglesBase { get; set; } = "";
    public string GogglesName { get; set; } = "";
    public string GogglesDescription { get; set; } = "";
}

/// <summary>A folder the player has to find and read, and the hunters who guard it.</summary>
public class StoryPaper
{
    public string Map { get; set; } = "";
    public string Id { get; set; } = "";
    /// <summary>The game's own note whose model and page it uses.</summary>
    public string From { get; set; } = "";
    public string Condition { get; set; } = "";
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string Description { get; set; } = "";
    public double[] Position { get; set; } = [];
    public double Turn { get; set; }
    public List<double[]> Guards { get; set; } = [];
}

/// <summary>Adds the story chapter The Hunting Party to the game's journal.</summary>
[Injectable(TypePriority = OnLoadOrder.Preload + 3)]
public class Story(
    ISptLogger<Story> logger,
    ModHelper modHelper,
    TemplateTable templateTable,
    GlobalTable globalTable,
    LocaleTable localeTable,
    CustomItemService customItemService,
    CustomQuestService customQuestService,
    ImageRouter imageRouter,
    ItemConfig itemConfig,
    RagfairConfig ragfairConfig,
    PmcConfig pmcConfig,
    QuestConfig questConfig,
    Hunters hunters,
    ProfileHelper profileHelper,
    HideoutTable hideoutTable,
    RewardHelper rewardHelper,
    QuestHelper questHelper,
    InventoryHelper inventoryHelper
) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var path = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        var config = modHelper.GetJsonDataFromFile<ModConfig>(path, "config.json");
        var data = modHelper.GetJsonDataFromFile<StoryData>(path, "story.json");

        // Always added, so a stash that holds a tag stays valid
        AddTag(data.Hunters);
        AddGoggles(data.Hunters);
        foreach (var extra in data.Extras)
            AddExtra(extra, data.Hunters.LeaderBuilds);
        FoundPaperPatch.Papers = data.Hunters.Papers;
        foreach (var paper in data.Hunters.Papers)
            AddPaper(paper, data.Hunters.LedgerPart);
        if (!config.BrokerEnabled)
            return Task.CompletedTask;

        AddCraft(data.Hunters);
        var chapter = data.Quests.First(quest => quest.Id == data.ChapterId);
        chapter.Image = Pictures.Add(imageRouter, "/files/quest/icon", System.IO.Path.Combine(path, "images", "chapter.png"));
        chapter.Icon = Pictures.Add(imageRouter, "/files/quest/chapters_icon", System.IO.Path.Combine(path, "images", "chapter_icon.png"));

        templateTable.MainQuestNotes.AddRange(data.Notes);
        templateTable.MainQuests.Chapters = templateTable
            .MainQuests.Chapters.Append(new MainQuestChapterId { ChapterId = data.ChapterId })
            .ToList();
        globalTable.Configuration.QuestSettings.Chapters.Add(new QuestChapter { ChapterId = data.ChapterId });

        // Without this the server starts the chapter on its own time and never tells a running game,
        // so the chapter would stay invisible until the game is restarted
        questConfig.StartedWithQuests[data.ChapterId] = data.Quests[0].Id;

        var added = 0;
        foreach (var quest in data.Quests)
        {
            // Story quests carry their own texts, the journal reads the notes from there
            quest.Localization = localeTable.Global.Keys.ToDictionary(language => language, _ => data.Texts);
            var result = customQuestService.CreateQuest(
                new NewQuestDetails { NewQuest = quest, Locales = localeTable.Global.Keys.ToDictionary(language => language, _ => data.Texts) }
            );
            if (result.Success)
                added++;
            else
                logger.Error($"[The Broker] Story quest {quest.Id} skipped: {string.Join(", ", result.Errors)}");
        }

        AddAchievement(data.AchievementId, path, "chapter_icon.png", "b23925601e2b02bed9d1d14e");
        foreach (var ending in data.Endings)
            AddAchievement(ending.AchievementId, path, ending.Image, ending.Condition);
        hunters.Setup(data.Hunters, data.Quests.Select(quest => quest.Id).ToList());
        TagCallPatch.Waits = data.Waits;
        TagCallPatch.Rests = data.Rests;
        TagCallPatch.HandIns = data.Hunters.HandIns;
        TagCallPatch.Parts = data.Quests.ToDictionary(quest => quest.Id.ToString());
        TagCallPatch.Profiles = profileHelper;
        TagCallPatch.Rewards = rewardHelper;
        TagCallPatch.Endings = data.Endings;
        TagCallPatch.Chapter = data.ChapterId;
        DecodedPatch.Data = data.Hunters;
        DecodedPatch.Helper = questHelper;
        new DecodedPatch().Enable();
        new TagCallPatch().Enable();
        BackgroundPatch.Add(templateTable, localeTable, data.AchievementId);
        if (Wardrobe.Add(templateTable, localeTable) is { Count: > 0 } missing)
            logger.Error($"[The Broker] Clothes skipped, the game does not have their models: {string.Join(", ", missing)}");
        new BackgroundPatch().Enable();
        new TagCallOnStartPatch().Enable();
        new FoundPaperPatch().Enable();
        GrownMaskPatch.Inventories = inventoryHelper;
        GrownMaskPatch.Items = templateTable;
        GrownMaskPatch.Log = logger;
        new GrownMaskPatch().Enable();
        new TagsTravelPatch().Enable();
        new RestStartPatch().Enable();
        logger.Success($"[The Broker] Story chapter added: {added - 1} parts");
        return Task.CompletedTask;
    }

    /// <summary>The unit's own GPNVG-18: the same goggles with a blue picture. They fit wherever the normal ones do.</summary>
    private void AddGoggles(StoryHunters data)
    {
        var result = customItemService.CreateItemFromClone(
            new NewItemFromCloneDetails
            {
                NewItemName = "red_hunter_goggles",
                ItemTplToClone = data.GogglesBase,
                ParentId = "5a2c3a9486f774688b05e574",
                NewId = data.GogglesId,
                HandbookParentId = "5b5f749986f774094242f199",
                HandbookPriceRoubles = 145_004,
                FleaPriceRoubles = 217_506,
                Locales = new Dictionary<string, LocaleDetails>
                {
                    ["en"] = new() { Name = data.GogglesName, ShortName = "GPNVG-H", Description = data.GogglesDescription },
                },
            }
        );
        if (!result.Success)
        {
            logger.Error($"[The Broker] {data.GogglesName} skipped: {string.Join(", ", result.Errors)}");
            return;
        }

        var props = templateTable.Items[data.GogglesId].Properties!;
        props.Color = new Color { R = 70, G = 150, B = 255, A = 254 };
        // The eye takes blue for darker than green, a brighter tube makes up for it
        props.Intensity *= 1.25;
        props.CanSellOnRagfair = false;
        FitLike(data.GogglesBase, data.GogglesId);
        KeepOutOfLoot(data.GogglesId);
    }

    /// <summary>The new item goes wherever the old one does.</summary>
    private void FitLike(MongoId old, MongoId added)
    {
        foreach (var item in templateTable.Items.Values)
        {
            if (item.Properties?.ConflictingItems?.Contains(old) == true)
                item.Properties.ConflictingItems.Add(added);
            foreach (var filter in item.Properties?.Slots?.SelectMany(slot => slot.Properties?.Filters ?? []) ?? [])
                if (filter.Filter?.Contains(old) == true)
                    filter.Filter.Add(added);
        }
    }

    private void KeepOutOfLoot(MongoId id)
    {
        itemConfig.RewardItemBlacklist.Add(id);
        ragfairConfig.Dynamic.Blacklist.Custom.Add(id);
        pmcConfig.GlobalLootBlacklist.Add(id);
    }

    private void AddPaper(StoryPaper data, string part)
    {
        var result = customItemService.CreateItemFromClone(
            new NewItemFromCloneDetails
            {
                NewItemName = "red_story_" + data.ShortName.ToLowerInvariant().Replace(' ', '_'),
                ItemTplToClone = data.From,
                ParentId = templateTable.Items[data.From].Parent.ToString(),
                NewId = data.Id,
                HandbookParentId = templateTable.Handbook.Items.First(item => item.Id == data.From).ParentId.ToString(),
                HandbookPriceRoubles = 1,
                FleaPriceRoubles = 1,
                Locales = new Dictionary<string, LocaleDetails>
                {
                    ["en"] = new() { Name = data.Name, ShortName = data.ShortName, Description = data.Description },
                },
            }
        );
        if (!result.Success)
        {
            logger.Error($"[The Broker] {data.Name} skipped: {string.Join(", ", result.Errors)}");
            return;
        }

        var props = templateTable.Items[data.Id].Properties!;
        // Only those who are on this part can take it
        props.QuestConditions = [new QuestStatusCondition { QuestId = part, Started = true, Completed = true, Failed = false }];
        props.CanSellOnRagfair = false;
        props.ExaminedByDefault = true;
        KeepOutOfLoot(data.Id);
    }

    private void AddExtra(StoryItem data, List<List<StoryPart>> builds)
    {
        var plain = data.Look != "";
        var result = customItemService.CreateItemFromClone(
            new NewItemFromCloneDetails
            {
                NewItemName = "red_story_" + data.ShortName.ToLowerInvariant().Replace(' ', '_'),
                ItemTplToClone = data.From,
                ParentId = plain ? "57864a3d24597754843f8721" : templateTable.Items[data.From].Parent.ToString(),
                NewId = data.Id,
                HandbookParentId = plain ? "5b47574386f77428ca22b2f1" : templateTable.Handbook.Items.First(item => item.Id == data.From).ParentId.ToString(),
                HandbookPriceRoubles = data.Price,
                FleaPriceRoubles = data.Price,
                Locales = new Dictionary<string, LocaleDetails>
                {
                    ["en"] = new() { Name = data.Name, ShortName = data.ShortName, Description = data.Description },
                },
            }
        );
        if (!result.Success)
        {
            logger.Error($"[The Broker] {data.Name} skipped: {string.Join(", ", result.Errors)}");
            return;
        }

        var props = templateTable.Items[data.Id].Properties!;
        if (plain)
        {
            UseLook(props, data.Look);
        }
        else
        {
            FitLike(data.From, data.Id);
            props.CanSellOnRagfair = false;
            props.ExaminedByDefault = true;
        }

        if (data.Color is [var red, var green, var blue])
        {
            props.Color = new Color { R = red, G = green, B = blue, A = 254 };
            props.Intensity *= data.Bright;
        }

        if (data.Red)
        {
            props.BackgroundColor = "red";
        }

        if (data.Bundle != "")
        {
            props.Prefab = props.Prefab! with { Path = data.Bundle, Rcid = "" };
        }

        if (data.FaceArmor > 0)
        {
            ArmorFace(props, data.FaceArmor);
            // As large as the game's own armoured masks
            props.Width = props.Height = GrownMaskPatch.Size;
            GrownMaskPatch.Masks.Add(data.Id);
        }

        // The game looks up how a weapon comes out of the box
        if (data.Preset && builds.Find(parts => parts[0].Tpl == data.Id) is { } build)
        {
            var like = globalTable.ItemPresets.Values.First(preset => preset.Encyclopedia == data.From);
            var items = StoryPart.Make(build);
            globalTable.ItemPresets[items[0].Id] = like with { Id = items[0].Id, Name = "talbot_spear", Parent = items[0].Id, Items = items, Encyclopedia = data.Id };
        }

        if (data.Trophy)
            foreach (var hall in new[] { "63dbd45917fff4dee40fe16e", "65424185a57eea37ed6562e9", "6542435ea57eea37ed6562f0" })
            foreach (var slot in templateTable.Items[hall].Properties!.Slots!.Where(slot => slot.Name!.StartsWith("bigTrophies")))
                slot.Properties!.Filters!.First().Filter!.Add(data.Id);

        KeepOutOfLoot(data.Id);
    }

    /// <summary>
    /// Protects what the strongest face shield of the game does, with its values or those of a light ballistic mask, but without the dark edges it puts on the screen or slower
    /// turning. Like the game's own hard masks it leaves no room for glasses and some hats.
    /// </summary>
    private void ArmorFace(TemplateItemProperties props, int level)
    {
        var shield = templateTable.Items[level >= 6 ? Shield : LightMask].Properties!;
        var hard = templateTable.Items[HardMask].Properties!;
        props.ArmorClass = level;
        props.ArmorColliders = [.. templateTable.Items[Shield].Properties!.ArmorColliders!];
        props.ArmorMaterial = shield.ArmorMaterial;
        props.ArmorType = shield.ArmorType;
        props.Durability = props.MaxDurability = shield.MaxDurability;
        props.BluntThroughput = shield.BluntThroughput;
        props.RicochetParams = shield.RicochetParams;
        props.Indestructibility = shield.Indestructibility;
        props.RepairCost = shield.RepairCost;
        props.Weight = shield.Weight;
        props.MaterialType = shield.MaterialType;
        props.FaceShieldComponent = false;
        props.FaceShieldMask = hard.FaceShieldMask;
        props.FaceCoverMask = hard.FaceCoverMask;
        props.MousePenalty = props.SpeedPenaltyPercent = props.WeaponErgonomicPenalty = 0;
        props.BlocksEyewear = hard.BlocksEyewear;
        props.ConflictingItems = [.. hard.ConflictingItems!];
    }

    // The Maska-1SCh face shield, the CQCM ballistic mask, and the armoured Death Shadow mask whose place on the head ours has
    private const string Shield = "5c0919b50db834001b7ce3b9";
    private const string LightMask = "657089638db3adca1009f4ca";
    private const string HardMask = "68a9b821cdf661cc5a0626c6";

    /// <summary>Half an hour in the Intelligence Center, open from the moment the step starts.</summary>
    private void AddCraft(StoryHunters data) =>
        hideoutTable.Production.Recipes.Add(
            new HideoutProduction
            {
                Id = data.RecipeId,
                AreaType = HideoutAreas.IntelligenceCenter,
                Requirements =
                [
                    new Requirement { Type = "Area", AreaType = (int)HideoutAreas.IntelligenceCenter, RequiredLevel = 1 },
                    new Requirement { Type = "Item", TemplateId = data.DriveId, Count = 1, IsFunctional = false, IsEncoded = false, IsSpawnedInSession = false },
                    new Requirement { Type = "QuestComplete", QuestId = data.DecodePart },
                ],
                ProductionTime = 1800,
                EndProduct = data.DecodedId,
                IsEncoded = false,
                Locked = true,
                NeedFuelForAllProductionTime = false,
                Continuous = false,
                Count = 1,
                ProductionLimitCount = 0,
                IsCodeProduction = false,
            }
        );

    /// <summary>Made from one of the game's own story achievements, which only a quest can give.</summary>
    private void AddAchievement(string id, string path, string image, string finish)
    {
        var like = templateTable.Achievements.First(achievement => achievement.Id == "691213956b60607135006811");
        templateTable.Achievements.Add(
            like with
            {
                Id = id,
                ImageUrl = Pictures.Add(imageRouter, "/files/achievement", System.IO.Path.Combine(path, "images", image)),
                Index = templateTable.Achievements.Max(achievement => achievement.Index) + 1,
                Rewards = [],
                Conditions = like.Conditions with
                {
                    AvailableForFinish = like.Conditions.AvailableForFinish.Select(condition => condition with { Id = finish }).ToList(),
                },
            }
        );
    }

    private void AddTag(StoryHunters data)
    {
        var result = customItemService.CreateItemFromClone(
            new NewItemFromCloneDetails
            {
                NewItemName = "red_hunter_tag",
                ItemTplToClone = "59faff1d86f7746c51718c9c",
                ParentId = "57864a3d24597754843f8721",
                NewId = data.TagId,
                HandbookParentId = "5b47574386f77428ca22b2f1",
                HandbookPriceRoubles = 25_000,
                FleaPriceRoubles = 25_000,
                Locales = new Dictionary<string, LocaleDetails>
                {
                    ["en"] = new() { Name = data.TagName, ShortName = data.TagShortName, Description = data.TagDescription },
                },
            }
        );
        if (!result.Success)
        {
            logger.Error($"[The Broker] {data.TagName} skipped: {string.Join(", ", result.Errors)}");
            return;
        }

        var props = templateTable.Items[data.TagId].Properties!;
        UseLook(props, data.TagLook);
        KeepOutOfLoot(data.TagId);
    }

    private void UseLook(TemplateItemProperties props, string id)
    {
        var look = templateTable.Items[id].Properties!;
        props.Prefab = look.Prefab! with { };
        props.Width = look.Width;
        props.Height = look.Height;
        props.Weight = look.Weight;
        props.ItemSound = look.ItemSound;
        props.BackgroundColor = "black";
        props.QuestItem = false;
        props.StackMaxSize = 1;
        props.ExaminedByDefault = true;
        props.CanSellOnRagfair = false;
        props.CanRequireOnRagfair = false;
    }
}

/// <summary>
/// The game takes items for a story task only in a conversation, so they change hands in a call of their own. It has to wait on the
/// laptop while the part still runs, but not before the rest of it is done and the player has the items. They then travel for one
/// raid, and only after that does The Broker call again.
/// </summary>
public class TagCallPatch : AbstractPatch
{
    internal static List<StoryWait> Waits = [];
    internal static List<StoryRest> Rests = [];
    internal static List<StoryHandIn> HandIns = [];
    internal static Dictionary<string, Quest> Parts = [];
    internal static ProfileHelper Profiles = null!;
    internal static RewardHelper Rewards = null!;
    internal static List<StoryEnding> Endings = [];
    internal static string Chapter = "";

    /// <summary>Whether this player has played the chapter to its end.</summary>
    internal static bool IsFinished(MongoId sessionId) =>
        Chapter != "" && Profiles.GetPmcProfile(sessionId) is { Quests: not null } pmc && pmc.GetQuestStatus(Chapter) == QuestStatusEnum.Success;

    protected override MethodBase GetTargetMethod() =>
        typeof(QuestHelper).GetMethod(nameof(QuestHelper.GetClientQuests)) ?? throw new InvalidOperationException("GetClientQuests not found");

    /// <summary>Whoever is already past this in an older build does not hand over anything again.</summary>
    [PatchPrefix]
    public static void Prefix(MongoId sessionId)
    {
        try
        {
            if (Profiles.GetPmcProfile(sessionId) is not { Quests: not null } pmc)
                return;
            FoundPaperPatch.Count(pmc);
            // Also for those who finished the chapter before there was an achievement for each answer
            foreach (var ending in Endings.Where(ending => pmc.GetQuestStatus(ending.Call) == QuestStatusEnum.Success
                && pmc.Variables?.TryGetValue(ending.Variable, out var answer) == true && Convert.ToDouble(answer) == ending.Value
                && pmc.Achievements?.ContainsKey(ending.AchievementId) != true))
                Rewards.AddAchievementToProfile(Profiles.GetFullProfile(sessionId), ending.AchievementId);

            // The step "wait for his call" is new here: whoever has already heard the call has waited long enough
            foreach (var wait in Waits.Where(wait => pmc.GetQuestStatus(wait.Call) == QuestStatusEnum.Success && pmc.GetQuestStatus(wait.Quest) != QuestStatusEnum.Success))
            {
                pmc.Quests.RemoveAll(quest => quest.QId == wait.Quest);
                pmc.Quests.Add(
                    new QuestStatus
                    {
                        QId = wait.Quest,
                        StartTime = 1,
                        Status = QuestStatusEnum.Success,
                        StatusTimers = new() { [QuestStatusEnum.Success] = 1 },
                    }
                );
            }

            foreach (var hand in HandIns.Where(hand => hand.Call != "" && !Heard(pmc, hand.Delivery) && (Heard(pmc, hand.Call) || Heard(pmc, hand.Next))))
            {
                pmc.Quests.RemoveAll(quest => quest.QId == hand.Delivery);
                pmc.Quests.Add(
                    new QuestStatus
                    {
                        QId = hand.Delivery,
                        StartTime = 1,
                        Status = QuestStatusEnum.Success,
                        StatusTimers = new() { [QuestStatusEnum.Success] = 1 },
                    }
                );
                (pmc.Variables ??= [])[hand.Arrived] = 1;
            }
        }
        catch (Exception ex)
        {
            Hunters.Instance?.LogFailure(ex);
        }
    }

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, List<Quest> __result) => Hold(sessionId, __result);

    internal static void Hold(MongoId sessionId, List<Quest> quests)
    {
        try
        {
            if (Profiles.GetPmcProfile(sessionId) is not { } pmc)
                return;
            foreach (var rest in Rests.Where(rest => !Heard(pmc, rest.Call) && !Heard(pmc, rest.Next) && pmc.Variables?.ContainsKey(rest.Passed) != true))
                quests.RemoveAll(quest => quest.Id == rest.Call);
            foreach (var hand in HandIns)
            {
                if (quests.Exists(quest => quest.Id == hand.Delivery) && !IsReady(pmc, hand))
                    quests.RemoveAll(quest => quest.Id == hand.Delivery);
                if (hand.Call != "" && !Heard(pmc, hand.Call) && pmc.Variables?.ContainsKey(hand.Arrived) != true)
                    quests.RemoveAll(quest => quest.Id == hand.Call);
            }
        }
        catch (Exception ex)
        {
            Hunters.Instance?.LogFailure(ex);
        }
    }

    internal static bool Heard(PmcData pmc, MongoId quest) =>
        pmc.GetQuestStatus(quest) is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish or QuestStatusEnum.Success;

    private static bool IsReady(PmcData pmc, StoryHandIn hand) =>
        Heard(pmc, hand.Delivery) || pmc.GetQuestStatus(hand.Part) == QuestStatusEnum.Success || Lacks(pmc, hand.Part).Count == 0;

    /// <summary>What is still to do in a part. Items to hand over count as soon as the player has them.</summary>
    internal static List<QuestCondition> Lacks(PmcData pmc, string part)
    {
        var known = pmc.Quests!.FirstOrDefault(quest => quest.QId == part)?.CompletedConditions;
        return Parts[part]
            .Conditions.AvailableForFinish!.Where(condition =>
            {
                if (known?.Contains(condition.Id) == true)
                    return false;
                if (condition.ConditionType == "CompletableItem")
                    return pmc.CompletableItems?.GetValueOrDefault(condition.Target!.Item!) != true;
                var done = pmc.TaskConditionCounters?.TryGetValue(condition.Id, out var counter) == true ? counter.Value ?? 0 : 0;
                if (condition.ConditionType == "HandoverItem")
                    done += pmc.Inventory!.Items!.Count(item => condition.Target!.List!.Contains(item.Template.ToString()));
                return done < condition.Value;
            })
            .ToList();
    }
}

/// <summary>
/// The picture of the chapter as one more main menu background in the game's own settings. The plugin draws it and gives the entry its
/// own kind. For the game's data it is another Factory, so that nothing breaks for somebody without the plugin.
/// </summary>
public class BackgroundPatch : AbstractPatch
{
    internal static readonly MongoId Id = new("39f0456e89e9887decb2a6f2");
    private static string _achievement = "";
    private static TemplateTable? _templates;

    internal static void Add(TemplateTable templates, LocaleTable locales, string achievement)
    {
        _templates = templates;
        _achievement = achievement;
        const string name = "TheBrokerEnvironmentUI";
        templates.Customization[Id] = new CustomizationItem
        {
            Id = Id,
            Name = name,
            Parent = CustomisationTypeId.ENVIRONMENT_UI,
            Type = "Item",
            Properties = new CustomizationProperties
            {
                Name = name,
                ShortName = name,
                Description = name,
                Side = ["Savage", "Bear", "Usec"],
                ProfileVersions = [],
                AvailableAsDefault = false,
                // Not in the list at all until it is unlocked
                HiddenByDefault = true,
                EnvironmentUIType = "FactoryEnvironmentUiType",
            },
        };
        // The game looks up the name of an entry by its kind, which for ours is only a number (MenuPicture.cs)
        foreach (var language in locales.Global.Values)
            language.AddTransformer(locale =>
            {
                locale!["7707"] = "The Hunting Party";
                return locale;
            });
    }

    /// <summary>In the profile once it has been the background. From then on it is up to the player.</summary>
    private static readonly MongoId Shown = new("385e8130b29498d59d7d04fe");

    /// <summary>0 = locked, 1 = unlocked, 2 = chosen, 3 = the chapter is finished and it has never been chosen, so the game should do that now.</summary>
    internal static int State(MongoId sessionId)
    {
        var pmc = TagCallPatch.Profiles?.GetPmcProfile(sessionId);
        if (pmc is null || !TagCallPatch.IsFinished(sessionId) && pmc.Achievements?.ContainsKey(_achievement) != true)
            return 0;
        if (pmc.MetaCustomization?.Environment == Id)
        {
            (pmc.Variables ??= [])[Shown] = 1;
            return 2;
        }

        return TagCallPatch.IsFinished(sessionId) && pmc.Variables?.ContainsKey(Shown) != true ? 3 : 1;
    }

    protected override MethodBase GetTargetMethod() =>
        typeof(CustomizationController).GetMethod(nameof(CustomizationController.GetCustomisationStorage))
        ?? throw new InvalidOperationException("GetCustomisationStorage not found");

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, List<CustomisationStorage> __result)
    {
        try
        {
            if (State(sessionId) == 0)
                return;
            Wardrobe.Unlock(__result, _templates!);
            if (!__result.Exists(unlocked => unlocked.Id == Id))
                __result.Add(new CustomisationStorage { Id = Id, Source = "achievement", Type = CustomisationType.ENVIRONMENT });
        }
        catch (Exception ex)
        {
            Hunters.Instance?.LogFailure(ex);
        }
    }
}

/// <summary>
/// The game asks for its quests when it starts and after a raid. The messages come out of a craft in the hideout, so the call that
/// takes them is sent along with them. Otherwise the laptop would stay dark until the next raid.
/// </summary>
public class DecodedPatch : AbstractPatch
{
    internal static StoryHunters Data = new();

    protected override MethodBase GetTargetMethod() =>
        typeof(HideoutController).GetMethod(nameof(HideoutController.TakeProduction)) ?? throw new InvalidOperationException("TakeProduction not found");

    [PatchPostfix]
    public static void Postfix(HideoutTakeProductionRequestData request, MongoId sessionID, ItemEventRouterResponse __result)
    {
        try
        {
            if (request.RecipeId != Data.RecipeId || Helper is null || __result.ProfileChanges?.GetValueOrDefault(sessionID) is not { } changes)
                return;
            if (Helper.GetClientQuests(sessionID).Find(quest => quest.Id == Data.GiveCall && quest.SptStatus == QuestStatusEnum.AvailableForStart) is not { } call)
                return;
            changes.Quests ??= [];
            changes.Quests.Add(call);
            Hunters.Instance?.LogNote("The drive is decoded, The Broker calls");
        }
        catch (Exception ex)
        {
            Hunters.Instance?.LogFailure(ex);
        }
    }

    internal static QuestHelper? Helper;
}

/// <summary>The same for the list the game gets the moment Old Colours starts.</summary>
public class TagCallOnStartPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(QuestHelper).GetMethod(nameof(QuestHelper.GetNewlyAccessibleQuestsWhenStartingQuest))
        ?? throw new InvalidOperationException("GetNewlyAccessibleQuestsWhenStartingQuest not found");

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, List<Quest> __result) => TagCallPatch.Hold(sessionId, __result);
}

/// <summary>
/// The folders of part 4 count as soon as they are looted (ObjectivePatches.cs does that in the raid). Up to 1.0.1 they had to be read,
/// and a folder that was found but not read never came back. The game starts with a check of the profile, which is where those players
/// get past it.
/// </summary>
public class FoundPaperPatch : AbstractPatch
{
    internal static List<StoryPaper> Papers = [];

    protected override MethodBase GetTargetMethod() =>
        typeof(ProfileFixerService).GetMethod(nameof(ProfileFixerService.CheckForAndFixPmcProfileIssues))
        ?? throw new InvalidOperationException("CheckForAndFixPmcProfileIssues not found");

    [PatchPostfix]
    public static void Postfix(PmcData pmcProfile) => Count(pmcProfile);

    internal static void Count(PmcData? pmc)
    {
        if (pmc?.CompletableItems is not { } found)
            return;
        foreach (var paper in Papers.Where(paper => found.ContainsKey(paper.Id)))
            found[paper.Id] = true;
    }
}

/// <summary>
/// The Broker's and Talbot's masks took a single cell up to 1.0.1. One that no longer fits where it lies goes to a free place in the
/// stash, or on the sorting table, before the game gets to see the profile.
/// </summary>
public class GrownMaskPatch : AbstractPatch
{
    internal const int Size = 2;
    internal static readonly HashSet<MongoId> Masks = [];
    internal static InventoryHelper Inventories = null!;
    internal static TemplateTable Items = null!;
    internal static ISptLogger<Story> Log = null!;

    protected override MethodBase GetTargetMethod() =>
        typeof(ProfileFixerService).GetMethod(nameof(ProfileFixerService.CheckForAndFixPmcProfileIssues))
        ?? throw new InvalidOperationException("CheckForAndFixPmcProfileIssues not found");

    [PatchPostfix]
    public static void Postfix(PmcData pmcProfile)
    {
        if (pmcProfile?.Inventory?.Items is not { } items)
            return;
        // Whatever is worn or shown in the Hall of Fame has no place in a grid
        foreach (var mask in items.Where(item => Masks.Contains(item.Template) && item.Location is not null).ToList())
        {
            var at = items.IndexOf(mask);
            items.RemoveAt(at);
            try
            {
                if (!Fits(pmcProfile, mask) && !Move(pmcProfile, mask))
                    Log.Warning("[The Broker] There is no room for a mask that has grown, move it in the game");
            }
            catch (Exception ex)
            {
                Log.Error($"[The Broker] A mask stays where it is: {ex}");
            }
            finally
            {
                items.Insert(at, mask);
            }
        }
    }

    private static bool Fits(PmcData pmc, Item mask)
    {
        if (mask.GetParsedLocation() is not { X: { } x, Y: { } y } || Map(pmc, mask) is not { } map)
            return false;
        if (x < 0 || y < 0 || y + Size > map.GetLength(0) || x + Size > map.GetLength(1))
            return false;
        for (var row = y; row < y + Size; row++)
        for (var column = x; column < x + Size; column++)
            if (map[row, column] != 0)
                return false;
        return true;
    }

    /// <summary>What is taken in the grid the mask lies in, without the mask itself.</summary>
    private static int[,]? Map(PmcData pmc, Item mask)
    {
        var inventory = pmc.Inventory!;
        if (mask.ParentId == inventory.Stash?.ToString())
            return Inventories.GetStashSlotMap(pmc);
        if (mask.ParentId == inventory.SortingTable?.ToString())
            return Inventories.GetSortingTableSlotMap(pmc);
        var holder = inventory.Items!.Find(item => item.Id.ToString() == mask.ParentId);
        var grid = holder is null ? null : Items.Items.GetValueOrDefault(holder.Template)?.Properties?.Grids?.FirstOrDefault(grid => grid.Name == mask.SlotId)?.Properties;
        if (grid?.CellsH is not { } columns || grid.CellsV is not { } rows)
            return null;
        // A backpack or rig can have several grids
        var inside = inventory.Items.Where(item => item.ParentId != mask.ParentId || item.SlotId == mask.SlotId);
        return Inventories.GetContainerMap(columns, rows, inside, holder!.Id);
    }

    private static bool Move(PmcData pmc, Item mask)
    {
        var inventory = pmc.Inventory!;
        foreach (var (place, map) in new (MongoId?, Func<int[,]>)[]
        {
            (inventory.Stash, () => Inventories.GetStashSlotMap(pmc)),
            (inventory.SortingTable, () => Inventories.GetSortingTableSlotMap(pmc)),
        })
        {
            if (place is not { } id || map().FindSlotForItem(Size, Size) is not { Success: true, X: { } x, Y: { } y })
                continue;
            mask.ParentId = id.ToString();
            mask.SlotId = "hideout";
            mask.Location = new ItemLocationOrIndex(new ItemLocation { X = x, Y = y, R = ItemRotation.Horizontal, Rotation = false });
            Log.Info($"[The Broker] A mask is larger now and has moved to {(id == inventory.Stash ? "a free place in the stash" : "the sorting table")}");
            return true;
        }
        return false;
    }
}

/// <summary>The end of a raid, as PMC or Scav and however it went, is when the tags or the ledger reach The Broker.</summary>
public class TagsTravelPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.EndLocalRaidAsync))
        ?? throw new InvalidOperationException("EndLocalRaidAsync not found");

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, EndLocalRaidRequestData request)
    {
        try
        {
            // Moving on to the next map is still the same raid
            if (request.Results?.Result == ExitStatus.TRANSIT)
                RestStartPatch.Moving[sessionId] = true;
            else
            {
                RestStartPatch.Moving.TryRemove(sessionId, out _);
                Arrive(sessionId);
            }
        }
        catch (Exception ex)
        {
            Hunters.Instance?.LogFailure(ex);
        }
    }

    public static void Arrive(MongoId sessionId)
    {
        if (TagCallPatch.Profiles.GetPmcProfile(sessionId) is not { } pmc)
            return;
        foreach (var hand in TagCallPatch.HandIns.Where(hand => hand.Call != "" && pmc.GetQuestStatus(hand.Delivery) == QuestStatusEnum.Success))
            (pmc.Variables ??= [])[hand.Arrived] = 1;
        // The part ends inside a raid. That raid does not count, only one that began afterwards
        if (RestStartPatch.Running.TryRemove(sessionId, out var passing))
            foreach (var rest in passing)
            {
                (pmc.Variables ??= [])[rest.Passed] = 1;
                Hunters.Instance?.LogNote($"The Broker has had his raid after part {rest.Part}");
            }
    }
}

/// <summary>Remembers at the start of a raid which parts are already behind the player, so this raid is the one The Broker needs.</summary>
public class RestStartPatch : AbstractPatch
{
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<MongoId, List<StoryRest>> Running = [];

    // Who left the last map through a transit. The game calls every normal raid a "common transition", so its own flag says nothing
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<MongoId, bool> Moving = [];

    protected override MethodBase GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.StartLocalRaidAsync))
        ?? throw new InvalidOperationException("StartLocalRaidAsync not found");

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, StartLocalRaidRequestData request)
    {
        try
        {
            // Coming from another map is still the same raid
            if (Moving.TryRemove(sessionId, out _) || TagCallPatch.Profiles.GetPmcProfile(sessionId) is not { } pmc)
                return;
            Running[sessionId] = TagCallPatch.Rests.Where(rest => pmc.GetQuestStatus(rest.Part) == QuestStatusEnum.Success).ToList();
        }
        catch (Exception ex)
        {
            Hunters.Instance?.LogFailure(ex);
        }
    }
}
