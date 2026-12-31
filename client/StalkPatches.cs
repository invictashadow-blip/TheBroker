using BepInEx.Logging;
using CommonAssets.Scripts.Game;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace RedValuables.Client;

/// <summary>
/// What the hunters do between fights. The game would let them patrol or stand around near their start, so as long as nobody fights
/// them their own thinking is switched off: the leader walks towards the player and the others walk with him. They only become
/// enemies once the player carries contraband, and even then not from afar: they come close, call out and wait a few seconds before
/// they attack. As soon as they have an enemy or are shot at, the game's own fighting takes over
/// again until it has been quiet for a while. Somebody without contraband is swept for half a minute, then they leave the raid.
/// </summary>
internal static class StalkPatches
{
    // How close they come to somebody without contraband, in metres
    private const float WatchDistance = 20;
    // How far a voice carries. The game drops a line that is further away than the 70 it is played with
    private const float HearDistance = 60;
    // So close they come to somebody with contraband before they call out, and closer than the second one also without seeing them
    private const float CallDistance = 30;
    private const float FeelDistance = 8;
    // Black Division sees 140 metres far and hardly ever misses. The hunters see and aim a bit worse than that
    private const float Sight = 0.65f;
    private const float Spread = 1.35f;
    private const float AimTime = 1.4f;
    // Closer than this they stop running after somebody with contraband, so they are not heard and can shoot
    // For the timer at the bait: metres per second on the run, and how much longer they try to get there
    private const float RunSpeed = 4.5f;
    private const float HoldTime = 60;
    private const float RunDistance = 60;
    // How long they sweep the player, and how often they say so, in seconds
    private const float SweepTime = 30;
    private const float SweepLines = 9;

    private sealed class Hunter(BotOwner bot)
    {
        public readonly BotOwner Bot = bot;
        public float NextPath;
        public float NextReport;
        public bool Walks;
        public bool Runs;
        public float NextRun;
        // Lets the one in front of him get ahead
        public bool DropsBack;
        // Our way to move him, instead of the game's
        public bool Led;
        public float CalmSince = Time.time;
        public readonly float Joined = Time.time;
        public Vector3 LastSpot = bot.Position;
        public float LastMoved = Time.time;
        public float LeaveAlone;
        public int NoWay;
        public int Placed;
        // How many posts after his own he was put at
        public int Swap;
        public float NextPlacing;
        public float NextTurn;
        public Vector3 Watches;
        // Talbot, who leads the last of them in The Lab
        public readonly bool Talbot = bot.Profile.Nickname == "Talbot";
        // The last fight: his turn has come, and where he keeps out of sight until then
        public bool Sent;
        public Vector3? Hide;
        public float NextHide;
    }

    private static readonly List<Hunter> Squad = [];
    // Lines that are being said or were said lately
    private static readonly List<AudioClip> Clips = [];
    private static BetterSource? _voice;
    private static AudioClip? _saying;
    private static float _checkVoice;
    private static Vector3 _voiceAt;
    private static AudioSource? _ownSpeaker;
    // The recordings leave room at the top, and out in the wind they need it
    private const float Loudness = 1.5f;
    private static Menu _menu = null!;
    private static ManualLogSource _log = null!;
    private static string _folder = "";
    private static float _nextTick;
    private static float _nextLook;
    private static float _nextSearchLine;
    private static float _nextFoundLine;
    private static bool _spotted;
    // When the warning is over and they attack. 0: nobody has called out yet
    private static float _attackAt;
    private static bool _attacks;
    private static float _nextTalbotLine;
    // When the timer for the stashed piece ends. 0: not started, -1: over
    private static float _protectUntil;
    private static bool _met;
    private static int _taunt;
    private static int _most;
    private static bool _alone;
    private static bool _carries;
    private static bool _failed;
    private static float _swept;
    private static float _nextSweepLine;
    private static int _sweepLines;
    // Set once they have found nothing on the player: the ways out, the nearest first
    private static List<Vector3>? _exits;
    private static float _leftAt;
    // The last fight: when the next one may go, and when one of them last had the player
    private const float Breather = 7;
    private static float _nextTurn;
    private static float _sendAt;
    private static float _lastFight;

