using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Helpers.Bot;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Enums.RaidSettings;
using SPTarkov.Server.Core.Services.InRaid;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils.Cloners;

namespace RedValuables;

/// <summary>
/// The Broker's old squad. They use the game's black geared raiders, which only appear on Icebreaker, Terminal and the
/// dark Labs, and get their own names and gear on every other map. They come when contraband lies on the map.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class Hunters(
    ISptLogger<Hunters> logger,
    ProfileHelper profileHelper,
    BotGeneratorHelper botGeneratorHelper,
    LocationTable locationTable,
    RedSpawner spawner,
    TemplateTable templateTable,
    ProfileActivityService profileActivityService,
    ICloner cloner
)
{
    private const string Role = "pmcBotBlackDiv";
    private const string RoleLowercase = "pmcbotblackdiv";
    private const string Raider = "pmcBot";
    private const double LeaderHealth = 1.75;
    /// <summary>A fifth less spread or damage, as far as the golden bonus goes.</summary>
    private const double BestBonus = 0.8;
    private const string RaiderTag = "6a461aed7391ab085a093760";
    private const string RaiderKey = "6a33c17933cff6b88c08902e";
    private const double KeycardShare = 0.25;
    private StoryHunters _data = new();
    private List<AdditionalHostilitySettings> _relations = [];
    private List<QuestCondition> _kills = [];
    private Mission _mission = new();
    private int _leaders;
    private int _followers;
    private int _carriers;

    /// <summary>What the story wants from the raid that is being made.</summary>
    private sealed record Mission
    {
        /// <summary>They come even without contraband on the map.</summary>
        public bool Certain { get; init; }
        /// <summary>They attack the player on sight.</summary>
        public bool Hostile { get; init; }
        /// <summary>They stay away until the player has done this objective.</summary>
        public string Bait { get; init; } = "";
        /// <summary>The leader is there with everyone he has left.</summary>
        public bool Leader { get; init; }
        /// <summary>One of them has this on him.</summary>
        public string Carry { get; init; } = "";
        /// <summary>They stay around this folder instead of looking for the player.</summary>
        public StoryPaper? Guards { get; init; }
        /// <summary>The player picked one difficulty for all bots, so it does not tell who leads the squad.</summary>
        public bool OneDifficulty { get; init; }
    }

    public static Hunters? Instance { get; private set; }

    public void Setup(StoryHunters data, List<MongoId> quests)
    {
        _data = data;
        _kills = quests
            .SelectMany(id => templateTable.Quests.GetValueOrDefault(id)?.Conditions.AvailableForFinish ?? [])
            .Where(condition => condition.Counter?.Conditions?.Any(part => part.ConditionType == "Kills" && part.SavageRole?.Contains(Role) == true) == true)
            .ToList();
        // The Lab is the one normal map that already says who these raiders fight
        _relations = locationTable
            .GetLocation("laboratory")
            .Base.BotLocationModifier.AdditionalHostilitySettings!.Where(setting => setting.BotRole == Role)
            .ToList();
        Instance = this;
        UpdateStory();
        new HunterWavePatch().Enable();
        new HunterGearPatch().Enable();
    }

    /// <summary>With the hunters turned off, raiders count for the story and carry the tags, so the chapter can still be finished.</summary>
    public void UpdateStory()
    {
        // Raiders do not come to Customs, so the bait brings Scavs instead
        var bait = templateTable.Quests.GetValueOrDefault(_data.BaitPart)?.Conditions.AvailableForFinish ?? [];
        foreach (var condition in _kills)
        foreach (var kill in condition.Counter!.Conditions!.Where(part => part.ConditionType == "Kills"))
            kill.SavageRole =
                spawner.Config.HuntersEnabled ? [Role]
                : bait.Contains(condition) ? [Role, Raider, "assault"]
                : [Role, Raider];
    }

    private Mission Plan(MongoId sessionId, string map)
    {
        if (profileHelper.GetPmcProfile(sessionId) is not { Quests: not null } pmc || !IsHuntingGround(map))
            return new Mission();
        bool Runs(string part) => pmc.GetQuestStatus(part) is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish;
        bool Owns(string item) => pmc.Inventory!.Items!.Any(owned => owned.Template == item);
        bool On(string place) => string.Equals(map, place, StringComparison.OrdinalIgnoreCase);
        var chosen = profileActivityService.GetProfileActivityRaidData(sessionId)?.RaidConfiguration?.WavesSettings?.BotDifficulty;
        var mission = new Mission { OneDifficulty = chosen is not (null or BotDifficulty.AsOnline) };

        if (Runs(_data.SquadPart) && On(_data.SquadMap))
            return mission with { Certain = true, Hostile = true, Leader = true, Carry = Owns(_data.OldTagId) ? "" : _data.OldTagId };
        if (Runs(_data.LastPart) && On(_data.SquadMap) && !Owns(_data.OldTagId))
            return mission with { Certain = true, Hostile = true, Carry = _data.OldTagId };
        if (Runs(_data.BaitPart) && On(_data.BaitMap))
            // They only hear of the piece once it is stashed. If it was in an earlier raid, they are there from the start
            return mission with
            {
                Certain = true,
                Hostile = true,
                Bait = TagCallPatch.Lacks(pmc, _data.BaitPart).Find(condition => condition.ConditionType == "LeaveItemAtLocation")?.Id ?? "",
                Carry = Owns(_data.DriveId) ? "" : _data.DriveId,
            };
        // The drive is gone, or the part was over before there was one. Nobody needs another while the first is being decoded
        if (
            (Runs(_data.DecodePart) || Runs(_data.GivePart))
            && !TagCallPatch.Heard(pmc, _data.GiveCall)
            && !Owns(_data.DriveId)
            && !Owns(_data.DecodedId)
            && pmc.Hideout?.Production?.Values.Any(craft => craft?.RecipeId == _data.RecipeId) != true
        )
            return mission with { Certain = true, Carry = _data.DriveId };
        // Three of them and their tags are what part 3 is about
        if (Runs(_data.KillQuest) && TagCallPatch.Lacks(pmc, _data.KillQuest).Count > 0)
            return mission with { Certain = true };
        if (Runs(_data.LedgerPart))
        {
            var lacks = TagCallPatch.Lacks(pmc, _data.LedgerPart);
            var unread = _data.Papers.Where(paper => lacks.Exists(condition => condition.Id == paper.Condition)).ToList();
            // The guards of the second room have the ledger
            if (unread.Find(paper => On(paper.Map)) is { } room)
                return mission with { Certain = true, Hostile = true, Guards = room, Carry = unread.Count == 1 && !Owns(_data.LedgerId) ? _data.LedgerId : "" };
            // Both rooms have been searched, but the one with the ledger got away
            if (lacks is [{ ConditionType: "HandoverItem" }])
                return mission with { Certain = true, Carry = _data.LedgerId };
        }

        // The story is over, but now and then he is back in The Lab. Like the others he only wants contraband
        if (On(_data.SquadMap) && TagCallPatch.IsFinished(sessionId) && Random.Shared.NextDouble() * 100 < spawner.Config.TalbotChance)
            return mission with { Leader = true };

        return mission;
    }

    /// <summary>The game asks for the leader of a squad with a difficulty of his own.</summary>
    private bool Leads(BotGenerationDetails details) =>
        _mission.OneDifficulty || string.Equals(details.BotDifficulty, "hard", StringComparison.OrdinalIgnoreCase);

    /// <summary>What this bot has to carry for the story, or nothing.</summary>
    public string Carries(BotGenerationDetails details)
    {
        if (_mission.Carry == "")
            return "";
        if (IsHunter(details))
            return Leads(details) ? _mission.Carry : "";
        // Without hunters there is no squad with a leader, so the first few raiders with room for it have it. The drive is needed on
        // Customs, where only Scavs stand in for them
        var stands = CarriesTag(details)
            || (_mission.Carry == _data.DriveId && !spawner.Config.HuntersEnabled
                && string.Equals(details.Role, "assault", StringComparison.OrdinalIgnoreCase) && IsHuntingGround(details.Location));
        return stands && _carriers < 3 ? _mission.Carry : "";
    }

    public void AddCarried(MongoId botId, BotBaseInventory inventory, string id)
    {
        if (AddItem(botId, inventory, id))
            Interlocked.Increment(ref _carriers);
    }

    public bool CarriesTag(BotGenerationDetails details) =>
        IsHunter(details)
        || (!spawner.Config.HuntersEnabled && string.Equals(details.Role, Raider, StringComparison.OrdinalIgnoreCase) && IsHuntingGround(details.Location));

    private bool IsHuntingGround(string? map) => _data.Maps.Contains(map ?? "", StringComparer.OrdinalIgnoreCase);

    /// <summary>Puts the folder of this map in its place, until the player has picked it up once. After that it is in his notes.</summary>
    private void AddPaper(MongoId sessionId, string map, LocationBase raid)
    {
        if (
            _data.Papers.Find(paper => string.Equals(paper.Map, map, StringComparison.OrdinalIgnoreCase)) is not { } paper
            || profileHelper.GetPmcProfile(sessionId) is not { Quests: not null } pmc
            || pmc.GetQuestStatus(_data.LedgerPart) != QuestStatusEnum.Started
            || pmc.CompletableItems?.ContainsKey(paper.Id) == true
        )
            return;

        var item = new Item { Id = new MongoId(), Template = paper.Id, Upd = new Upd { StackObjectsCount = 1 } };
        var point = new SpawnpointTemplate
        {
            Id = "the_broker_" + paper.Id,
            IsContainer = false,
            UseGravity = false,
            RandomRotation = false,
            Position = new() { X = (float)paper.Position[0], Y = (float)paper.Position[1], Z = (float)paper.Position[2] },
            Rotation = new() { X = 0, Y = (float)paper.Turn, Z = 0 },
            IsAlwaysSpawn = true,
            IsGroupPosition = false,
            GroupPositions = [],
            Root = item.Id,
            Items = [item.ToLootItem()],
        };
        raid.Loot = [.. raid.Loot ?? [], point];
        logger.Info($"[The Broker] {paper.Name} lies on {map}");
    }

    /// <summary>Adds the squad to a raid whose loot is ready, close to one of the pieces of contraband on the map.</summary>
    public void AddWave(MongoId sessionId, string map, LocationBase raid)
    {
        var config = spawner.Config;
        _mission = Plan(sessionId, map);
        _leaders = _followers = _carriers = 0;
        AddPaper(sessionId, map, raid);
        if (!config.HuntersEnabled || !IsHuntingGround(map))
            return;

        var ids = spawner.ItemIds.ToHashSet();
        var reds = (raid.Loot ?? []).Where(point => point.Items?.Any(item => ids.Contains(item.Template.ToString())) == true).ToList();
        // Empty: they start with the raid. Otherwise what the client waits for before it lets them come
        var wait = "";
        if (!config.HuntersAlways && !_mission.Certain)
        {
            var known = profileHelper.GetPmcProfile(sessionId)?.GetQuestStatus(_data.KillQuest)
                is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish or QuestStatusEnum.Success;
            if (!known)
                return;
            var early = Random.Shared.NextDouble() * 100 < config.HuntersChance;
            if (!early || reds.Count == 0)
                wait = early ? "boss" : "find";
        }

        var spots = raid
            .SpawnPointParams.Where(point =>
                !string.IsNullOrEmpty(point.BotZoneName)
                && !point.BotZoneName.Contains("Snip", StringComparison.OrdinalIgnoreCase)
                && !_data.AvoidZones.Contains(point.BotZoneName)
                // The game only starts a squad on boss places, and only on those meant for its side
                && point.Categories.Contains("Boss")
                && point.Sides.Any(side => side is "Savage" or "All")
            )
            .ToList();
        if (spots.Count == 0)
            return;

        // Two areas, so the squad still has a place to start when the player or somebody else is too close to the first
        var guards = _mission.Guards;
        Vector3? target = guards is not null ? new() { X = (float)guards.Position[0], Y = (float)guards.Position[1], Z = (float)guards.Position[2] }
            : reds.Count > 0 ? reds[Random.Shared.Next(reds.Count)].Position
            : null;
        var zones = (target is null ? spots.OrderBy(_ => Random.Shared.Next()) : spots.OrderBy(spot => Distance(spot.Position, target.Value)))
            .Select(spot => spot.BotZoneName)
            .Distinct()
            .Take(2);
        var zone = string.Join(",", zones);

        // For the bait the client looks at this objective of this part
        if (_mission.Bait != "")
            wait = $"bait,{_data.BaitPart},{_mission.Bait}";

        var places = "";
        if (wait != "" || guards is not null)
            places = string.Join(";", spots.GroupBy(spot => spot.BotZoneName).Select(group => FormattableString.Invariant($"{group.Key},{group.Average(spot => spot.Position.X):0},{group.Average(spot => spot.Position.Z):0}")));
        if (wait != "")
            wait = $"TheBroker:{wait}|{places}";

        // The client starts them away from the player and puts them in the room. The game blocks the places next to the room for as long
        // as the player is within up to 90 m of them
        if (guards is not null)
            wait = "TheBroker:guard|" + string.Join(";", guards.Guards.Select(spot => FormattableString.Invariant($"{spot[0]},{spot[1]},{spot[2]}"))) + "|" + places;

        // The last fight. The client puts out the lights and lets him speak over the speakers of The Lab
        if (_mission is { Leader: true, Certain: true })
            wait = "TheBroker:talbot|";

        raid.BossLocationSpawn.Add(
            new BossLocationSpawn
            {
                BossName = Role,
                BossChance = 100,
                BossDifficulty = "hard",
                BossEscortType = Role,
                BossEscortDifficulty = "normal",
                BossEscortAmount = Followers(map, config.HuntersMost),
                BossZone = zone,
                IsBossPlayer = false,
                IsRandomTimeSpawn = false,
                ShowOnTarkovMap = false,
                ShowOnTarkovMapPvE = false,
                Time = -1,
                Delay = 0,
                TriggerId = wait,
                TriggerName = "",
                ForceSpawn = false,
                IgnoreMaxBots = true,
                Supports = null!,
                SpawnMode = ["regular", "pve", "pvp-season"],
            }
        );
        AddRelations(raid);
        if (config.LogSpawns)
            logger.Info($"[The Broker] Hunters{(_mission.Leader ? " with Talbot" : "")} on {map}: {(wait == "" ? zone : wait)}");
    }

    /// <summary>How many come with the first one, the game picks one of the numbers.</summary>
    private string Followers(string map, int most) =>
        _data.SmallMaps.Contains(map, StringComparer.OrdinalIgnoreCase) ? "1"
        // Talbot and four of his men, they come one after the other
        : _mission is { Leader: true, Certain: true } ? "4"
        : most < 4 ? (Math.Max(most, 2) - 1).ToString()
        : _mission.Leader ? "3,3,4"
        : "2,2,3";

    private void AddRelations(LocationBase raid)
    {
        var settings = raid.BotLocationModifier.AdditionalHostilitySettings?.ToList() ?? [];
        // The Lab has an entry of its own, which would make them shoot at first sight
        settings.RemoveAll(setting => setting.BotRole == Role);
        foreach (var hunters in cloner.Clone(_relations)!)
        {
            if (_mission.Hostile || spawner.Config.HuntersOnlyContraband)
            {
                hunters.BearPlayerBehaviour = hunters.UsecPlayerBehaviour = _mission.Hostile ? "AlwaysEnemies" : "Neutral";
                hunters.SavagePlayerBehaviour = "Neutral";
            }

            settings.Add(hunters);
        }

        foreach (var pmc in settings.Where(setting => setting.BotRole is "pmcBEAR" or "pmcUSEC"))
        {
            pmc.AlwaysEnemies ??= [];
            if (!pmc.AlwaysEnemies.Contains(Role))
                pmc.AlwaysEnemies.Add(Role);
        }

        raid.BotLocationModifier.AdditionalHostilitySettings = settings;
    }

    private static double Distance(Vector3 a, Vector3 b)
    {
        // Height counts double, so a floor below is not taken for the same place
        var x = a.X - b.X;
        var y = (a.Y - b.Y) * 2;
        var z = a.Z - b.Z;
        return x * x + y * y + z * z;
    }

    public bool IsHunter(BotGenerationDetails details) =>
        string.Equals(details.Role, RoleLowercase, StringComparison.OrdinalIgnoreCase) && IsHuntingGround(details.Location);

    /// <summary>Changes this bot's own copy of the template, so the raiders on their vanilla maps stay as they are.</summary>
    public void Dress(BotType bot, BotGenerationDetails details)
    {
        bot.FirstNames = _data.Names;
        bot.LastNames = [];
        // The raiders carry a tag of their own in the pockets, next to the hunter's
        foreach (var pool in new[] { bot.BotInventory.Items.Pockets, bot.BotInventory.Items.TacticalVest, bot.BotInventory.Items.Backpack })
        {
            pool?.Remove(RaiderTag);
            // Only opens doors of the dark Lab. The hunters get better ones
            pool?.Remove(RaiderKey);
        }

        var equipment = bot.BotInventory.Equipment;
        foreach (var (slot, items) in _data.Gear)
        {
            var pool = equipment[slot];
            foreach (var tpl in pool.Keys.Where(tpl => !items.Contains(tpl.ToString())).ToList())
                pool.Remove(tpl);
            foreach (var tpl in items)
                pool.TryAdd(tpl, 1000);
        }

        // One of the two or three behind the leader is the heavy one
        var heavy = (_mission.OneDifficulty || !Leads(details)) && Interlocked.Increment(ref _followers) % 3 == 1;
        Clothe(bot, _data.Outfits[heavy ? 1 : 0]);
        if (spawner.Config.LogSpawns)
            logger.Info($"[The Broker] A hunter is getting ready{(heavy ? ", the heavy one" : "")}");
        bot.BotChances.EquipmentChances["FaceCover"] = 100;
        bot.BotChances.EquipmentModsChances["mod_nvg"] = 100;
        if (_mission.Leader && Leads(details) && (Interlocked.Increment(ref _leaders) == 1 || !_mission.OneDifficulty))
            DressLeader(bot);
    }

    /// <summary>Clothes that only the game's Terminal has, and their vest. The game paints them black on the client (HunterLook.cs).</summary>
    private static void Clothe(BotType bot, HunterOutfit outfit)
    {
        bot.BotAppearance.Body = new() { [outfit.Body] = 1 };
        bot.BotAppearance.Feet = new() { [outfit.Feet] = 1 };
        var inventory = bot.BotInventory;
        inventory.Equipment[EquipmentSlots.TacticalVest] = new() { [outfit.Vest] = 1 };
        // The list is shared with the other bots, so they get their own
        inventory.EquipmentBuilds = new(inventory.EquipmentBuilds ?? [])
        {
            [outfit.Vest] = [new BotItemBuild { Weight = 1, Items = StoryPart.Make(outfit.Build) }],
        };
    }

    /// <summary>Talbot: his own mask and goggles, the best armour and a rifle nobody else has, and harder to stop than the others.</summary>
    private void DressLeader(BotType bot)
    {
        bot.FirstNames = [_data.LeaderName];
        var inventory = bot.BotInventory;
        foreach (var (slot, tpl) in _data.LeaderGear)
        {
            inventory.Equipment[slot] = new() { [tpl] = 1 };
            bot.BotChances.EquipmentChances[slot.ToString()] = 100;
        }

        // Always the same parts and the best rounds. The lists are shared with the other bots, so he gets his own
        inventory.WeaponBuilds = new(inventory.WeaponBuilds ?? []);
        inventory.EquipmentBuilds = new(inventory.EquipmentBuilds ?? []);
        foreach (var build in _data.LeaderBuilds)
        {
            var builds = build[0].Tpl == _data.LeaderGun ? inventory.WeaponBuilds : inventory.EquipmentBuilds;
            builds[build[0].Tpl] = [new BotItemBuild { Weight = 1, Items = StoryPart.Make(build) }];
        }

        inventory.Ammo = new(inventory.Ammo) { [_data.LeaderCaliber] = new() { [_data.LeaderAmmo] = 1 } };
        // Glasses do not fit below his mask
        bot.BotChances.EquipmentChances["Eyewear"] = 0;
        // The health is shared by every hunter, so he gets his own
        bot.BotHealth = cloner.Clone(bot.BotHealth)!;
        foreach (var part in bot.BotHealth.BodyParts.SelectMany(body => new[] { body.Chest, body.Stomach, body.LeftArm, body.RightArm, body.LeftLeg, body.RightLeg }))
        {
            part.Min *= LeaderHealth;
            part.Max *= LeaderHealth;
        }
    }

    /// <summary>The game's recorded helmet builds hold the normal goggles, so they are swapped once the hunter is dressed.</summary>
    public void SwapGoggles(BotBaseInventory inventory)
    {
        var goggles = inventory.Items!.Any(item => item.Template == _data.LeaderMask) ? _data.LeaderGoggles : _data.GogglesId;
        foreach (var item in inventory.Items!.Where(item => item.Template == _data.GogglesBase))
            item.Template = goggles;
        // Without wear, and with the best bonus the game's workbench can give
        if (goggles == _data.LeaderGoggles)
            foreach (var worn in inventory.Items!.Where(item => item.Upd?.Repairable is not null && item.SlotId != "Holster"))
            {
                var state = worn.Upd!.Repairable!;
                state.Durability = state.MaxDurability;
                worn.Upd.Buff = new UpdBuff
                {
                    Rarity = "Rare",
                    BuffType = worn.Template == _data.LeaderGun ? RepairBuffType.WeaponSpread : RepairBuffType.DamageReduction,
                    Value = BestBonus,
                    ThresholdDurability = Math.Round((state.MaxDurability ?? 100) * 0.75),
                };
            }
    }

    public void AddTag(MongoId botId, BotBaseInventory inventory) => AddItem(botId, inventory, _data.TagId);

    /// <summary>What they open safes with: a key for this map, or a keycard for The Lab.</summary>
    public void AddKey(MongoId botId, BotBaseInventory inventory, string map)
    {
        if (Random.Shared.NextDouble() * 100 >= spawner.Config.HuntersKeys)
            return;
        var pool = Random.Shared.NextDouble() < KeycardShare ? _data.Keycards : _data.Keys.GetValueOrDefault(map.ToLowerInvariant());
        // Factory and Woods have next to no doors worth it, so there it is one for any other map
        pool ??= _data.Keys.Values.ElementAt(Random.Shared.Next(_data.Keys.Count));
        var left = Random.Shared.Next(pool.Values.Sum());
        AddItem(botId, inventory, pool.First(entry => (left -= entry.Value) < 0).Key);
    }

    public bool AddItem(MongoId botId, BotBaseInventory inventory, string id)
    {
        var tag = new Item { Id = new MongoId(), Template = id, Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true } };
        var result = botGeneratorHelper.AddItemWithChildrenToEquipmentSlot(
            botId,
            [EquipmentSlots.Pockets, EquipmentSlots.TacticalVest],
            tag.Id,
            tag.Template,
            [tag],
            inventory
        );
        if (result != ItemAddedResult.SUCCESS)
            logger.Warning($"[The Broker] No room for {id} on a hunter: {result}");
        return result == ItemAddedResult.SUCCESS;
    }

    internal void LogNote(string text) => logger.Info($"[The Broker] {text}");

    internal void LogFailure(Exception ex) => logger.Error($"[The Broker] The hunters or the call after them had a problem, the rest goes on: {ex}");
}

/// <summary>The loot is part of the raid by the time this runs, so it is known whether there is contraband.</summary>
public class HunterWavePatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.GenerateLocationAndLoot))
        ?? throw new InvalidOperationException("GenerateLocationAndLoot not found");

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, string name, bool generateLoot, LocationBase __result)
    {
        try
        {
            if (generateLoot)
                Hunters.Instance?.AddWave(sessionId, name, __result);
        }
        catch (Exception ex)
        {
            Hunters.Instance?.LogFailure(ex);
        }
    }
}

public class HunterGearPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(BotGenerator).GetMethod("GenerateBot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new InvalidOperationException("GenerateBot not found");

    [PatchPrefix]
    public static void Prefix(BotType botJsonTemplate, BotGenerationDetails botGenerationDetails)
    {
        try
        {
            if (botJsonTemplate is not null && Hunters.Instance?.IsHunter(botGenerationDetails) == true)
                Hunters.Instance.Dress(botJsonTemplate, botGenerationDetails);
        }
        catch (Exception ex)
        {
            Hunters.Instance?.LogFailure(ex);
        }
    }
}
