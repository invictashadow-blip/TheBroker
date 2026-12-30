using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Services.Modding.Custom;
using SPTarkov.Server.Core.Utils.Json;

namespace RedValuables;

/// <summary>Adds The Broker: a trader who only takes red items, with sealed crates, a quest chain and the Vault container.</summary>
[Injectable(TypePriority = OnLoadOrder.Preload + 2)]
public class Broker(
    ISptLogger<Broker> logger,
    ModHelper modHelper,
    TemplateTable templateTable,
    TradersTable tradersTable,
    LocaleTable localeTable,
    PresetHelper presetHelper,
    CustomItemService customItemService,
    CustomQuestService customQuestService,
    ImageRouter imageRouter,
    InventoryConfig inventoryConfig,
    ItemConfig itemConfig,
    PmcConfig pmcConfig,
    TraderConfig traderConfig,
    RagfairConfig ragfairConfig
) : IOnLoad
{
    private const string CrateType = "RedValuables ";
    private readonly Dictionary<string, BrokerGun> _guns = [];

    public static Broker? Instance { get; private set; }

    /// <summary>What the client plugin needs to count looted safes.</summary>
    public SafeInfo Safes { get; private set; } = new([], [], []);

    private static readonly string[] GameModes = ["regular", "pve", "pvp-season"];

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var path = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        var config = modHelper.GetJsonDataFromFile<ModConfig>(path, "config.json");
        var data = modHelper.GetJsonDataFromFile<BrokerData>(path, "broker.json");

        // The container and the crates are always added, so a stash that holds one stays valid without the trader
        AddContainer(data.Container);
        data.Crates.ForEach(AddCrate);
        Instance = this;
        new CratePatch().Enable();
        if (!config.BrokerEnabled)
            return Task.CompletedTask;

        if (config.ShortQuests)
        {
            foreach (var quest in data.Quests)
            {
                quest.Safes = Math.Min(quest.Safes, 1);
                quest.Bosses = Math.Min(quest.Bosses, 1);
            }

            logger.Warning("[The Broker] ShortQuests is on: side quests ask for one safe and one boss at most");
        }

        AddTrader(data, Pictures.Add(imageRouter, "/files/trader/avatar", System.IO.Path.Combine(path, "images", "broker.png")));
        var quests = data.Quests.Count(quest => AddQuest(quest, data, path));
        if (data.SkierTalk is not null)
            AddTalk(data.SkierTalk);
        templateTable.Dialogue.Elements.AddRange(data.Calls);
        Safes = new SafeInfo(
            data.Safes,
            data.Quests.Where(quest => quest.Safes > 0).ToDictionary(quest => quest.Id, quest => new SafeGoal(quest.SafesConditionId, quest.Safes)),
            data.Quests.Where(quest => quest.Bosses == 1).ToDictionary(quest => quest.BossesConditionId, quest => quest.BossesConditionId)
        );
        logger.Success($"[The Broker] The Broker is open: {tradersTable[data.Id].Assort!.Items!.Count} trades, {quests} quests");
        return Task.CompletedTask;
    }

    private bool AddItem(string id, string cloneOf, string name, string shortName, string description, double price)
    {
        var source = templateTable.Items[cloneOf];
        var result = customItemService.CreateItemFromClone(
            new NewItemFromCloneDetails
            {
                NewItemName = $"red_{shortName.ToLowerInvariant()}",
                ItemTplToClone = cloneOf,
                ParentId = source.Parent,
                NewId = id,
                HandbookParentId = "5b5f6fa186f77409407a7eb7", // Containers
                HandbookPriceRoubles = price,
                FleaPriceRoubles = price,
                Locales = new Dictionary<string, LocaleDetails>
                {
                    ["en"] = new() { Name = name, ShortName = shortName, Description = description },
                },
            }
        );
        if (!result.Success)
        {
            logger.Error($"[The Broker] {name} skipped: {string.Join(", ", result.Errors)}");
            return false;
        }

        var props = templateTable.Items[id].Properties!;
        props.CanSellOnRagfair = false;
        props.CanRequireOnRagfair = false;
        props.ExaminedByDefault = true;
        itemConfig.RewardItemBlacklist.Add(id);
        ragfairConfig.Dynamic.Blacklist.Custom.Add(id);
        pmcConfig.GlobalLootBlacklist.Add(id);
        return true;
    }

    private void AddContainer(BrokerContainer item)
    {
        if (!AddItem(item.Id, item.LookFrom, item.Name, item.ShortName, item.Description, 10_000_000))
            return;
        var props = templateTable.Items[item.Id].Properties!;
        var grid = props.Grids!.First();
        props.BackgroundColor = "red";
        if (item.Bundle != "")
            props.Prefab = props.Prefab! with { Path = item.Bundle };
        props.Grids =
        [
            grid with
            {
                Id = item.GridId,
                Parent = item.Id,
                Properties = grid.Properties! with { CellsH = item.Width, CellsV = item.Height },
            },
        ];
    }

    private void AddCrate(BrokerCrate crate)
    {
        if (!AddItem(crate.Id, crate.LookFrom, crate.Name, crate.ShortName, crate.Description, 100_000))
            return;
        var props = templateTable.Items[crate.Id].Properties!;
        props.BackgroundColor = "red";
        if (crate.Bundle != "")
        {
            props.Prefab = props.Prefab! with { Path = crate.Bundle };
            props.Width = crate.Width;
            props.Height = crate.Height;
        }

        if (crate.Gun is not null)
            _guns[CrateType + crate.Name] = crate.Gun;
        inventoryConfig.RandomLootContainers[crate.Id] = new RewardDetails
        {
            Type = CrateType + crate.Name,
            RewardCount = 0,
            FoundInRaid = true,
            RewardGroups = crate.Groups.Select(group => new RewardGroup { Count = group.Count, RewardTplPool = group.Pool }).ToList(),
        };
    }

    /// <summary>The game can only fill a crate with single items, so a built gun and its loaded magazines are added here.</summary>
    public void AddGun(string? crateType, List<List<Item>> loot)
    {
        if (crateType is null || !_guns.TryGetValue(crateType, out var gun))
            return;
        var preset = presetHelper.GetPreset(gun.Preset)?.Items;
        if (preset is null)
        {
            logger.Error($"[The Broker] {crateType}: gun preset {gun.Preset} does not exist");
            return;
        }

        for (var i = 0; i < gun.Count; i++)
            loot.InsertRange(0, BuildGun(gun, preset));

        foreach (var item in loot.SelectMany(items => items))
        {
            item.Upd ??= new Upd();
            item.Upd.SpawnedInSession = true;
        }
    }

    /// <summary>One built gun with a full magazine, followed by its spare magazines.</summary>
    private List<List<Item>> BuildGun(BrokerGun gun, List<Item> preset)
    {
        var ids = preset.ToDictionary(item => item.Id.ToString(), _ => new MongoId());
        var built = preset
            .Where(item => item.SlotId is not ("cartridges" or "patron_in_weapon"))
            .Select(item => new Item
            {
                Id = ids[item.Id.ToString()],
                Template = item.Template,
                ParentId = item.ParentId is not null && ids.TryGetValue(item.ParentId, out var parent) ? parent.ToString() : null,
                SlotId = item.ParentId is not null && ids.ContainsKey(item.ParentId) ? item.SlotId : null,
                Upd = item.Upd is null ? new Upd() : item.Upd with { },
            })
            .ToList();
        var weapon = built[0].Upd!;
        weapon.StackObjectsCount = 1;
        // the best rare enhancement a repair kit can give: 20% less spread, kept until durability drops below 75
        var durability = templateTable.Items[built[0].Template].Properties!.MaxDurability ?? 100;
        weapon.Repairable = new UpdRepairable { Durability = durability, MaxDurability = durability };
        weapon.Buff = new UpdBuff
        {
            Rarity = "Rare",
            BuffType = RepairBuffType.WeaponSpread,
            Value = 0.8,
            ThresholdDurability = 75,
        };
        var magazine = built.First(item => item.SlotId == "mod_magazine");
        built.AddRange(Rounds(magazine, gun.Ammo));
        List<List<Item>> result = [built];
        for (var i = 1; i < gun.Magazines; i++)
        {
            var spare = new Item { Id = new MongoId(), Template = magazine.Template, Upd = new Upd { StackObjectsCount = 1 } };
            result.Add([spare, .. Rounds(spare, gun.Ammo)]);
        }

        return result;
    }

    private List<Item> Rounds(Item magazine, string ammo)
    {
        var left = (int)(templateTable.Items[magazine.Template].Properties!.Cartridges!.First().MaxCount ?? 0);
        var stack = templateTable.Items[ammo].Properties!.StackMaxSize;
        var rounds = new List<Item>();
        while (left > 0)
        {
            var count = Math.Min(left, stack);
            rounds.Add(
                new Item
                {
                    Id = new MongoId(),
                    Template = ammo,
                    ParentId = magazine.Id.ToString(),
                    SlotId = "cartridges",
                    Location = new ItemLocationOrIndex(rounds.Count),
                    Upd = new Upd { StackObjectsCount = count },
                }
            );
            left -= count;
        }

        return rounds;
    }

    private void AddTrader(BrokerData data, string avatar)
    {
        MongoId id = data.Id;
        var offers = data.Offers.Where(offer => templateTable.Items.ContainsKey(offer.Tpl) && offer.Cost.All(tpl => templateTable.Items.ContainsKey(tpl))).ToList();
        tradersTable[id] = new Trader
        {
            Base = new TraderBase
            {
                Id = id,
                Name = data.Nickname,
                Surname = data.Nickname,
                Nickname = data.Nickname,
                Location = data.Location,
                Avatar = avatar,
                AvailableInRaid = false,
                BalanceRub = 0,
                BalanceDollar = 0,
                BalanceEuro = 0,
                BuyerUp = false,
                Currency = CurrencyType.RUB,
                CustomizationSeller = false,
                Discount = 0,
                DiscountEnd = 0,
                GridHeight = 200,
                ProhibitedItemsSellModifier = 0,
                Medic = false,
                UnlockedByDefault = false,
                IsAvailableInPVE = true,
                IsCanTransferItems = false,
                TransferableItems = new ItemBuyData { Category = [], IdList = [] },
                ProhibitedTransferableItems = new ItemBuyData { Category = [], IdList = [] },
                ItemsBuy = new ItemBuyData { Category = [], IdList = [] },
                ItemsBuyProhibited = new ItemBuyData { Category = [], IdList = [] },
                ItemsSell = [],
                SellCategory = [],
                NextResupply = 0,
                // What the hideout laptop opens when he calls
                MainDialogue = data.MainDialogue,
                Insurance = new TraderInsurance
                {
                    Availability = false,
                    ExcludedCategory = [],
                    MinPayment = 0,
                    MinReturnHour = 0,
                    MaxReturnHour = 0,
                    MaxStorageTime = 0,
                },
                Repair = new TraderRepair
                {
                    Availability = false,
                    Currency = "5449016a4bdc2d6f028b456f",
                    CurrencyCoefficient = 1,
                    Quality = 0,
                    ExcludedCategory = [],
                    ExcludedIdList = [],
                },
                LoyaltyLevels = data
                    .LevelStanding.Select(standing => new TraderLoyaltyLevel { MinLevel = 1, MinSalesSum = 0, MinStanding = standing, RepairPriceCoefficient = 0, InsurancePriceCoefficient = 0, HealPriceCoefficient = 0, ExchangePriceCoefficient = 0, BuyPriceCoefficient = 0 })
                    .ToList(),
            },
            Assort = new TraderAssort
            {
                NextResupply = 0,
                Items = offers
                    .Select(offer => new Item
                    {
                        Id = offer.Id,
                        Template = offer.Tpl,
                        ParentId = "hideout",
                        SlotId = "hideout",
                        Upd = new Upd { UnlimitedCount = true, StackObjectsCount = 9999 },
                    })
                    .ToList(),
                BarterScheme = offers.ToDictionary(
                    offer => (MongoId)offer.Id,
                    offer => new List<List<BarterScheme>>
                    {
                        offer
                            .Cost.GroupBy(tpl => tpl)
                            .Select(tpl => new BarterScheme { Type = "ItemRequirement", Count = tpl.Count(), Template = tpl.Key })
                            .ToList(),
                    }
                ),
                LoyalLevelItems = offers.ToDictionary(offer => (MongoId)offer.Id, offer => offer.Level),
            },
            QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>
            {
                ["started"] = [],
                ["success"] = offers.Where(offer => offer.Quest != "").ToDictionary(offer => (MongoId)offer.Id, offer => (MongoId)offer.Quest),
                ["fail"] = [],
            },
            Dialogue = new Dictionary<string, List<string>?>(),
        };

        traderConfig.UpdateTime.Add(new UpdateTime { Name = "broker", TraderId = id, Seconds = new MinMax<int>(3600, 7200) });
        ragfairConfig.Traders[id] = true;

        var texts = new Dictionary<string, string>
        {
            [$"{data.Id} FullName"] = data.FullName,
            [$"{data.Id} FirstName"] = data.FirstName,
            [$"{data.Id} Nickname"] = data.Nickname,
            [$"{data.Id} Location"] = data.Location,
            [$"{data.Id} Description"] = data.Description,
            // What the hideout laptop offers while he is calling
            ["Hideout/DialogueEntryPoint/TheBroker"] = "Contact The Broker",
        };
        foreach (var language in localeTable.Global.Values)
        {
            language.AddTransformer(locale =>
            {
                foreach (var (key, text) in texts)
                    locale![key] = text;
                return locale;
            });
        }

        // The game writes objectives like Skier's Intelligence Center itself, from this one text for every quest
        if (localeTable.Global.TryGetValue("en", out var english))
        {
            english.AddTransformer(locale =>
            {
                if (locale!.TryGetValue("QuestCondition/HideoutArea", out var text) && text == "{0} level {1}")
                    locale["QuestCondition/HideoutArea"] = "Build {0} level {1}";
                return locale;
            });
        }
    }

    private void AddTalk(BrokerTalk talk)
    {
        var dialogs = templateTable.Dialogue.Elements;
        var hub = dialogs.FirstOrDefault(dialog => dialog.Id == talk.HubId);
        if (hub is null)
        {
            logger.Error("[The Broker] Skier's conversations are missing, the quest Red Flag cannot be finished");
            return;
        }

        // While Skier waits for the visit, only the new greeting may come up
        foreach (var line in hub.Lines.Where(line => line.DialogSide == "Npc"))
        {
            var first = line.Actions.Any(action => action.Type == "SwitchDialog" && action.DialogId == talk.FirstMeetingDialog);
            foreach (var group in line.Trigger.Conditions)
            {
                if (!group.Conditions.OfType<TraderDialogVariableValueCondition>().Any(x => x.VariableId == hub.MainVariable && x.Value == 0))
                    continue;
                group.Conditions.Add(
                    new TraderDialogVariableValueCondition
                    {
                        Type = "VariableValue",
                        VariableId = talk.Pending,
                        Value = 0,
                        Operator = "==",
                    }
                );
                // Before the story gets there this greeting leads into a conversation without any answers
                if (first)
                    group.Conditions.Add(talk.FirstMeetingCondition);
            }
        }

        hub.Lines.InsertRange(0, talk.HubLines);
        foreach (var texts in hub.LocalizationDictionary.Values)
        foreach (var (id, text) in talk.HubTexts)
            texts[id] = text;
        dialogs.Add(talk.Dialog);
    }

    private bool AddQuest(BrokerQuest quest, BrokerData data, string path)
    {
        var image = Pictures.Add(imageRouter, "/files/quest/icon", System.IO.Path.Combine(path, "images", $"{quest.Image}.png"));
        var texts = new Dictionary<string, string>
        {
            [$"{quest.Id} name"] = quest.Name,
            [$"{quest.Id} description"] = quest.Description,
            [$"{quest.Id} successMessageText"] = quest.Success,
            [$"{quest.Id} startedMessageText"] = "",
            [$"{quest.Id} failMessageText"] = "",
            [$"{quest.Id} note"] = "",
            [$"{quest.Id} changeQuestMessageText"] = "",
            [$"{quest.Id} acceptPlayerMessage"] = "",
            [$"{quest.Id} declinePlayerMessage"] = "",
            [$"{quest.Id} completePlayerMessage"] = "",
        };
        foreach (var handIn in quest.HandIns)
            texts[handIn.ConditionId] = handIn.Text;
        if (quest.Safes > 0)
            texts[quest.SafesConditionId] = quest.SafesText;

        var rewards = new List<Reward>
        {
            NewReward(quest.ExperienceId, RewardType.Experience, quest.Experience),
            NewReward(quest.StandingId, RewardType.TraderStanding, quest.Standing) with { Target = quest.TraderId },
        };
        rewards.AddRange(quest.Skills.Select(skill => NewReward(skill.Id, RewardType.Skill, skill.Levels * 100) with { Target = skill.Skill }));
        if (quest.UnlockTraderId != "")
            rewards.Add(NewReward(quest.UnlockRewardId, RewardType.TraderUnlock, 0) with { Target = quest.UnlockTraderId, Value = null });
        rewards.AddRange(
            quest.Rewards.Select(reward =>
                NewReward(reward.Id, RewardType.Item, 1) with
                {
                    Target = reward.ItemId,
                    FindInRaid = true,
                    IsEncoded = false,
                    IsDeliverByMail = true,
                    Items =
                    [
                        new Item { Id = reward.ItemId, Template = reward.Tpl, Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true } },
                    ],
                }
            )
        );
        // Shown as "Unlocks assortment at The Broker". The trades themselves are unlocked by the trader's quest list
        rewards.AddRange(
            data.Offers.Where(offer => offer.Quest == quest.Id && templateTable.Items.ContainsKey(offer.Tpl))
                .Select(offer =>
                    NewReward(offer.RewardId, RewardType.AssortmentUnlock, 0) with
                    {
                        Value = null,
                        Target = offer.RewardItemId,
                        TraderId = new StringOrInt(data.Id),
                        LoyaltyLevel = offer.Level,
                        Items = [new Item { Id = offer.RewardItemId, Template = offer.Tpl }],
                    }
                )
        );

        var start = new List<QuestCondition>();
        if (quest.Previous != "")
        {
            start.Add(
                NewCondition(quest.StartConditionId, "Quest", 0) with
                {
                    Target = new ListOrT<string>(null, quest.Previous),
                    Status = [QuestStatusEnum.Success],
                    AvailableAfter = 0,
                    Dispersion = 0,
                }
            );
        }
        else if (quest.MinLevel > 0)
        {
            start.Add(NewCondition(quest.StartConditionId, "Level", 0) with { CompareMethod = ">=", Value = quest.MinLevel });
        }

        var finish = quest
            .HandIns.Select(
                (handIn, index) =>
                    NewCondition(handIn.ConditionId, "HandoverItem", index) with
                    {
                        Target = new ListOrT<string>(handIn.Tpls, null),
                        Value = 1,
                        // Traded reds count too, so trade-ups can fill the last gaps
                        OnlyFoundInRaid = false,
                        DogtagLevel = 0,
                        MinDurability = 0,
                        MaxDurability = 100,
                        IsEncoded = false,
                    }
            )
            .ToList();
        if (quest.Safes > 0)
        {
            // The zone does not exist, so the game never raises this counter. The client plugin does, for every looted safe.
            finish.Add(
                NewCondition(quest.SafesConditionId, "CounterCreator", finish.Count) with
                {
                    Value = quest.Safes,
                    Type = "Discover",
                    OneSessionOnly = false,
                    IsResetOnConditionFailed = false,
                    IsNecessary = false,
                    DoNotResetIfCounterCompleted = false,
                    CompleteInSeconds = 0,
                    IsNotGroupProgress = false,
                    Counter = new QuestConditionCounter
                    {
                        Id = quest.SafesCounterId,
                        Conditions =
                        [
                            new QuestConditionCounterCondition
                            {
                                Id = quest.SafesPlaceId,
                                DynamicLocale = false,
                                Target = new ListOrT<string>(null, "redvaluables_safe"),
                                Value = 1,
                                ConditionType = "VisitPlace",
                            },
                        ],
                    },
                }
            );
        }

        if (quest.HideoutLevel > 0)
        {
            texts[quest.HideoutConditionId] = quest.HideoutText;
            finish.Add(
                NewCondition(quest.HideoutConditionId, "HideoutArea", finish.Count) with
                {
                    AreaType = (HideoutAreas)quest.HideoutArea,
                    CompareMethod = ">=",
                    Value = quest.HideoutLevel,
                }
            );
        }

        if (quest.Bosses > 0)
        {
            texts[quest.BossesConditionId] = quest.BossesText;
            finish.Add(
                NewCondition(quest.BossesConditionId, "CounterCreator", finish.Count) with
                {
                    Value = quest.Bosses,
                    Type = "Elimination",
                    OneSessionOnly = false,
                    IsResetOnConditionFailed = false,
                    IsNecessary = false,
                    DoNotResetIfCounterCompleted = false,
                    CompleteInSeconds = 0,
                    IsNotGroupProgress = false,
                    Counter = new QuestConditionCounter
                    {
                        Id = quest.BossesCounterId,
                        Conditions =
                        [
                            new QuestConditionCounterCondition
                            {
                                Id = quest.BossesKillId,
                                DynamicLocale = false,
                                ConditionType = "Kills",
                                Target = new ListOrT<string>(null, "Savage"),
                                SavageRole = data.BossRoles,
                                CompareMethod = ">=",
                                Value = 1,
                                Weapon = [],
                                Distance = new CounterConditionDistance { Value = 0, CompareMethod = ">=" },
                                WeaponModsInclusive = [],
                                WeaponModsExclusive = [],
                                EnemyEquipmentInclusive = [],
                                EnemyEquipmentExclusive = [],
                                WeaponCaliber = [],
                                BodyPart = [],
                                Daytime = new DaytimeCounter { From = 0, To = 0 },
                                EnemyHealthEffects = [],
                                EnemyHealthBuffs = [],
                                ResetOnSessionEnd = false,
                            },
                        ],
                    },
                }
            );
        }

        var started = new List<Reward>();
        if (quest.Talk is { } talk)
        {
            texts[talk.ConditionId] = talk.Text;
            foreach (var condition in finish)
            {
                condition.Index++;
                condition.VisibilityConditions = [new VisibilityCondition { Id = talk.VisibilityId, Target = talk.ConditionId, ConditionType = "CompleteCondition" }];
            }

            finish.Insert(0, NewCondition(talk.ConditionId, "GlobalVariableValue", 0) with { Target = new ListOrT<string>(null, talk.Variable), CompareMethod = ">=", Value = 1 });
            started.Add(NewReward(talk.PendingRewardId, RewardType.GlobalVariable, 1) with { Target = talk.Pending, IsHidden = true });
            started.Add(NewReward(talk.DialogueRewardId, RewardType.TraderDialogueUnlock, 0) with { Target = quest.TraderId, Value = null });
        }

        var result = customQuestService.CreateQuest(
            new NewQuestDetails
            {
                NewQuest = new Quest
                {
                    Id = quest.Id,
                    TraderId = quest.TraderId,
                    Name = $"{quest.Id} name",
                    Description = $"{quest.Id} description",
                    Note = $"{quest.Id} note",
                    SuccessMessageText = $"{quest.Id} successMessageText",
                    StartedMessageText = $"{quest.Id} startedMessageText",
                    FailMessageText = $"{quest.Id} failMessageText",
                    ChangeQuestMessageText = $"{quest.Id} changeQuestMessageText",
                    AcceptPlayerMessage = $"{quest.Id} acceptPlayerMessage",
                    DeclinePlayerMessage = $"{quest.Id} declinePlayerMessage",
                    CompletePlayerMessage = $"{quest.Id} completePlayerMessage",
                    AcceptanceAndFinishingSource = "eft",
                    ProgressSource = "eft",
                    Location = "any",
                    Image = image,
                    Icon = "",
                    Type = QuestTypeEnum.PickUp,
                    Side = "Pmc",
                    CanShowNotificationsInGame = true,
                    InstantComplete = false,
                    IsKey = false,
                    Restartable = false,
                    SecretQuest = false,
                    Status = QuestStatusEnum.Locked,
                    RankingModes = [],
                    GameModes = [],
                    ArenaLocations = [],
                    Conditions = new QuestConditionTypes
                    {
                        AvailableForStart = start,
                        AvailableForFinish = finish,
                        Fail = [],
                        AutoStart = [],
                    },
                    Rewards = new Dictionary<string, List<Reward>>
                    {
                        ["Started"] = started,
                        ["Success"] = rewards,
                        ["Fail"] = [],
                    },
                },
                Locales = localeTable.Global.Keys.ToDictionary(language => language, _ => texts),
            }
        );
        if (!result.Success)
            logger.Error($"[The Broker] Quest {quest.Name} skipped: {string.Join(", ", result.Errors)}");
        return result.Success;
    }

    private static QuestCondition NewCondition(string id, string type, int index) =>
        new()
        {
            Id = id,
            ConditionType = type,
            Index = index,
            DynamicLocale = false,
            GlobalQuestCounterId = "",
            ParentId = "",
            VisibilityConditions = [],
        };

    private static Reward NewReward(string id, RewardType type, double value) =>
        new()
        {
            Id = id,
            Type = type,
            Value = value,
            Unknown = false,
            GameMode = GameModes,
            AvailableInGameEditions = [],
            IsHidden = false,
            IsImportant = false,
        };
}

public record SafeGoal(string Counter, int Count);

/// <param name="Bars">Objectives with a target of 1 that still get a progress bar, and their counters.</param>
public record SafeInfo(List<string> Safes, Dictionary<string, SafeGoal> Quests, Dictionary<string, string> Bars);
