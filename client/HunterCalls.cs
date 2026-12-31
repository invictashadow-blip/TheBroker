using System.Globalization;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// The hunters are not always there from the start. The server then sends their squad along with a note on what it waits for, and it
/// is kept here: until a boss with contraband is on the map, or until the player finds a piece. They come once per raid at most.
/// </summary>
internal static class HunterCalls
{
    // What the server puts in front of the note. The rest is "map,boss" and the places they can start from
    private const string Mark = "TheBroker:";

    // Not next to the player, in metres
    private const float Away = 110;

    private static readonly HashSet<IntPtr> Checked = [];
    private static Menu _menu = null!;
    private static ManualLogSource _log = null!;
    private static BossLocationSpawn? _squad;
    private static List<(string Zone, Vector2 Place)> _zones = [];
    private static bool _forBoss;
    // The part of the story and its objective, while the squad waits for the player to stash the bait
    private static (string Part, string Objective)? _forBait;
    private static bool _asked;
    private static float _comeAt;
    private static float _nextLook;

    public static void Enable(Menu menu, ManualLogSource log)
    {
        _menu = menu;
        _log = log;
    }

    /// <summary>Where they stand guard in this raid instead of looking for the player, if they do.</summary>
    public static List<Vector3> Posts { get; private set; } = [];

    /// <summary>Where the player has stashed the bait in this raid. The hunters run there first.</summary>
    public static Vector3? Bait { get; set; }

    /// <summary>From then on they look for the player, even if none of them has reached the piece.</summary>
    public static float BaitUntil { get; set; }

    /// <summary>A new raid: nobody waits any more.</summary>
    public static void Clear()
    {
        TalbotEntrance.Clear();
        Bait = null;
        BaitUntil = 0;
        _forBait = null;
        _squad = null;
        _zones = [];
        Posts = [];
        _forBoss = _asked = false;
        _comeAt = _nextLook = 0;
        Checked.Clear();
    }

    /// <summary>Returns true if this squad has to wait, so the game must not start it now.</summary>
    public static bool Hold(BossLocationSpawn wave)
    {
        if (wave.TriggerId is not { } note || !note.StartsWith(Mark))
        {
            return false;
        }

        var parts = note[Mark.Length..].Split('|');
        if (parts[0] == "guard")
        {
            Posts = parts[1].Split(';').Select(spot => spot.Split(',')).Select(spot => new Vector3(Number(spot[0]), Number(spot[1]), Number(spot[2]))).ToList();
            _log.LogInfo($"The hunters guard {Posts[0].ToString()}");
            // They come as soon as the raid has started and it is known where the player is
            _zones = Zones(parts[2]);
            _squad = wave;
            return true;
        }

        if (parts[0] == "talbot")
        {
            // He is there from the start and makes himself heard
            wave.TriggerId = "";
            TalbotEntrance.Expect();
            return false;
        }

        _forBoss = parts[0] == "boss";
        if (parts[0].StartsWith("bait,"))
        {
            var bait = parts[0].Split(',');
            _forBait = (bait[1], bait[2]);
        }

        _zones = Zones(parts[1]);
        _squad = wave;
        _log.LogInfo($"The hunters wait: {(_forBait is not null ? "for the bait" : _forBoss ? "for a boss with contraband or a find" : "for a find")}, {_zones.Count} places to start from");
        return true;

        static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

        static List<(string, Vector2)> Zones(string text) =>
            text.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(zone => zone.Split(','))
                .Select(zone => (zone[0], new Vector2(Number(zone[1]), Number(zone[2]))))
                .ToList();
    }

    /// <summary>The player has found a piece. The first one of a raid decides.</summary>
    public static void Found()
    {
        if (_squad is null || _asked || _forBait is not null || Posts.Count > 0)
        {
            return;
        }

        _asked = true;
        var come = UnityEngine.Random.Range(0f, 100f) < _menu.HuntersFind.Value;
        _log.LogInfo($"The first find of this raid, the hunters come: {come}");
        if (come && _comeAt == 0)
        {
            // Word has to get around first, and nobody knows how long that takes
            _comeAt = Time.time + UnityEngine.Random.Range(30f, 240f);
        }
    }

    /// <summary>Whether any bot on the map carries contraband right now.</summary>
    public static bool OnBots(GameWorld world, bool onlyNew)
    {
        var players = world.AllAlivePlayersList;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player == null || !player.IsAI || (onlyNew && !Checked.Add(player.Pointer)))
            {
                continue;
            }

            if (StalkPatches.CarriesContraband(player))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Every frame, but there is only something to do every few seconds.</summary>
    public static void Tick()
    {
        TalbotEntrance.Tick();
        if (_squad is null || Time.time < _nextLook)
        {
            return;
        }

        _nextLook = Time.time + 3;
        try
        {
            var world = Singleton<GameWorld>.Instance;
            var player = world?.MainPlayer;
            if (player is null || !player.HealthController.IsAlive || Singleton<IBotGame>.Instance is not { Status: GameStatus.Started } game)
            {
                return;
            }

            if (_comeAt == 0 && Posts.Count > 0)
            {
                _comeAt = Time.time;
            }

            if (_comeAt == 0 && _forBait is { } bait && IsStashed(player, bait.Part, bait.Objective))
            {
                Bait = player.Position;
                BaitUntil = Time.time + 240;
                _comeAt = Time.time;
                _log.LogInfo($"The bait is stashed at {player.Position.ToString()}, the hunters come");
            }

            if (_comeAt == 0 && _forBoss && OnBots(world!, true))
            {
                _log.LogInfo("Somebody on this map carries contraband, the hunters come");
                _comeAt = Time.time;
            }

            if (_comeAt == 0 || Time.time < _comeAt)
            {
                return;
            }

            var squad = _squad;
            _squad = null;
            var here = new Vector2(player.Position.x, player.Position.z);
            var order = _zones.OrderBy(zone => Vector2.Distance(zone.Place, here)).ToList();
            var far = order.Where(zone => Vector2.Distance(zone.Place, here) > Away).Take(3).ToList();
            if (far.Count == 0)
            {
                far = order.AsEnumerable().Reverse().Take(2).ToList();
            }

            squad.BossZone = string.Join(",", far.Select(zone => zone.Zone));
            squad.TriggerId = "";
            squad.TriggerName = "";
            squad.Init();
            _log.LogInfo($"The hunters come now, from {squad.BossZone}, {(far.Count > 0 ? Vector2.Distance(far[0].Place, here) : 0):0} m away, {squad.EscortCount + 1} of them");
            game.BotsController.ActivateBotsByWave(squad);
        }
        catch (Exception ex)
        {
            _squad = null;
            Bait = null;
            _log.LogError($"The hunters could not come later in this raid: {ex}");
        }
    }

    /// <summary>Whether the game has ticked this objective.</summary>
    private static bool IsStashed(Player player, string part, string objective)
    {
        var quest = player.QuestController?.ConditionalBook?.GetConditional(part);
        var condition = quest?.GetCondition(new MongoID(objective));
        return condition is not null && quest!.IsConditionDone(condition);
    }
}
