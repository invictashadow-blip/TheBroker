using System.Text.Json;
using BepInEx.Logging;
using EFT;
using EFT.Interactive;
using EFT.Quests;
using HarmonyLib;
using SPTushonka.Common.Http;

namespace RedValuables.Client;

/// <summary>
/// Counts safes for The Broker's quests. The game has no such objective, so this raises the quest's own counter,
/// which the game then shows, saves and checks like any other.
/// </summary>
internal static class SafePatches
{
    private sealed record Goal(string Counter, int Count);

    private sealed record SafeInfo(HashSet<string> Safes, Dictionary<string, Goal> Quests, Dictionary<string, string> Bars);

    private static readonly HashSet<string> Opened = [];
    private static SafeInfo? _info;
    private static string _raid = "";
    private static ManualLogSource _log = null!;

    /// <summary>Objectives that get a progress bar although their target is 1, with the counter to show.</summary>
    public static Dictionary<string, string> Bars => Info?.Bars ?? [];

    private static SafeInfo? Info => _info ??= JsonSerializer.Deserialize<SafeInfo>(RequestHandler.PostJson("/redvaluables/safes", "{}"));

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        var harmony = new Harmony("com.invicta.thebroker.safes");
        var postfix = new HarmonyMethod(typeof(SafePatches), nameof(Interacted));
        harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.StartInteraction)), postfix: postfix);
        harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.ExecuteInteraction)), postfix: postfix);
    }

    private static void Interacted(Player __instance, WorldInteractiveObject __0, InteractionResult __1)
    {
        try
        {
            if (__instance is null || __0 is null || __1 is null || !__instance.IsYourPlayer || __1.InteractionType != EInteractionType.Open)
            {
                return;
            }

            var container = __0.TryCast<LootableContainer>();
            if (container is null || __instance.TryCast<HideoutPlayer>() is not null)
            {
                return;
            }

            var template = container.ItemOwner?.RootItem?.StringTemplateId ?? container.Template;
            if (Info is null || !Info.Safes.Contains(template))
            {
                return;
            }

            // Safe ids repeat between raids, so the list starts over with every raid
            var raid = __instance.GameWorld.GetInstanceID().ToString();
            if (raid != _raid)
            {
                _raid = raid;
                Opened.Clear();
            }

            if (Opened.Add(container.Id))
            {
                LuckNews.Opened(template);
                Count(__instance.Profile);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static void Count(Profile profile)
    {
        foreach (var quest in profile.QuestsData)
        {
            if (quest.Status != EQuestStatus.Started || !_info!.Quests.TryGetValue(quest.Id, out var goal))
            {
                continue;
            }

            if (profile.TaskConditionCounters.TryGetValue(new MongoID(goal.Counter), out var counter))
            {
                counter.Value = Math.Min(counter.Value + 1, goal.Count);
                _log.LogInfo($"Safe looted: {counter.Value} of {goal.Count}");
                return;
            }

            _log.LogWarning($"Safe looted, but the game has no counter {goal.Counter} for quest {quest.Id}");
        }
    }
}
