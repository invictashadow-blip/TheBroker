using System.Collections.Concurrent;
using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.InRaid;
using SPTarkov.Server.Core.Utils;

namespace RedValuables;

/// <summary>What the client plugin tells during a raid: a safe was opened, or a piece was found.</summary>
public record LuckNews : IRequestData
{
    /// <summary>The kind of safe that was opened. Empty when it is about a find.</summary>
    public string Safe { get; set; } = "";
    public bool Found { get; set; }
}

/// <summary>
/// Bad luck protection. Counts the raids in a row in which a player looked for contraband and found none, and raises all chances
/// after the first few. A find sets them back to normal. The count goes on while the setting is off, so switching it on helps at once.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class Luck(ISptLogger<Luck> logger, ProfileHelper profiles, RedSpawner spawner)
{
    /// <summary>So many raids without a find are normal.</summary>
    private const int Patience = 5;
    private const double Step = 0.25;
    private const double Most = 3;

    /// <summary>Where the count is kept in the profile. Never change it.</summary>
    private static readonly MongoId Key = "ff4a847383e53c8f6edc5657";

    /// <summary>One raid of one player. Moving on to the next map is still the same raid.</summary>
    private sealed class Raid
    {
        public string Map = "";
        public bool Tried;
        public bool Found;
        public bool Moving;
    }

    private readonly ConcurrentDictionary<MongoId, Raid> _raids = [];

    internal static Luck? Instance { get; private set; }

    public void Setup()
    {
        Instance = this;
        new LuckLootPatch().Enable();
        new LuckStartPatch().Enable();
        new LuckEndPatch().Enable();
    }

    public static double Factor(int dry) => Math.Clamp(1 + (dry - Patience) * Step, 1, Most);

    public int Dry(MongoId sessionId) =>
        profiles.GetPmcProfile(sessionId)?.Variables?.TryGetValue(Key, out var dry) == true ? Convert.ToInt32(dry) : 0;

    /// <summary>Before the loot of a raid is made. The bots of that raid get the same chances.</summary>
    public void Prepare(MongoId sessionId) => spawner.Luck = spawner.Config.BadLuckProtection ? Factor(Dry(sessionId)) : 1;

    public void Start(MongoId sessionId, string map)
    {
        var raid = _raids.GetOrAdd(sessionId, _ => new Raid());
        lock (raid)
        {
            if (!raid.Moving)
            {
                raid.Tried = raid.Found = false;
            }

            raid.Moving = false;
            raid.Map = map;
        }
    }

    public void Hear(MongoId sessionId, LuckNews news)
    {
        if (!_raids.TryGetValue(sessionId, out var raid))
        {
            return;
        }

        lock (raid)
        {
            raid.Found |= news.Found;
            raid.Tried |= news.Safe != "" && spawner.Counts(raid.Map, news.Safe);
        }
    }

    public void End(MongoId sessionId, EndLocalRaidRequestData request)
    {
        if (!_raids.TryGetValue(sessionId, out var raid))
        {
            return;
        }

        int before, after;
        lock (raid)
        {
            raid.Tried |= request.Results?.Profile?.Stats?.Eft?.Victims?.Any(victim => spawner.CountsBoss(raid.Map, victim.Role ?? "")) == true;
            if (request.Results?.Result == ExitStatus.TRANSIT)
            {
                raid.Moving = true;
                return;
            }

            _raids.TryRemove(sessionId, out _);
            if ((!raid.Tried && !raid.Found) || profiles.GetPmcProfile(sessionId) is not { } pmc)
            {
                return;
            }

            before = Dry(sessionId);
            after = raid.Found ? 0 : before + 1;
            (pmc.Variables ??= [])[Key] = after;
        }

        if (spawner.Config.BadLuckProtection)
        {
            logger.Info(
                after == 0
                    ? $"[The Broker] Bad luck protection: contraband found after {before} raids without, chances are back to normal"
                    : $"[The Broker] Bad luck protection: {after} raids in a row without contraband, chances in the next one x{Factor(after):0.##}"
            );
        }
    }

    internal void LogFailure(Exception ex) => logger.Error($"[The Broker] Bad luck protection had a problem, the raid goes on without it: {ex}");
}

[Injectable]
public class LuckRoute(JsonUtil jsonUtil, HttpResponseUtil httpResponseUtil, Luck luck)
    : StaticRouter(
        jsonUtil,
        [
            new RouteAction<LuckNews>(
                "/redvaluables/luck",
                (url, news, sessionId, output, cancellationToken) =>
                {
                    luck.Hear(sessionId, news);
                    return new ValueTask<string>(httpResponseUtil.NoBody(true));
                }
            ),
        ]
    ) { }

public class LuckLootPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.GenerateLocationAndLoot))
        ?? throw new InvalidOperationException("GenerateLocationAndLoot not found");

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, bool generateLoot)
    {
        try
        {
            if (generateLoot)
                Luck.Instance?.Prepare(sessionId);
        }
        catch (Exception ex)
        {
            Luck.Instance?.LogFailure(ex);
        }
    }
}

public class LuckStartPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.StartLocalRaidAsync))
        ?? throw new InvalidOperationException("StartLocalRaidAsync not found");

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, StartLocalRaidRequestData request)
    {
        try
        {
            Luck.Instance?.Start(sessionId, request.Location ?? "");
        }
        catch (Exception ex)
        {
            Luck.Instance?.LogFailure(ex);
        }
    }
}

public class LuckEndPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.EndLocalRaidAsync))
        ?? throw new InvalidOperationException("EndLocalRaidAsync not found");

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, EndLocalRaidRequestData request)
    {
        try
        {
            Luck.Instance?.End(sessionId, request);
        }
        catch (Exception ex)
        {
            Luck.Instance?.LogFailure(ex);
        }
    }
}