    public static void Enable(string folder, Menu menu, ManualLogSource log)
    {
        _folder = Path.Combine(folder, "voice");
        _menu = menu;
        _log = log;
        HunterCalls.Enable(menu, log);
        HunterLook.Enable(log);
        Cost.Enable(log);
        TalbotEntrance.Enable(_folder, menu, log);
        var harmony = new Harmony("com.invicta.thebroker.stalk");
        harmony.Patch(
            AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted)),
            postfix: new HarmonyMethod(typeof(StalkPatches), nameof(RaidStarted))
        );
        harmony.Patch(
            // Not Activate: that one is inlined into BotOwner.Activate, so a patch on it never runs
            AccessTools.Method(typeof(BotNightVisionData), nameof(BotNightVisionData.CheckWhatIWant)),
            prefix: new HarmonyMethod(typeof(StalkPatches), nameof(KeepGoggles))
        );
    }

    /// <summary>By day the game lets bots put their goggles away, into a place nobody can search. The hunters keep them on.</summary>
    private static void KeepGoggles(BotNightVisionData __instance)
    {
        try
        {
            if (!__instance._stopTryingMove && __instance._owner is { } bot && bot.IsRole(WildSpawnType.pmcBotBlackDiv))
            {
                __instance._stopTryingMove = true;
                _log.LogInfo($"A hunter keeps the goggles on, put away before: {__instance._nightVisionAtPocket}");
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    /// <summary>Whether a hunter is alive on the map.</summary>
    internal static bool Hunting => Squad.Exists(hunter => hunter.Bot != null && !hunter.Bot.IsDead);

    private static void RaidStarted()
    {
        Squad.Clear();
        Cost.RaidStarted();
        _attackAt = 0;
        _attacks = false;
        _spotted = _carries = _failed = _met = _alone = false;
        _taunt = _most = _sweepLines = 0;
        _swept = _nextSweepLine = 0;
        _protectUntil = 0;
        BaitTimer.Restore();
        _nextTurn = _sendAt = _lastFight = 0;
        _exits = null;
        _saying = null;
        _nextTalbotLine = 0;
        _nextTick = 0;
        _nextLook = 0;
        _nextFoundLine = 0;
        _nextSearchLine = Time.time + 60;
    }

    /// <summary>Every two seconds: has a hunter joined the raid?</summary>
    private static void Look()
    {
        if (Time.time < _nextLook)
        {
            return;
        }

        _nextLook = Time.time + 2;
        var world = Singleton<GameWorld>.Instance;
        if (world is null || !HunterPatches.IsHuntingGround(world))
        {
            return;
        }

        var players = world.AllAlivePlayersList;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (
                player == null
                || !player.IsAI
                || player.AIData?.BotOwner is not { BotState: EBotState.Active } bot
                || !bot.IsRole(WildSpawnType.pmcBotBlackDiv)
                || Squad.Exists(other => other.Bot.Pointer == bot.Pointer)
            )
            {
                continue;
            }

            var joined = new Hunter(bot);
            Squad.Add(joined);
            HunterLook.Wear(player);
            if (joined.Talbot)
            {
                Prepare(player);
            }
            else if (_menu.HunterSofterAim.Value)
            {
                Soften(bot);
            }

            // Bots far away from the player fall asleep, and these have to come from far away
            if (bot.StandBy is { } standBy)
            {
                standBy.CanDoStandBy = false;
                standBy.Activate();
            }

            _log.LogInfo($"Hunter {Squad.Count} is on the hunt, {(bot.BotFollower?.HaveBoss == true ? "follows" : "leads")}");
        }
    }

    /// <summary>Makes an ordinary hunter see less far and aim a bit slower and wider. Only him: the game's own Black Division stays as it is.</summary>
    private static void Soften(BotOwner bot)
    {
        try
        {
            if (bot.Settings?.Current is not { } current)
            {
                return;
            }

            var before = $"{current.CurrentVisibleDistance:0} m, {current.CurrentScattering:0.000}, {current.CurrentAccuratySpeed:0.00}";
            current._visibleDistCoef *= Sight;
            current._scatteringCoef *= Spread;
            current._accuratySpeedCoef *= AimTime;
            _log.LogInfo($"Sight, spread and aim of a hunter: {before} -> {current.CurrentVisibleDistance:0} m, {current.CurrentScattering:0.000}, {current.CurrentAccuratySpeed:0.00}");
        }
        catch (Exception ex)
        {
            _log.LogError($"A hunter keeps the full aim of Black Division: {ex}");
        }
    }

    /// <summary>Talbot has a voice of his own, so the one the game gave him stays silent.</summary>
    private static void Prepare(Player talbot)
    {
        try
        {
            talbot.Speaker?.Shut();
            talbot.Speaker?.Block();
            _log.LogInfo($"Talbot only says his own lines: {talbot.Speaker?.IsBlocked}");
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    /// <summary>Every frame: walks him to the player while nobody fights him.</summary>
    private static void Lead(Hunter hunter)
    {
        var bot = hunter.Bot;
        if (bot == null || bot.IsDead || bot.BotState != EBotState.Active)
        {
            hunter.Led = false;
            return;
        }

        if (hunter.Talbot && !hunter.Led)
        {
            Steady(bot);
        }

        if (TalbotEntrance.IsLastFight && !hunter.Sent)
        {
            Wait(hunter);
            return;
        }

        // A guard starts far away and belongs in his room at once, whoever he sees out there
        if (OnGuard && hunter.Placed == 0 && Time.time - hunter.Joined < 10 && CanPlace(hunter))
        {
            if (!hunter.Led)
            {
                Take(hunter, true);
            }

            if (PutAtPost(hunter))
            {
                Forget(bot);
                hunter.CalmSince = Time.time - 5;
                return;
            }
        }

        var last = TalbotEntrance.IsLastFight;
        if (last ? IsEngaged(hunter) : hunter.Talbot ? IsFighting(bot) : IsBusy(bot))
        {
            hunter.CalmSince = Time.time;
        }

        // A few quiet seconds, so he does not turn his back on somebody who just stepped behind a wall
        var lead = _menu.HuntersTrack.Value && Time.time >= hunter.LeaveAlone && Time.time - hunter.CalmSince >= (hunter.Led ? 0 : hunter.Talbot || last ? 1.5f : 5);
        if (lead && hunter.CalmSince == Time.time)
        {
            lead = false;
        }

        if (lead != hunter.Led)
        {
            Take(hunter, lead);
        }

        if (hunter.Led)
        {
            Walk(hunter);
            CheckStuck(hunter);
        }
    }

    /// <summary>
    /// In the last fight they come one after the other, and Talbot when nobody else is left. Twice a second: whose turn is it? If the
    /// one who was sent does not find the player for a long time, the next one goes as well.
    /// </summary>
    private static void TakeTurns()
    {
        if (!TalbotEntrance.IsLastFight || Squad.Count == 0 || Time.time < _nextTurn)
        {
            return;
        }

        _nextTurn = Time.time + 0.5f;
        foreach (var hunter in Squad)
        {
            LeaveBoss(hunter);
        }

        var player = Singleton<GameWorld>.Instance?.MainPlayer;
        if (player is null || TalbotEntrance.IsPlaying)
        {
            // First he has his say
            _sendAt = Time.time + 4;
            return;
        }

        var alive = Squad.Where(hunter => hunter.Bot != null && !hunter.Bot.IsDead).ToList();
        var sent = alive.Where(hunter => hunter.Sent).ToList();
        if (sent.Count > 0)
        {
            _sendAt = Time.time + Breather;
            if (_lastFight == 0 || sent.Exists(hunter => SeesPlayer(hunter.Bot) || Vector3.Distance(hunter.Bot.Position, player.Position) < 40))
            {
                _lastFight = Time.time;
            }

            if (Time.time - _lastFight < 120)
            {
                return;
            }
        }
        else if (Time.time < _sendAt)
        {
            return;
        }

        var next = alive.Where(hunter => !hunter.Sent).OrderBy(hunter => hunter.Talbot).ThenBy(hunter => Vector3.Distance(hunter.Bot.Position, player.Position)).FirstOrDefault();
        if (next is null || (next.Talbot && alive.Count > 1))
        {
            return;
        }

        Send(next, $"it is his turn, {alive.Count} left");
    }

    private static void Send(Hunter hunter, string why)
    {
        hunter.Sent = true;
        hunter.NextPath = 0;
        hunter.CalmSince = 0;
        hunter.LastMoved = _lastFight = Time.time;
        _log.LogInfo($"{(hunter.Talbot ? "Talbot" : $"Hunter {Squad.IndexOf(hunter) + 1}")} goes after the player: {why}");
    }

    private static bool SeesPlayer(BotOwner bot) => bot.Memory?.GoalEnemy is { IsVisible: true, Person: { IsYourPlayer: true } };

    /// <summary>
    /// Until it is his turn he keeps out of sight, away from the others. He still defends himself: against anybody else for as long as
    /// it takes, and once the player shoots him or walks into him his turn has come early.
    /// </summary>
    private static void Wait(Hunter hunter)
    {
        var bot = hunter.Bot;
        var player = Singleton<GameWorld>.Instance?.MainPlayer;
        if (player is null)
        {
            return;
        }

        var memory = bot.Memory;
        var other = memory.GoalEnemy is { } enemy && enemy.Person?.IsYourPlayer != true;
        var hit = memory.LastTimeHit > 0 && Time.time - memory.LastTimeHit < 3;
        var gap = Vector3.Distance(bot.Position, player.Position);
        if (!other && (hit || (gap < 15 && SeesPlayer(bot))))
        {
            Send(hunter, hit ? "he was shot" : "they ran into each other");
            return;
        }

        if (other && (hit || IsThreat(memory.GoalEnemy)))
        {
            hunter.CalmSince = Time.time;
        }

        var defends = Time.time - hunter.CalmSince < 3;
        if (hunter.Led == defends)
        {
            Take(hunter, !defends);
        }

        if (defends)
        {
            return;
        }

        bot.SetPose(1);
        // Somewhere else if the player comes close while another one has his turn, or if he does not get there
        var stuck = hunter.Walks && Time.time - hunter.LastMoved > 8;
        if (!hunter.Walks || Vector3.Distance(bot.Position, hunter.LastSpot) > 1)
        {
            hunter.LastSpot = bot.Position;
            hunter.LastMoved = Time.time;
        }

        if ((hunter.Hide is null || stuck || (gap < 25 && Squad.Exists(one => one.Sent && !one.Bot.IsDead))) && Time.time >= hunter.NextHide)
        {
            hunter.NextHide = Time.time + 12;
            hunter.Hide = FindHide(hunter, player);
            hunter.NextPath = 0;
            hunter.LastMoved = Time.time;
        }

        if (hunter.Hide is { } hide && Vector3.Distance(bot.Position, hide) > (hunter.Walks ? 1.8f : 3))
        {
            Go(hunter, hide, 1, 6);
            return;
        }

        if (Time.time >= hunter.NextTurn)
        {
            hunter.NextTurn = Time.time + UnityEngine.Random.Range(5f, 11f);
            hunter.Watches = bot.Position + Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0) * new Vector3(0, 1.4f, 10);
        }

        Stand(hunter, hunter.Watches);
    }

    /// <summary>A place he can walk to, out of the player's sight and not next to another one of them. His own place if there is none.</summary>
    private static Vector3 FindHide(Hunter hunter, Player player)
    {
        var here = hunter.Bot.Position;
        var path = new NavMeshPath();
        for (var i = 0; i < 24; i++)
        {
            var aim = here + Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0) * new Vector3(0, 0, UnityEngine.Random.Range(8f, 45f));
            if (
                !NavMesh.SamplePosition(aim, out var spot, 2, NavMesh.AllAreas)
                || Vector3.Distance(spot.position, player.Position) < 35
                || !Unseen(player, spot.position, 20)
                || Squad.Exists(one => one != hunter && !one.Sent && one.Hide is { } taken && Vector3.Distance(taken, spot.position) < 12)
                || !NavMesh.CalculatePath(here, spot.position, NavMesh.AllAreas, path)
                || path.status != NavMeshPathStatus.PathComplete
            )
            {
                continue;
            }

            _log.LogInfo($"Hunter {Squad.IndexOf(hunter) + 1} waits for his turn at {spot.position.ToString()}, {Vector3.Distance(spot.position, player.Position):0} m from the player");
            return spot.position;
        }

        _log.LogInfo($"Hunter {Squad.IndexOf(hunter) + 1} waits for his turn where he is");
        return here;
    }

    /// <summary>The game's own fighting makes him dash from one cover to the next. He does not run from anybody.</summary>
    private static void Steady(BotOwner bot)
    {
        if (bot.GetPlayer.IsSprintEnabled)
        {
            bot.Sprint(false, false);
        }
    }

    /// <summary>
    /// Talbot only leaves it to the game while he can see somebody to shoot at, or has to look after himself. As soon as he has lost
    /// the player he comes after them again, at a walk.
    /// </summary>
    private static bool IsFighting(BotOwner bot)
    {
        var memory = bot.Memory;
        return memory.GoalEnemy is { } enemy && (enemy.IsVisible || Time.time - memory.LastEnemyTimeSeen < 2.5f)
            || (memory.LastTimeHit > 0 && Time.time - memory.LastTimeHit < 3)
            || bot.Medecine is { Using: true }
            || bot.Medecine?.FirstAid is { Have2Do: true }
            || bot.WeaponManager?.Reload is { Reloading: true };
    }

    /// <summary>
    /// The one whose turn it is in the last fight has eyes for the player only. Others on the map concern him when they shoot him or
    /// stand close by, and what the rest of the squad has seen somewhere does not turn him around.
    /// </summary>
    private static bool IsEngaged(Hunter hunter)
    {
        var bot = hunter.Bot;
        var memory = bot.Memory;
        var enemy = memory.GoalEnemy;
        if (enemy?.Person?.IsYourPlayer != true && Singleton<GameWorld>.Instance?.MainPlayer is { } player)
        {
            // He may be looking at the player while his mind is on somebody far away
            foreach (var info in bot.EnemiesController.EnemyInfos)
            {
                if (info.Value is { IsVisible: true, Person: { IsYourPlayer: true } } seen && !IsThreat(enemy))
                {
                    _log.LogInfo($"Hunter {Squad.IndexOf(hunter) + 1} turns from {Describe(enemy)} to the player, {Vector3.Distance(bot.Position, player.Position):0} m away");
                    memory.GoalEnemy = enemy = seen;
                    break;
                }
            }
        }

        var hit = memory.LastTimeHit > 0 ? Time.time - memory.LastTimeHit : 1000;
        return enemy?.Person?.IsYourPlayer == true && (enemy.IsVisible || Time.time - enemy.PersonalLastSeenTime < (hunter.Talbot ? 2.5f : 6))
            || IsThreat(enemy)
            || hit < 3
            || bot.Medecine is { Using: true }
            || (hit < 15 && bot.Medecine?.FirstAid is { Have2Do: true })
            || bot.WeaponManager?.Reload is { Reloading: true };
    }

    /// <summary>Somebody other than the player who stands right in front of him.</summary>
    private static bool IsThreat(EnemyInfo? enemy) => enemy is { IsVisible: true, Distance: < 25 } && enemy.Person?.IsYourPlayer != true;

    private static string Describe(EnemyInfo? enemy) =>
        enemy is null ? "nobody"
        : enemy.Person?.IsYourPlayer == true ? $"the player, {enemy.Distance:0} m away"
        : $"{enemy.Person?.Profile?.Info?.Settings?.Role.ToString()}, {enemy.Distance:0} m away, visible: {enemy.IsVisible}";

    /// <summary>
    /// In the last fight nobody has to stay with Talbot. The game sends whoever has a leader back to him whenever it does the
    /// thinking, so they are released the way the game releases them itself.
    /// </summary>
    private static void LeaveBoss(Hunter hunter)
    {
        if (hunter.Talbot || hunter.Bot == null || hunter.Bot.IsDead || hunter.Bot.BotFollower is not { HaveBoss: true } follower)
        {
            return;
        }

        try
        {
            follower.Dispose();
            _log.LogInfo($"Hunter {Squad.IndexOf(hunter) + 1} no longer has to stay with Talbot: {!follower.HaveBoss}");
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
            follower.BossToFollow = null;
        }
    }

    private static bool IsBusy(BotOwner bot)
    {
        var memory = bot.Memory;
        // An enemy he only knows about, somewhere on the map, is no reason to wait for him
        return memory.GoalEnemy is { } enemy && (enemy.IsVisible || enemy.Distance < 40 || Time.time - memory.LastEnemyTimeSeen < 20)
            || memory.IsUnderFire
            || (memory.LastTimeHit > 0 && Time.time - memory.LastTimeHit < 15)
            || bot.Medecine is { Using: true }
            || bot.Medecine?.FirstAid is { Have2Do: true }
            || bot.WeaponManager?.Reload is { Reloading: true };
    }

    /// <summary>Switches his own thinking off or on again. Seeing, hearing, aiming and walking go on either way.</summary>
    private static void Take(Hunter hunter, bool lead)
    {
        var bot = hunter.Bot;
        var thinking = Singleton<IBotGame>.Instance.BotsController.AICoreController;
        var number = Squad.IndexOf(hunter) + 1;
        if (lead)
        {
            _log.LogInfo($"Hunter {number} sets off, was busy with {bot.Brain.ActiveLayerName()} / {bot.Brain.GetActiveNodeReason()}");
            thinking.RemoveNodeController(bot.Brain.Agent);
            bot.StopMove();
            bot.BotLay.IsLay = false;
            hunter.NextPath = 0;
            hunter.LastMoved = Time.time;
        }
        else
        {
            _log.LogInfo($"Hunter {number} thinks for himself again, enemy: {Describe(bot.Memory.GoalEnemy)}");
            Run(hunter, false);
            thinking._listToDel.Remove(bot.Brain.Agent);
            thinking.AddNodeController(bot.Brain.Agent);
            if (hunter.Walks)
            {
                hunter.Walks = false;
                bot.StopMove();
            }
        }

        hunter.Led = lead;
    }

    private static void Release(Hunter hunter)
    {
        try
        {
            Take(hunter, false);
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    /// <summary>If he should walk but does not get anywhere, the game may try for a while.</summary>
    private static void CheckStuck(Hunter hunter)
    {
        var here = hunter.Bot.Position;
        if (!hunter.Walks || Vector3.Distance(here, hunter.LastSpot) > 1)
        {
            hunter.LastSpot = here;
            hunter.LastMoved = Time.time;
        }
        else if (Time.time - hunter.LastMoved > 12)
        {
            _log.LogInfo($"Hunter {Squad.IndexOf(hunter) + 1} is stuck at {here.ToString()}");
            hunter.LastMoved = Time.time;
            if (OnGuard)
            {
                // Left to himself a guard would wander off. He tries again, or goes to the first post instead of his own
                hunter.NextPath = 0;
                hunter.NoWay = 1 - Mathf.Min(hunter.NoWay, 1);
                PutAtPost(hunter);
                return;
            }

            hunter.LeaveAlone = Time.time + 8;
        }
    }

    private static void Walk(Hunter hunter)
    {
        var player = Singleton<GameWorld>.Instance?.MainPlayer;
        if (player is null || !player.HealthController.IsAlive)
        {
            Stand(hunter, null);
            return;
        }

        var bot = hunter.Bot;
        var here = bot.Position;
        bot.SetPose(1);
        if (OnGuard)
        {
            Guard(hunter);
            return;
        }

        if (HunterCalls.Bait is { } bait)
        {
            RunToBait(hunter, bait, player);
            return;
        }

        // They have called out: a few seconds for the player to get ready
        if (_attackAt > 0 && !_attacks && Vector3.Distance(here, player.Position) < HearDistance)
        {
            Stand(hunter, player.Position + Vector3.up * 1.2f);
            return;
        }

        // A leader who has left the raid still counts as one for the game, far below the map
        // In the last fight each one comes on his own
        if (!TalbotEntrance.IsLastFight && bot.BotFollower is { HaveBoss: true, BossToFollow: { } boss } && (_exits is null || Wants(bot, player)) && boss.Position.y > -1000)
        {
            // Behind the leader and to both sides of him, so they do not queue up on one spot
            var place = Mathf.Max(bot.BotFollower.Index, 0);
            var angle = 130 + place * 65f;
            var target = boss.Position + Quaternion.Euler(0, angle, 0) * new Vector3(0, 0, 4 + place);
            var gap = Vector3.Distance(here, boss.Position);
            if (gap < 6)
            {
                Stand(hunter, null);
            }
            else
            {
                var lags = gap > 15;
                var way = Go(hunter, target, lags ? 1 : 0.65f, 2, lags && (gap > 30 || IsHunted(bot, player)) && Vector3.Distance(here, player.Position) > RunDistance);
                if (way == NavMeshPathStatus.PathInvalid)
                {
                    // His place next to the leader is inside a wall or across a fence
                    hunter.NextPath = 0;
                    Go(hunter, boss.Position, 1, 2);
                }
            }

            return;
        }

        var goal = player.Position;
        var distance = Vector3.Distance(here, goal);
        if (_exits is not null && !Wants(bot, player))
        {
            Leave(hunter, distance);
            return;
        }

        if (Time.time >= hunter.NextReport)
        {
            hunter.NextReport = Time.time + 60;
            _log.LogInfo($"The hunters are {distance:0} m away, contraband on the player: {_carries}");
        }

        // Without contraband they come close and watch
        if (!Wants(bot, player) && distance < WatchDistance)
        {
            Stand(hunter, player.Position + Vector3.up * 1.2f);
        }
        else
        {
            // Quickly at first, and quietly once they are close
            var last = TalbotEntrance.IsLastFight;
            var hunted = (last || IsHunted(bot, player)) && !hunter.Talbot;
            Go(hunter, goal, hunted ? 1 : distance > (last ? 30 : 80) ? 0.8f : 0.5f, Mathf.Clamp(distance / 25, 3, 12), hunted && distance > RunDistance);
        }
    }

    /// <summary>Every frame: the game's own timer for objectives, from the moment the squad is on its way to the stashed piece.</summary>
    private static void Protect()
    {
        if (_protectUntil == 0)
        {
            if (HunterCalls.Bait is not { } bait || Squad.Count == 0)
            {
                return;
            }

            // The timer counts to the moment the closest one gets there. They keep looking for the bait for a while longer
            var way = Squad.Min(hunter => Way(hunter.Bot.Position, bait));
            var seconds = Mathf.Clamp(way / RunSpeed, 10, 240);
            _protectUntil = Time.time + seconds;
            HunterCalls.BaitUntil = _protectUntil + HoldTime;
            _log.LogInfo($"The hunters are at the bait in {seconds:0} s, the closest hunter has {way:0} m to go");
            var owner = Panel();
            owner?.ShowObjectivesPanel("Hunters incoming {0:F1}", seconds);
            BaitTimer.Paint(owner?._objectivesPanel, _log);
        }
        else if (_protectUntil > 0 && (Time.time >= _protectUntil || Squad.TrueForAll(hunter => hunter.Bot == null || hunter.Bot.IsDead) || Squad.Exists(Engages)))
        {
            // Nobody needs to know when they arrive once they are shooting
            _log.LogInfo(Time.time >= _protectUntil ? "The hunters should be at the bait by now" : Squad.Exists(Engages) ? $"The fight for the bait has begun, the timer goes with {_protectUntil - Time.time:0} s left" : "The bait is safe, all hunters are dead");
            _protectUntil = -1;
            Panel()?.CloseObjectivesPanel();
            BaitTimer.Restore();
        }

        static bool Engages(Hunter hunter) => hunter is { Led: false } && hunter.Bot != null && !hunter.Bot.IsDead && SeesPlayer(hunter.Bot);

        static GamePlayerOwner? Panel() => Singleton<GameWorld>.Instance?.MainPlayer?.GetComponent<GamePlayerOwner>();
    }

    /// <summary>The way on foot in metres, or a guess when the game finds none.</summary>
    private static float Way(Vector3 from, Vector3 to)
    {
        var path = new NavMeshPath();
        if (
            !NavMesh.SamplePosition(from, out var start, 8, NavMesh.AllAreas)
            || !NavMesh.SamplePosition(to, out var end, 8, NavMesh.AllAreas)
            || !NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, path)
            || path.status != NavMeshPathStatus.PathComplete
        )
        {
            return Vector3.Distance(from, to) * 1.4f;
        }

        var way = 0f;
        var corners = path.corners;
        for (var i = 1; i < corners.Length; i++)
        {
            way += Vector3.Distance(corners[i - 1], corners[i]);
        }

        return way;
    }

    /// <summary>All of them run to the stashed piece, each to his own side of it. Once one of them is there, they look for the player.</summary>
    private static void RunToBait(Hunter hunter, Vector3 bait, Player player)
    {
        var here = hunter.Bot.Position;
        var gap = Vector3.Distance(here, bait);
        var number = Mathf.Max(Squad.IndexOf(hunter), 0);
        if (Time.time >= hunter.NextReport)
        {
            hunter.NextReport = Time.time + 20;
            _log.LogInfo($"Hunter {number + 1} is {gap:0} m from the bait, {Vector3.Distance(here, player.Position):0} m from the player");
        }

        if (gap < 14 || Time.time > HunterCalls.BaitUntil)
        {
            _log.LogInfo($"Hunter {number + 1} {(gap < 14 ? "has reached the bait" : "did not get to the bait in time")}");
            HunterCalls.Bait = null;
            return;
        }

        var place = bait + Quaternion.Euler(0, number * 90, 0) * new Vector3(0, 0, 5);
        // They start on one spot and take the same way, so without this all four would run inside each other
        var room = hunter.DropsBack ? 7 : 3.5f;
        hunter.DropsBack = gap > 25 && Squad.Take(number).Any(other => other.Bot != null && !other.Bot.IsDead && other.Led && Vector3.Distance(here, other.Bot.Position) < room);
        var speed = hunter.DropsBack ? 0.6f : 1;
        // The last bit without running, so they can shoot
        var run = gap > 25 && !hunter.DropsBack;
        if (Go(hunter, place, speed, 6, run) == NavMeshPathStatus.PathInvalid)
        {
            hunter.NextPath = 0;
            Go(hunter, bait, speed, 6, run);
        }
    }

    /// <summary>Guards only leave their room for somebody they have seen with contraband.</summary>
    private static bool OnGuard => HunterCalls.Posts.Count > 0 && !(_carries && _spotted);

    /// <summary>
    /// The way into a guarded room can be long, with doors and stairs bots get stuck on. While the player is far away
    /// or cannot see it, a guard is put straight at his post.
    /// </summary>
    private static bool PutAtPost(Hunter hunter)
    {
        if (!CanPlace(hunter))
        {
            return false;
        }

        var bot = hunter.Bot;
        var number = Mathf.Max(Squad.IndexOf(hunter), 0);
        var post = Post(hunter);
        hunter.Placed++;
        // 2 m, so that he does not end up on the floor above or below
        if (!NavMesh.SamplePosition(post, out var spot, 2, NavMesh.AllAreas))
        {
            _log.LogInfo($"Hunter {number + 1}: no floor at post {post.ToString()}");
            return false;
        }

        hunter.NextPlacing = Time.time + 5;
        bot.StopMove();
        hunter.Walks = false;
        bot.GetPlayer.Teleport(spot.position, false);
        // The mover pulls him back to the last place it knew otherwise
        bot.Mover.Teleport(spot.position, false);
        hunter.NextPath = Time.time + 1;
        hunter.LastSpot = spot.position;
        hunter.LastMoved = Time.time;
        _log.LogInfo($"Hunter {number + 1} is put at his post {spot.position.ToString()}, now at {bot.Position.ToString()}");
        return true;
    }

    // Another post after a try that did not work
    private static Vector3 Post(Hunter hunter) => HunterCalls.Posts[(Mathf.Max(Squad.IndexOf(hunter), 0) + hunter.Placed + hunter.Swap) % HunterCalls.Posts.Count];

    /// <summary>Nobody may see him vanish or appear.</summary>
    private static bool CanPlace(Hunter hunter)
    {
        if (hunter.Placed >= 3 || Time.time < hunter.NextPlacing || Singleton<GameWorld>.Instance?.MainPlayer is not { } player)
        {
            return false;
        }

        // The player can start right below or next to the room, then walls and floors are enough for the first time. If only his own post
        // is in view, one of the others will do
        var closest = hunter.Placed == 0 ? 8 : 20;
        if (Unseen(player, hunter.Bot.Position, closest))
        {
            var posts = HunterCalls.Posts.Count;
            for (var next = 0; next < (hunter.Placed == 0 ? posts : 1); next++)
            {
                hunter.Swap = next;
                var post = Post(hunter);
                if ((next == 0 || !Squad.Exists(other => other != hunter && Vector3.Distance(other.Bot.Position, post) < 2)) && Unseen(player, post, closest))
                {
                    return true;
                }
            }

            hunter.Swap = 0;
        }

        hunter.NextPlacing = Time.time + 0.3f;
        return false;
    }

    /// <summary>Whoever he saw where he came from, he would go back there for him.</summary>
    private static void Forget(BotOwner bot)
    {
        try
        {
            if (bot.Memory.GoalEnemy is not null)
            {
                bot.Memory.GoalEnemy = null;
            }
        }
        catch (Exception ex)
        {
            _log.LogError($"A guard may leave his post for somebody he saw before: {ex}");
        }
    }

    private static bool Unseen(Player player, Vector3 place, float closest)
    {
        var eyes = player.Position + Vector3.up * 1.5f;
        var gap = Vector3.Distance(eyes, place);
        if (gap > 60)
        {
            return true;
        }

        var cover = LayerMask.GetMask("HighPolyCollider", "LowPolyCollider", "Terrain");
        return gap > closest && Physics.Linecast(eyes, place + Vector3.up * 1.4f, cover) && Physics.Linecast(eyes, place + Vector3.up * 0.4f, cover);
    }

    /// <summary>Goes to his place in the room and looks around from there.</summary>
    private static void Guard(Hunter hunter)
    {
        var posts = HunterCalls.Posts;
        var here = hunter.Bot.Position;
        var number = Mathf.Max(Squad.IndexOf(hunter), 0);
        // If there is no way to his own place he joins the first one
        var post = hunter.NoWay > 0 ? posts[0] : posts[number % posts.Count];
        var gap = Vector3.Distance(here, post);
        // The places are only roughly on the floor
        if (gap < (hunter.Walks ? 1.8f : 3.5f) || (hunter.NoWay > 0 && gap < 6))
        {
            if (Time.time >= hunter.NextTurn)
            {
                if (hunter.NextTurn == 0)
                {
                    _log.LogInfo($"Hunter {number + 1} stands guard at {here.ToString()}");
                }

                hunter.NextTurn = Time.time + UnityEngine.Random.Range(6f, 14f);
                hunter.Watches = here + Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0) * new Vector3(0, 1.4f, 10);
            }

            Stand(hunter, hunter.Watches);
        }
        else if (hunter.Placed == 0 && PutAtPost(hunter))
        {
            // He is there the next time round, or walks if it did not work
        }
        else if (Go(hunter, post, gap > 25 ? 1 : 0.6f, 5) is { } way && way != NavMeshPathStatus.PathComplete && hunter.NoWay == 0)
        {
            _log.LogInfo($"Hunter {number + 1} cannot reach his post at {post.ToString()}: {way}");
            hunter.NoWay = 1;
            hunter.NextPath = 0;
        }
    }

    /// <summary>To the nearest way out. Once there, the game takes him off the map the way it does with any bot that leaves.</summary>
    private static void Leave(Hunter hunter, float fromPlayer)
    {
        var here = hunter.Bot.Position;
        // Some exits cannot be walked to. Then the next one is tried, and in the end he just goes once nobody is near
        var lost = hunter.NoWay >= _exits!.Count || Time.time - _leftAt > 420;
        var exit = lost ? here : _exits[hunter.NoWay];
        if (lost ? fromPlayer > 90 : Vector3.Distance(here, exit) < 6)
        {
            _log.LogInfo($"Hunter {Squad.IndexOf(hunter) + 1} leaves the raid at {here.ToString()}, {fromPlayer:0} m from the player");
            // Removing a bot expects one that thinks for himself
            Take(hunter, false);
            Squad.Remove(hunter);
            hunter.Bot.LeaveData.RemoveFromMap();
            return;
        }

        if (lost)
        {
            Stand(hunter, null);
        }
        else if (Go(hunter, exit, 0.75f, 6) is { } way && way != NavMeshPathStatus.PathComplete)
        {
            hunter.NoWay++;
            hunter.NextPath = 0;
        }
    }

    /// <summary>Half a minute near the player, saying what they do. Returns true while it goes on.</summary>
    private static bool Sweep(Player player)
    {
        if (_exits is not null || _carries || _spotted || _failed || !_menu.HuntersTrack.Value)
        {
            return false;
        }

        var near = Squad
            .Where(hunter =>
                hunter.Led
                && !hunter.Talbot
                && !IsEnemy(hunter.Bot, player)
                && Vector3.Distance(hunter.Bot.Position, player.Position) < WatchDistance + 12
            )
            .ToList();
        // They start as soon as one of them has walked up to the player and stands
        if (near.Count == 0 || (_swept == 0 && !near.Exists(hunter => !hunter.Walks)))
        {
            return false;
        }

        if (_swept == 0)
        {
            _log.LogInfo("The hunters check the player");
        }

        _swept += 0.5f;
        if (_swept >= SweepTime)
        {
            Say(near[0], "clear", player);
            _nextSearchLine = float.MaxValue;
            FindExits(near[0].Bot.Position);
        }
        else if (_swept >= _nextSweepLine)
        {
            // They take turns, but only those close enough to be understood
            var close = near.Where(hunter => Vector3.Distance(hunter.Bot.Position, player.Position) < WatchDistance + 5).ToList();
            var speakers = close.Count > 0 ? close : near;
            Say(speakers[_sweepLines++ % speakers.Count], "search", player);
            _nextSweepLine = _swept + SweepLines;
        }

        return true;
    }

    private static void FindExits(Vector3 here)
    {
        List<Vector3> exits = [];
        var controller = Singleton<GameWorld>.Instance?.ExfiltrationController;
        if (controller?.ExfiltrationPoints is { } points)
        {
            exits.AddRange(points.Where(point => point != null).Select(point => point.transform.position));
        }

        if (controller?.ScavExfiltrationPoints is { } scavPoints)
        {
            exits.AddRange(scavPoints.Where(point => point != null).Select(point => point.transform.position));
        }

        // The middle of an exit can be up in the air
        _exits = exits
            .Select(exit => NavMesh.SamplePosition(exit, out var spot, 10, NavMesh.AllAreas) ? spot.position : (Vector3?)null)
            .Where(exit => exit is not null)
            .Select(exit => exit!.Value)
            .OrderBy(exit => Vector3.Distance(exit, here))
            .ToList();
        _leftAt = Time.time;
        _log.LogInfo($"The hunters found nothing and leave, {_exits.Count} of {exits.Count} exits to choose from");
    }

    /// <summary>Somebody with contraband is not stalked but chased.</summary>
    private static bool IsHunted(BotOwner bot, Player player) => (_carries || _spotted) && Wants(bot, player);

    /// <summary>Whether he is after the player, as an enemy or because of the contraband.</summary>
    private static bool Wants(BotOwner bot, Player player) => IsEnemy(bot, player) || (_menu.HuntersOnlyContraband.Value && (_carries || _spotted));

    /// <summary>
    /// Twice a second while the player carries contraband: they do not attack from afar. One of them has to be close and see the player,
    /// then he calls out, and only some seconds later they open fire. Whoever shoots at them first has no such time.
    /// Returns true while there is nothing else to say.
    /// </summary>
    private static bool Challenge(Player player)
    {
        if (_attacks || !_menu.HuntersOnlyContraband.Value || !(_carries || _spotted))
        {
            return false;
        }

        var alive = Squad.Where(hunter => hunter.Bot != null && !hunter.Bot.IsDead && hunter.Bot.BotState == EBotState.Active).ToList();
        if (alive.Exists(hunter => IsEnemy(hunter.Bot, player)))
        {
            // The player has shot at them, or this part of the story sent them to fight
            _attacks = true;
            _log.LogInfo("The hunters already fight the player");
            return false;
        }

        if (_attackAt > 0)
        {
            if (Time.time >= _attackAt)
            {
                _attacks = true;
                _log.LogInfo("The warning is over, the hunters attack");
            }

            return true;
        }

        var caller = alive
            .Where(hunter => !IsFighting(hunter.Bot))
            .Select(hunter => (Hunter: hunter, Gap: Vector3.Distance(hunter.Bot.Position, player.Position)))
            .Where(one => one.Gap < FeelDistance || (one.Gap < CallDistance && HasView(one.Hunter.Bot, player)))
            .OrderBy(one => one.Gap)
            .FirstOrDefault();
        if (caller.Hunter is null)
        {
            // Nothing to say before they are close
            return true;
        }

        var wait = _menu.HuntersWarning.Value;
        _spotted = true;
        _attackAt = Time.time + wait;
        _nextFoundLine = Time.time + 90;
        _nextSearchLine = Time.time + 60;
        _log.LogInfo($"A hunter calls out {caller.Gap:0} m away, they attack in {wait:0.#} s");
        if (caller.Hunter.Talbot)
        {
            _met = true;
            _nextTalbotLine = Time.time + 12;
        }

        Say(caller.Hunter, caller.Hunter.Talbot ? "found_1" : "found", player);
        if (!_menu.HunterVoiceOn.Value || _menu.HunterVoiceVolume.Value == 0)
        {
            // Without their voices there has to be another warning
            EFT.Communications.NotificationManager.DisplayWarningNotification("The hunters have found your contraband", EFT.Communications.ENotificationDurationType.Long);
        }

        return true;
    }

    private static bool HasView(BotOwner bot, Player player) =>
        !Physics.Linecast(bot.Position + Vector3.up * 1.6f, player.Position + Vector3.up * 1.3f, LayerMask.GetMask("HighPolyCollider", "LowPolyCollider", "Terrain"));

    /// <summary>Once out of breath the game stops the running itself, but still takes him for a runner. So he has to stop before he can start again.</summary>
    private static void Run(Hunter hunter, bool run)
    {
        var bot = hunter.Bot;
        if (!run)
        {
            if (hunter.Runs)
            {
                hunter.Runs = false;
                bot.Sprint(false, false);
            }

            return;
        }

        if (Time.time < hunter.NextRun)
        {
            return;
        }

        hunter.NextRun = Time.time + 1;
        if (!hunter.Runs)
        {
            _log.LogInfo($"Hunter {Squad.IndexOf(hunter) + 1} runs");
        }
        else if (bot.GetPlayer.IsSprintEnabled)
        {
            return;
        }

        hunter.Runs = true;
        bot.Sprint(false, false);
        if (bot.CanSprintPlayer)
        {
            bot.Sprint(true, false);
        }
    }

    private static void Stand(Hunter hunter, Vector3? look)
    {
        Run(hunter, false);
        if (hunter.Walks)
        {
            hunter.Walks = false;
            hunter.NextPath = Time.time + 1;
            hunter.Bot.StopMove();
        }

        if (look is { } point)
        {
            hunter.Bot.Steering.LookToPoint(point);
        }
    }

    private static NavMeshPathStatus? Go(Hunter hunter, Vector3 goal, float speed, float period, bool run = false)
    {
        var bot = hunter.Bot;
        bot.SetTargetMoveSpeed(speed);
        bot.Steering.LookToMovingDirection();
        Run(hunter, run);
        if (Time.time < hunter.NextPath)
        {
            return null;
        }

        hunter.NextPath = Time.time + period;
        // The player can stand on something bots cannot walk on, a roof or a car
        if (NavMesh.SamplePosition(goal, out var spot, 8, NavMesh.AllAreas))
        {
            goal = spot.position;
        }

        var way = bot.GoToPoint(goal, false, 1.5f, false, false, true, false, false);
        if (way == NavMeshPathStatus.PathInvalid)
        {
            _log.LogInfo($"No way for a hunter from {bot.Position.ToString()} to {goal.ToString()}");
        }

        hunter.Walks = true;
        return way;
    }

    private static bool IsEnemy(BotOwner bot, Player player) => bot.BotsGroup?.IsEnemy(player.Cast<IPlayer>()) == true;

    /// <summary>Moves them every frame, and twice a second: who is an enemy, and what they say.</summary>
    public static void Tick()
    {
        HunterCalls.Tick();
        HunterLook.Step();
        try
        {
            Protect();
        }
        catch (Exception ex)
        {
            _protectUntil = -1;
            _log.LogError($"The timer at the bait does not work: {ex}");
        }

        try
        {
            Look();
            if (!_failed)
            {
                TakeTurns();
                // A copy, because they can leave the raid
                foreach (var hunter in Squad.ToArray())
                {
                    Lead(hunter);
                }
            }
        }
        catch (Exception ex)
        {
            // Once is enough: this runs every frame. From here on they do what the game wants
            _failed = true;
            _log.LogError($"The hunters stay near their start in this raid: {ex}");
            foreach (var hunter in Squad.Where(hunter => hunter.Led))
            {
                Release(hunter);
            }
        }

        if (Squad.Count == 0 || Time.time < _nextTick)
        {
            return;
        }

        _nextTick = Time.time + 0.5f;
        try
        {
            CheckVoice();
            var player = Singleton<GameWorld>.Instance?.MainPlayer;
            if (player is null || !player.HealthController.IsAlive)
            {
                Squad.Clear();
                return;
            }

            _carries = CarriesContraband(player);
            var warns = Challenge(player);
            Hunter? nearest = null;
            var gap = float.MaxValue;
            var sees = false;
            foreach (var hunter in Squad)
            {
                if (hunter.Bot == null || hunter.Bot.IsDead || hunter.Bot.BotState != EBotState.Active)
                {
                    continue;
                }

                var distance = Vector3.Distance(hunter.Bot.Position, player.Position);
                var seen = hunter.Bot.Memory?.GoalEnemy is { IsVisible: true, Person: { IsYourPlayer: true } };
                // The one who sees the player speaks, otherwise the nearest
                if ((seen && !sees) || (seen == sees && distance < gap))
                {
                    nearest = hunter;
                    gap = distance;
                }

                sees |= seen;
                if (_menu.HuntersOnlyContraband.Value)
                {
                    SetEnemy(hunter.Bot, player);
                }
            }

            if (nearest is null)
            {
                return;
            }

            if (sees && _carries)
            {
                _spotted = true;
            }

            if (warns)
            {
                return;
            }

            // His own lines come first. The others have only the two. After the story he may have no quarrel with the player: then the
            // squad checks them as always, and he has nothing to say once it leaves
            var talbot = Squad.Find(hunter => hunter.Talbot);
            var quarrel = talbot is not null && IsEnemy(talbot.Bot, player);
            if (talbot is not null && !quarrel && Sweep(player))
            {
                return;
            }

            if (talbot is not null && (quarrel || _exits is null) && Talk(talbot, player))
            {
                return;
            }

            if (Sweep(player))
            {
                return;
            }

            if (sees && _carries)
            {
                if (gap > HearDistance && Time.time >= _nextFoundLine)
                {
                    // They can open fire from further away than a voice carries, so the line waits until they are close enough
                    return;
                }

                if (Time.time >= _nextFoundLine)
                {
                    // Again only after they have lost the player for a good while
                    Say(nearest, "found", player);
                }

                _nextFoundLine = Time.time + 90;
                _nextSearchLine = Time.time + 60;
            }
            else if (Time.time >= _nextSearchLine && !sees && nearest.Bot.Memory?.IsPeace != false)
            {
                // Nobody would hear it from further away
                if (gap < 70)
                {
                    Say(nearest, "search", player);
                    _nextSearchLine = Time.time + UnityEngine.Random.Range(40f, 75f);
                }
            }
        }
        catch (Exception ex)
        {
            _nextTick = float.MaxValue;
            _log.LogError($"The hunters stay silent in this raid: {ex}");
        }
    }

    /// <summary>What Talbot has to say about The Broker. Returns true while he is there to say it.</summary>
    private static bool Talk(Hunter talbot, Player player)
    {
        var bot = talbot.Bot;
        if (bot == null || bot.IsDead || bot.BotState != EBotState.Active)
        {
            return false;
        }

        var others = Squad.Count(hunter => hunter != talbot && hunter.Bot != null && !hunter.Bot.IsDead);
        _most = Math.Max(_most, others);
        if (Time.time < _nextTalbotLine || Vector3.Distance(bot.Position, player.Position) > 70)
        {
            return true;
        }

        var enemy = bot.Memory?.GoalEnemy is { Person: { IsYourPlayer: true } } goal ? goal : null;
        if (enemy is { IsVisible: true } && !_met)
        {
            _met = true;
            Say(talbot, "found_1", player);
            _nextTalbotLine = Time.time + 12;
        }
        else if (_most > 0 && others == 0 && !_alone)
        {
            _alone = true;
            Say(talbot, "alone_1", player);
            _nextTalbotLine = Time.time + 20;
        }
        else if (_met && enemy is not null && _taunt < 3)
        {
            Say(talbot, $"fight_{++_taunt}", player);
            _nextTalbotLine = Time.time + UnityEngine.Random.Range(18f, 30f);
        }
        else if (TalbotEntrance.IsPlaying)
        {
            // He is still at the microphone
            _nextTalbotLine = Time.time + 15;
        }
        else if (enemy is not { IsVisible: true })
        {
            Say(talbot, $"search_{UnityEngine.Random.Range(1, 3)}", player);
            _nextTalbotLine = Time.time + UnityEngine.Random.Range(40f, 70f);
        }

        return true;
    }

    /// <summary>
    /// The game keeps a list per squad of players who did not heed a warning, and treats them as enemies. Contraband puts the player
    /// on it. Dropping it takes them off again, but not once a hunter has seen the player with it.
    /// </summary>
    private static void SetEnemy(BotOwner bot, Player player)
    {
        var hostility = bot.BotsGroup?.BotGroupHostility;
        var wanted = hostility?.InnerHostilityData?.EnemiesByWarn;
        if (wanted is null)
        {
            return;
        }

        var id = player.Id;
        var fight = _attacks && (_carries || _spotted);
        if (fight ? wanted.Add(id) : wanted.Remove(id))
        {
            hostility!.UpdateHostilityStatusForAllPlayers();
            _log.LogInfo(fight ? "The hunters want what the player carries" : "The hunters let the player be");
        }
    }

    internal static bool CarriesContraband(Player player)
    {
        var items = new Il2CppSystem.Collections.Generic.List<Item>();
        player.InventoryController.Inventory.GetPlayerItemsNonAlloc(items, EPlayerItems.Equipment);
        for (var i = 0; i < items.Count; i++)
        {
            if (_menu.RedIds.Contains(items[i].StringTemplateId))
            {
                return true;
            }
        }

        return false;
    }

    private static void Say(Hunter hunter, string line, Player player)
    {
        if (!_menu.HunterVoiceOn.Value || _menu.HunterVoiceVolume.Value == 0)
        {
            return;
        }

        // The leader has a voice of his own
        var file = hunter.Talbot ? "talbot_" + line : $"hunter_{line}_{(hunter.Bot.BotFollower?.HaveBoss == true ? 2 : 1)}";
        // Made anew every time: Unity empties clips like this one when the game sets up its sound again, and then they play as silence
        var (samples, rate, channels) = CallVoice.Read(File.ReadAllBytes(Path.Combine(_folder, file + ".wav")), Loudness);
        var clip = AudioClip.Create(file, samples.Length / channels, channels, rate, false);
        clip.hideFlags = HideFlags.HideAndDontSave;
        clip.SetData(samples, 0);
        Clips.Add(clip);
        if (Clips.Count > 6)
        {
            if (Clips[0] != null)
            {
                UnityEngine.Object.Destroy(Clips[0]);
            }

            Clips.RemoveAt(0);
        }

        // The game's own way to play a voice in the raid, with distance, walls and its volume settings
        var options = PlayOptions.Default.Clone();
        options.volume = CallVoice.Gain(_menu.HunterVoiceVolume.Value);
        var head = hunter.Bot.Position + Vector3.up * 1.6f;
        _voice = BetterAudio.Instance.PlayAtPoint(head, clip, BetterAudio.AudioSourceGroupType.Speech, 70, ref options, -1);
        _saying = clip;
        _voiceAt = head;
        _checkVoice = Time.time + 0.4f;
        _log.LogInfo($"A hunter says {file}, {Vector3.Distance(head, player.Position):0} m away{(_voice == null ? ", but the game has no free voice" : "")}");
    }

    /// <summary>Shortly after a line has begun: does it really sound? If the game dropped it, it is played without the game's help.</summary>
    private static void CheckVoice()
    {
        if (_saying == null || Time.time < _checkVoice)
        {
            return;
        }

        var clip = _saying;
        _saying = null;
        var source = _voice == null ? null : _voice.Source1;
        var plays = source != null && source.isPlaying && source.clip == clip;
        _log.LogInfo(
            source == null
                ? "The line has no speaker"
                : $"The line plays: {plays}, volume {source.volume:0.00}, muted {source.mute}, behind walls {_voice!.OcclusionVolumeFactor:0.00}, culled {_voice.IsCulled}"
        );
        if (plays)
        {
            return;
        }

        if (_ownSpeaker == null)
        {
            _ownSpeaker = new GameObject("TheBrokerHunterVoice").AddComponent<AudioSource>();
            _ownSpeaker.spatialBlend = 1;
            _ownSpeaker.rolloffMode = AudioRolloffMode.Linear;
            _ownSpeaker.minDistance = 4;
            _ownSpeaker.maxDistance = 60;
        }

        _ownSpeaker.transform.position = _voiceAt;
        _ownSpeaker.volume = Mathf.Min(CallVoice.Gain(_menu.HunterVoiceVolume.Value), 1);
        _ownSpeaker.clip = clip;
        _ownSpeaker.Play();
        _log.LogInfo($"Said again on our own speaker: {_ownSpeaker.isPlaying}");
    }
}
