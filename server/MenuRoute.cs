using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace RedValuables;

/// <summary>What the client plugin sends when the game starts and whenever a setting changes in the F12 menu. The answer is the list of red item ids.</summary>
public record MenuSettings : IRequestData
{
    public bool SpawnsEnabled { get; set; } = true;
    public bool AlwaysSpawn { get; set; }
    public bool LogSpawns { get; set; }
    public int MaxPerRaid { get; set; }
    public bool BadLuckProtection { get; set; }
    public double MarkedRoomChance { get; set; }
    public double HighValueRoomChance { get; set; }
    public double BossChance { get; set; }
    public bool HuntersEnabled { get; set; } = true;
    public double HuntersContraband { get; set; } = 3;
    public double HuntersKeys { get; set; } = 50;
    public double SafeKeyPrice { get; set; } = 3;
    public double SafeKeyLowest { get; set; } = 300000;
    public double SafeKeysFound { get; set; } = 50;
    public double HuntersChance { get; set; } = 20;
    public double TalbotChance { get; set; } = 20;
    public int HuntersMost { get; set; } = 4;
    public bool HuntersAlways { get; set; }
    public bool HuntersOnlyContraband { get; set; } = true;
    /// <summary>Chance per container, by its Name in config.json.</summary>
    public Dictionary<string, double> Containers { get; set; } = [];
    public Dictionary<string, double> MapMultipliers { get; set; } = [];
}

[Injectable]
public class MenuRoute(JsonUtil jsonUtil, HttpResponseUtil httpResponseUtil, RedSpawner spawner)
    : StaticRouter(
        jsonUtil,
        [
            new RouteAction<MenuSettings>(
                "/redvaluables/settings",
                (url, settings, sessionId, output, cancellationToken) =>
                {
                    spawner.Apply(settings);
                    Hunters.Instance?.UpdateStory();
                    return new ValueTask<string>(httpResponseUtil.NoBody(spawner.ItemIds));
                }
            ),
            // Talbot's goggles: did this raid get any contraband
            new RouteAction<EmptyRequestData>(
                "/redvaluables/signal",
                (url, info, sessionId, output, cancellationToken) => new ValueTask<string>(httpResponseUtil.NoBody(spawner.InRaid))
            ),
            // Whether the picture of the chapter is unlocked as a main menu background, and chosen
            new RouteAction<EmptyRequestData>(
                "/redvaluables/finished",
                (url, info, sessionId, output, cancellationToken) => new ValueTask<string>(httpResponseUtil.NoBody(BackgroundPatch.State(sessionId)))
            ),
            // Which containers are safes, and which quest counters go up when one is looted
            new RouteAction<EmptyRequestData>(
                "/redvaluables/safes",
                (url, info, sessionId, output, cancellationToken) =>
                    new ValueTask<string>(httpResponseUtil.NoBody(Broker.Instance?.Safes ?? new SafeInfo([], [], [])))
            ),
        ]
    ) { }
