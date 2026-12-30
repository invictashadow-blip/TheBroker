using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace RedValuables;

public record SafeKeyData
{
    /// <summary>Key or keycard, and how much of the price raise it gets: 1 all of it, 0.25 a quarter, 2 twice as much.</summary>
    public Dictionary<string, double> Keys { get; set; } = [];
    /// <summary>Per map: keys the game always puts there for a quest. Those lying in the open stay.</summary>
    public Dictionary<string, List<string>> Placed { get; set; } = [];
    /// <summary>What a new one costs at least, for those with a price of their own: the Labs keycards.</summary>
    public Dictionary<string, double> Prices { get; set; } = [];
    /// <summary>Those rarer than the others: which part of them is left on top of the usual cut.</summary>
    public Dictionary<string, double> Rare { get; set; } = [];
}

/// <summary>Makes the keys that lead to contraband dearer on the flea market and rarer in raids.</summary>
[Injectable(InjectionType.Singleton)]
public class SafeKeys(ISptLogger<SafeKeys> logger, RagfairConfig ragfairConfig, TemplateTable templateTable)
{
    internal static SafeKeys? Instance { get; private set; }

    /// <summary>From this price on a key needs no raise.</summary>
    private const double Dear = 10_000_000;

    private readonly Lock _lock = new();
    private Dictionary<MongoId, double> _keys = [];
    private Dictionary<string, List<string>> _placed = [];
    private Dictionary<MongoId, double> _prices = [];
    private Dictionary<MongoId, double> _rare = [];
    private Dictionary<MongoId, double> _applied = [];
    private double _times = 1;
    private double _lowest;

    public void Setup(SafeKeyData data, ModConfig config)
    {
        _keys = data.Keys.ToDictionary(key => (MongoId)key.Key, key => key.Value);
        _placed = new(data.Placed, StringComparer.OrdinalIgnoreCase);
        _prices = data.Prices.ToDictionary(key => (MongoId)key.Key, key => key.Value);
        _rare = data.Rare.ToDictionary(key => (MongoId)key.Key, key => key.Value);
        Instance = this;
        SetPrices(config.SafeKeyPrice, config.SafeKeyLowest);
    }

    /// <summary>
    /// The server multiplies by this as the last step, whatever price it started from. So it also works on prices that
    /// another mod downloads. Only our own part is changed, as other mods can have put a number there too.
    /// </summary>
    public void SetPrices(double times, double lowest)
    {
        lock (_lock)
        {
            _times = times;
            _lowest = lowest;
            var wanted = _keys.ToDictionary(key => key.Key, key => Factor(key.Key, key.Value));
            if (wanted.All(key => _applied.GetValueOrDefault(key.Key, 1) == key.Value))
                return;

            // A new list, because the flea market can be reading the old one right now
            var all = new Dictionary<MongoId, double>(ragfairConfig.Dynamic.ItemPriceMultiplier ?? []);
            foreach (var (key, factor) in wanted)
                all[key] = all.GetValueOrDefault(key, 1) / _applied.GetValueOrDefault(key, 1) * factor;
            ragfairConfig.Dynamic.ItemPriceMultiplier = all;
            _applied = wanted;
            logger.Info($"[The Broker] {wanted.Count} keys to safes and valuable rooms cost {times:0.##} times as much on the flea market, and at least {lowest:N0} roubles");
        }
    }

    /// <summary>Before the flea market makes offers: other mods can have changed the usual prices since, and the lowest price depends on them.</summary>
    public void Refresh() => SetPrices(_times, _lowest);

    private double Factor(MongoId key, double share)
    {
        var factor = Math.Max(0.1, 1 + (_times - 1) * share);
        var usual = templateTable.Prices.GetValueOrDefault(key);
        if (usual > 0 && factor > 1)
        {
            // Keys that cost a fortune anyway keep their usual price: no raise goes past 15 million at the usual 3 times
            factor = Math.Clamp(Dear * (1 + (_times - 1) / 4) / usual, 1, factor);
        }

        // A price of its own counts at the usual 3 times. The setting moves it along, and 1 switches it off
        var own = _times > 1 ? _prices.GetValueOrDefault(key) * (_times - 1) / 2 : 0;
        return usual > 0 ? Math.Max(factor, Math.Max(_lowest, own) / usual) : factor;
    }

    /// <summary>Takes some of them out of containers and off the floor. Those placed for a quest stay.</summary>
    public void Thin(string map, List<SpawnpointTemplate> loot, double percent)
    {
        if (percent >= 100)
            return;
        var placed = _placed.GetValueOrDefault(map) ?? [];
        loot.RemoveAll(point =>
            !point.IsContainer && point.Items?.FirstOrDefault() is { } item && !placed.Contains(item.Template.ToString()) && Lost(item.Template, percent)
        );
        foreach (var point in loot.Where(point => point.IsContainer && point.Items?.Any(item => _keys.ContainsKey(item.Template)) == true))
            point.Items = point.Items!.Where(item => !Lost(item.Template, percent)).ToList();
    }

    /// <summary>The same for what a bot has on him.</summary>
    public void Thin(BotBaseInventory inventory, double percent)
    {
        if (percent < 100)
            inventory.Items?.RemoveAll(item => Lost(item.Template, percent));
    }

    private bool Lost(MongoId template, double percent) => _keys.ContainsKey(template) && Random.Shared.NextDouble() * 100 >= percent * _rare.GetValueOrDefault(template, 1);
}
