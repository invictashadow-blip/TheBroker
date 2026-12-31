using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Bot;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;

namespace RedValuables;

/// <summary>
/// Adds red items to loot the server has already generated. Working on the finished loot instead of the loot tables
/// means it does not matter which other mod supplied those tables, and a configured chance is the real chance.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class RedSpawner(
    ISptLogger<RedSpawner> logger,
    ItemHelper itemHelper,
    InventoryHelper inventoryHelper,
    BotGeneratorHelper botGeneratorHelper
)
{
    internal static RedSpawner? Instance { get; private set; }

    private record Entry(RedItem Item, MongoId Tpl, int Width, int Height);

    /// <summary>Everything the F12 menu can change. Replaced as a whole, so a raid being generated never sees half a change.</summary>
    private record Rules(ModConfig Config, Dictionary<string, double> Multipliers, ILookup<MongoId, ContainerRule> Containers)
    {
        /// <summary>A rule made for this map wins over the general one, such as the easy safes on Factory.</summary>
        public ContainerRule? For(string map, MongoId tpl)
        {
            var all = Containers[tpl].ToList();
            return all.Find(rule => rule.Maps.Contains(map, StringComparer.OrdinalIgnoreCase)) ?? all.Find(rule => rule.Maps.Count == 0);
        }
    }

    /// <summary>Three safes on Streets whose keys (Housing office first and second floor, Apartment locked room) are nowhere to be had in the game.</summary>
    private static readonly HashSet<string> Sealed = ["container_City_SW_01_A_DesignStuff_00213", "container_City_SW_01_A_DesignStuff_00214", "container_City_SW_02_DesignStuff_00278"];

    private volatile Rules _rules = new(new ModConfig(), [], Array.Empty<ContainerRule>().ToLookup(rule => (MongoId)rule.Tpl));
    private List<Entry> _items = [];
    private Dictionary<string, List<Room>> _rooms = [];
    private HashSet<string> _bosses = [];

    public ModConfig Config => _rules.Config;
    public List<string> ItemIds { get; private set; } = [];

    public void Setup(ModConfig config, List<RedItem> items, Dictionary<string, List<Room>> rooms)
    {
        SetRules(config);
        ItemIds = items.Select(item => item.Id).ToList();
        _items = items
            .Where(item => item.Weight > 0)
            .Select(item =>
            {
                var props = itemHelper.GetItem(item.Id).Value!.Properties!;
                return new Entry(item, item.Id, props.Width, props.Height);
            })
            .ToList();
        _rooms = new(rooms, StringComparer.OrdinalIgnoreCase);
        _bosses = new(config.Bosses, StringComparer.OrdinalIgnoreCase);
        Instance = this;
    }

    /// <summary>Takes over the settings from the F12 menu. They apply from the next raid that is generated.</summary>
    public void Apply(MenuSettings menu)
    {
        var old = _rules.Config;
        SetRules(
            old with
            {
                SpawnsEnabled = menu.SpawnsEnabled,
                AlwaysSpawn = menu.AlwaysSpawn,
                LogSpawns = menu.LogSpawns,
                MaxPerRaid = menu.MaxPerRaid,
                BadLuckProtection = menu.BadLuckProtection,
                MarkedRoomChance = menu.MarkedRoomChance,
                HighValueRoomChance = menu.HighValueRoomChance,
                BossChance = menu.BossChance,
                HuntersEnabled = menu.HuntersEnabled,
                HuntersContraband = menu.HuntersContraband,
                HuntersKeys = menu.HuntersKeys,
                SafeKeyPrice = menu.SafeKeyPrice,
                SafeKeyLowest = menu.SafeKeyLowest,
                SafeKeysFound = menu.SafeKeysFound,
                HuntersChance = menu.HuntersChance,
                TalbotChance = menu.TalbotChance,
                HuntersMost = menu.HuntersMost,
                HuntersAlways = menu.HuntersAlways,
                HuntersOnlyContraband = menu.HuntersOnlyContraband,
                Containers = old
                    .Containers.Select(rule => rule with { Chance = menu.Containers.GetValueOrDefault(rule.Name, rule.Chance) })
                    .ToList(),
                MapMultipliers = new(menu.MapMultipliers),
            }
        );
        SafeKeys.Instance?.SetPrices(menu.SafeKeyPrice, menu.SafeKeyLowest);
        logger.Info(
            $"[The Broker] F12 settings received, spawns {(menu.SpawnsEnabled ? "on" : "off")}{(menu.AlwaysSpawn ? ", ALWAYS SPAWN test mode on" : "")}"
        );
    }

    private bool IsExcluded(string? map)
    {
        return _rules.Config.ExcludedMaps.Contains(map ?? "", StringComparer.OrdinalIgnoreCase);
    }

    private void SetRules(ModConfig config)
    {
        _rules = new Rules(
            config,
            new(config.MapMultipliers, StringComparer.OrdinalIgnoreCase),
            config.Containers.ToLookup(rule => (MongoId)rule.Tpl)
        );
    }

    /// <summary>What the bad luck protection multiplies all chances with in this raid. 1 is normal.</summary>
    public double Luck { get => Volatile.Read(ref _luck); set => Volatile.Write(ref _luck, value); }
    private double _luck = 1;

    /// <summary>Whether opening this kind of safe is a real try. The easy ones on Factory have a rule with a lower chance and are not.</summary>
    public bool Counts(string map, string tpl)
    {
        var rules = _rules;
        return CanHold(rules, map)
            && rules.For(map, tpl) is { Chance: > 0 } rule
            && rules.Containers[tpl].All(other => other.Maps.Count > 0 || other.Chance <= rule.Chance);
    }

    public bool CountsBoss(string map, string role) => CanHold(_rules, map) && _rules.Config.BossChance > 0 && _bosses.Contains(role);

    private bool CanHold(Rules rules, string map) =>
        rules.Config.SpawnsEnabled && !IsExcluded(map) && rules.Multipliers.GetValueOrDefault(map, 1) > 0;

    /// <summary>How many pieces lie on this map. Bots are made in reserve, so what they carry says nothing; the client looks at the real ones.</summary>
    public int InRaid => Volatile.Read(ref _inRaid);
    private int _inRaid;

    public void AddToMap(string map, List<SpawnpointTemplate> loot)
    {
        Volatile.Write(ref _inRaid, 0);
        var rules = _rules;
        var config = rules.Config;
        if (!config.SpawnsEnabled || IsExcluded(map))
        {
            return;
        }

        var multiplier = rules.Multipliers.GetValueOrDefault(map, 1) * Luck;
        List<Func<bool>> hits = [];

        foreach (var point in loot.Where(point => point.IsContainer && !Sealed.Contains(point.Id ?? "")))
        {
            var tpl = point.Items.FirstOrDefault()?.Template;
            if (
                tpl is not null
                && rules.For(map, tpl.Value) is { } rule
                && (config.AlwaysSpawn || Roll(rule.Chance * multiplier))
            )
            {
                hits.Add(() => AddToContainer(map, rule, point));
            }
        }

        foreach (var room in _rooms.GetValueOrDefault(map, []))
        {
            if (config.AlwaysSpawn || Roll((room.Marked ? config.MarkedRoomChance : config.HighValueRoomChance) * room.Share * multiplier))
            {
                hits.Add(() => AddToRoom(map, room, loot));
            }
        }

        // Shuffled so that the cap does not favour containers over rooms
        var order = hits.ToArray();
        Random.Shared.Shuffle(order);
        var placed = 0;
        foreach (var place in order)
        {
            if (!config.AlwaysSpawn && placed >= config.MaxPerRaid)
            {
                break;
            }

            if (place())
            {
                Interlocked.Increment(ref _inRaid);
                placed++;
            }
        }
    }

    /// <param name="hunterChance">Set for a hunter, who has their own chance on every map</param>
    public void AddToBot(MongoId botId, BotGenerationDetails details, BotBaseInventory inventory, double? hunterChance = null)
    {
        var rules = _rules;
        var config = rules.Config;
        if (!config.SpawnsEnabled || IsExcluded(details.Location) || (hunterChance is null && !_bosses.Contains(details.RoleLowercase)))
        {
            return;
        }

        var map = details.Location ?? "";
        if (!config.AlwaysSpawn && !Roll(hunterChance ?? config.BossChance * rules.Multipliers.GetValueOrDefault(map, 1) * Luck))
        {
            return;
        }

        // Few bosses carry a backpack, so keep trying other items until one fits
        var pool = _items.ToList();
        while (Pick(pool) is { } entry)
        {
            pool.Remove(entry);
            var item = NewItem(entry);
            var result = botGeneratorHelper.AddItemWithChildrenToEquipmentSlot(
                botId,
                [EquipmentSlots.Backpack, EquipmentSlots.TacticalVest, EquipmentSlots.Pockets],
                item.Id,
                item.Template,
                [item],
                inventory
            );
            if (result == ItemAddedResult.SUCCESS)
            {
                Log(entry, map, details.RoleLowercase);
                return;
            }
        }

        SwapOnBot(map, details.RoleLowercase, inventory.Items!);
    }

    /// <summary>For a boss with no free space, such as Reshala with full pockets: a red takes the place of the cheapest item it fits over.</summary>
    private void SwapOnBot(string map, string role, List<Item> items)
    {
        string[] slots = [nameof(EquipmentSlots.Backpack), nameof(EquipmentSlots.TacticalVest), nameof(EquipmentSlots.Pockets)];
        var holders = items.Where(item => slots.Contains(item.SlotId)).Select(item => item.Id.ToString()).ToHashSet();
        var targets = items
            .Where(item =>
                item.ParentId is not null
                && holders.Contains(item.ParentId)
                && item.Location?.Value is ItemLocation
                && CanReplace(item.Template)
                && !itemHelper.IsOfBaseclass(item.Template, BaseClasses.MAGAZINE)
            )
            .OrderBy(item => itemHelper.GetItemPrice(item.Template) ?? 0)
            .Select(item => (Item: item, Size: inventoryHelper.GetItemSize(item.Template, item.Id, items)))
            .ToList();

        // Both sizes are taken unrotated, so the red can keep the rotation of the item it replaces
        bool Fits(Entry entry, (int Width, int Height) size) => entry.Width <= size.Width && entry.Height <= size.Height;
        var chosen = Pick(_items.Where(entry => targets.Any(target => Fits(entry, target.Size))).ToList());
        if (chosen is null)
        {
            return;
        }

        var old = targets.First(target => Fits(chosen, target.Size)).Item;
        var red = NewItem(chosen);
        red.ParentId = old.ParentId;
        red.SlotId = old.SlotId;
        red.Location = old.Location;
        RemoveWithChildren(items, old.Id);
        items.Add(red);
        Log(chosen, map, role);
    }

    public bool IsBoss(BotGenerationDetails details) => _bosses.Contains(details.RoleLowercase);

    private static void RemoveWithChildren(List<Item> items, string id)
    {
        foreach (var child in items.Where(item => item.ParentId == id).ToList())
        {
            RemoveWithChildren(items, child.Id);
        }

        items.RemoveAll(item => item.Id == id);
    }

    private bool AddToContainer(string map, ContainerRule rule, SpawnpointTemplate point)
    {
        var items = point.Items.ToList();
        var root = items[0];
        var size = itemHelper.GetContainerMapping(root.Template);
        var rows = size.GetLength(0);
        var columns = size.GetLength(1);
        var entry = Pick(
            _items.Where(e => (e.Width <= columns && e.Height <= rows) || (e.Height <= columns && e.Width <= rows)).ToList()
        );
        if (entry is null)
        {
            return false;
        }

        // When the container is too full, take out its cheapest contents first. Keys and quest items always stay
        while (true)
        {
            var slot = BuildMap(root, items).FindSlotForItem(entry.Width, entry.Height);
            if (slot.Success == true)
            {
                var item = NewItem(entry);
                item.ParentId = root.Id;
                item.SlotId = "main";
                item.Location = new ItemLocationOrIndex(
                    new ItemLocation
                    {
                        X = slot.X,
                        Y = slot.Y,
                        R = slot.Rotation == true ? ItemRotation.Vertical : ItemRotation.Horizontal,
                    }
                );
                items.Add(item.ToLootItem());
                point.Items = items;
                Log(entry, map, rule.Name);
                return true;
            }

            var evict = items
                .Where(item => item.ParentId == root.Id && CanReplace(item.Template))
                .MinBy(item => itemHelper.GetItemPrice(item.Template) ?? 0);
            if (evict is null)
            {
                return false;
            }

            RemoveWithChildren(items, evict.Id);
        }
    }

    private bool AddToRoom(string map, Room room, List<SpawnpointTemplate> loot)
    {
        // The red item takes the place of the cheapest loose item lying in the room this raid
        var target = loot.Where(point => !point.IsContainer && IsInside(room, point.Position))
            .Select(point => (Point: point, Root: point.Items.FirstOrDefault()))
            .Where(candidate => candidate.Root is not null && CanReplace(candidate.Root.Template))
            .OrderBy(candidate => itemHelper.GetItemPrice(candidate.Root!.Template) ?? 0)
            .Select(candidate => candidate.Point)
            .FirstOrDefault();
        var entry = Pick(_items);
        if (entry is null)
        {
            return false;
        }

        if (target is null)
        {
            if (room.Spots.Count == 0)
            {
                return false;
            }

            var spot = room.Spots[Random.Shared.Next(room.Spots.Count)];
            target = new SpawnpointTemplate
            {
                Id = $"TheBroker_{new MongoId()}",
                IsContainer = false,
                UseGravity = true,
                RandomRotation = false,
                Position = new Vector3(spot.X, spot.Y, spot.Z),
                Rotation = new Vector3(spot.Rotation[0], spot.Rotation[1], spot.Rotation[2]),
                IsAlwaysSpawn = false,
                IsGroupPosition = false,
                GroupPositions = [],
                Items = [],
            };
            loot.Add(target);
        }

        var item = NewItem(entry);
        target.Items = [item.ToLootItem()];
        target.Root = item.Id;
        Log(entry, map, room.Name);
        return true;
    }

    private int[,] BuildMap(SptLootItem root, List<SptLootItem> items)
    {
        var map = itemHelper.GetContainerMapping(root.Template);
        foreach (var item in items.Where(item => item.ParentId == root.Id))
        {
            if (item.Location?.Value is not ItemLocation location)
            {
                continue;
            }

            var (width, height) = inventoryHelper.GetItemSize(item.Template, item.Id, items);
            map.TryFillContainerMapWithItem(
                location.X ?? 0,
                location.Y ?? 0,
                width,
                height,
                location.R as ItemRotation? == ItemRotation.Vertical,
                out _
            );
        }

        return map;
    }

    private bool CanReplace(MongoId tpl)
    {
        var item = itemHelper.GetItem(tpl).Value;
        return item?.Properties is { QuestItem: false }
            && !itemHelper.IsOfBaseclass(tpl, BaseClasses.KEY)
            && _items.All(entry => entry.Tpl != tpl);
    }

    private static void RemoveWithChildren(List<SptLootItem> items, string id)
    {
        foreach (var child in items.Where(item => item.ParentId == id).ToList())
        {
            RemoveWithChildren(items, child.Id);
        }

        items.RemoveAll(item => item.Id == id);
    }

    private static bool IsInside(Room room, Vector3 position)
    {
        if (room.Boxes.Count > 0)
        {
            return room.Boxes.Any(box => IsInside(box, position));
        }

        // Height counts double, so the floor above or below is not taken for the same room
        var x = position.X - room.X;
        var y = (position.Y - room.Y) * 2;
        var z = position.Z - room.Z;
        return x * x + y * y + z * z <= room.Radius * room.Radius;
    }

    private static bool IsInside(RoomBox box, Vector3 position)
    {
        var turn = System.Numerics.Quaternion.Normalize(new(box.Turn[0], box.Turn[1], box.Turn[2], box.Turn[3]));
        var offset = new System.Numerics.Vector3((float)position.X - box.X, (float)position.Y - box.Y, (float)position.Z - box.Z);
        var local = System.Numerics.Vector3.Abs(System.Numerics.Vector3.Transform(offset, System.Numerics.Quaternion.Conjugate(turn)));
        return local.X <= box.Width / 2 && local.Y <= box.Height / 2 && local.Z <= box.Length / 2;
    }

    private static Item NewItem(Entry entry)
    {
        return new Item
        {
            Id = new MongoId(),
            Template = entry.Tpl,
            Upd = new Upd { StackObjectsCount = 1 },
        };
    }

    private Entry? Pick(List<Entry> pool)
    {
        // Test mode shows every item equally often, so the rarest ones can be checked too
        if (_rules.Config.AlwaysSpawn)
        {
            return pool.Count == 0 ? null : pool[Random.Shared.Next(pool.Count)];
        }

        var roll = Random.Shared.NextDouble() * pool.Sum(entry => entry.Item.Weight);
        foreach (var entry in pool)
        {
            roll -= entry.Item.Weight;
            if (roll < 0)
            {
                return entry;
            }
        }

        return pool.LastOrDefault();
    }

    private static bool Roll(double percent)
    {
        return Random.Shared.NextDouble() * 100 < percent;
    }

    private void Log(Entry entry, string map, string place)
    {
        if (_rules.Config.LogSpawns)
        {
            logger.Info($"[The Broker] {entry.Item.Name} on {map}: {place}");
        }
    }

    internal void LogFailure(Exception ex)
    {
        logger.Error($"[The Broker] could not add red items, the raid keeps its normal loot: {ex}");
    }
}
