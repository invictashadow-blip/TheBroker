using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.Quests;
using EFT.UI;
using EFT.UI.Quests;
using HarmonyLib;

namespace RedValuables.Client;

/// <summary>
/// The story page only shows finished objectives after a click on "show all", which then lists those of every part.
/// In our chapter the finished ones of the running part stay in the list, with their check mark, and those of older parts never do.
/// </summary>
internal static class ObjectivePatches
{
    private const string Chapter = "902452c1a187b79f06024d8d";
    /// <summary>The folders of part 4: the bunker post on Reserve and the extract in The Lab.</summary>
    private static readonly string[] Papers = ["0d870b0fb837da37d9aff159", "50e7840b5e049a8bfad13767"];
    private static ManualLogSource _log = null!;

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        new Harmony("com.invicta.thebroker.objectives").Patch(
            AccessTools.Method(typeof(MainQuestTaskListView), nameof(MainQuestTaskListView.IsPrimary)),
            postfix: new HarmonyMethod(typeof(ObjectivePatches), nameof(AfterIsPrimary))
        );
        new Harmony("com.invicta.thebroker.objectives.done").Patch(
            AccessTools.Method(typeof(MainQuest), nameof(MainQuest.IsConditionDone)),
            postfix: new HarmonyMethod(typeof(ObjectivePatches), nameof(AfterIsConditionDone))
        );
        var harmony = new Harmony("com.invicta.thebroker.objectives.carried");
        var postfix = new HarmonyMethod(typeof(ObjectivePatches), nameof(ShowCarried));
        harmony.Patch(AccessTools.Method(typeof(QuestObjectiveView), nameof(QuestObjectiveView.Show)), postfix: postfix);
        harmony.Patch(AccessTools.Method(typeof(QuestObjectiveView), nameof(QuestObjectiveView.OnConditionChanged)), postfix: postfix);
        new Harmony("com.invicta.thebroker.objectives.papers").Patch(
            AccessTools.Method(typeof(Profile), nameof(Profile.SetCompletableItemValue)),
            prefix: new HarmonyMethod(typeof(ObjectivePatches), nameof(CountFound))
        );
    }

    /// <summary>
    /// A finished part shows up in red, as if it had been missed, when the game does not count its objective as done. It leaves crafted
    /// things out, and it remembers the last value of an objective, which for a call and the wait before it can be from before the call.
    /// Our parts only finish with everything done.
    /// </summary>
    private static void AfterIsConditionDone(MainQuest __instance, ref bool __result)
    {
        try
        {
            if (!__result && __instance?.QuestStatus == EQuestStatus.Success && __instance.Chapter?.Id == Chapter)
            {
                __result = true;
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    /// <summary>The game first notes that a folder was found, and only ticks its objective once it has been read. Ours count when they are found.</summary>
    private static void CountFound(MongoID completableItem, ref bool completed)
    {
        try
        {
            if (!completed && Papers.Contains(completableItem.ToString()))
            {
                completed = true;
                _log.LogInfo("A folder of the story is found, its step is done");
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    /// <summary>
    /// The ledger and the tags only count once they are handed over. As soon as the player has them, the line says what to do next.
    /// It is only the text, so whoever loses them gets the old line back.
    /// </summary>
    private static void ShowCarried(QuestObjectiveView __instance)
    {
        try
        {
            if (__instance?.Condition?.TryCast<ConditionHandoverItem>() is not { } condition || __instance._description is not { } line)
            {
                return;
            }

            var key = condition.id.ToString();
            var carried = $"{key}_carried".Localized();
            if (carried == $"{key}_carried" || __instance._doneIcon?.gameObject.activeSelf == true)
            {
                return;
            }

            var player = Singleton<GameWorld>.Instance?.MainPlayer;
            var raid = player != null && player.TryCast<HideoutPlayer>() is null;
            var inventory = raid ? player!.InventoryController.Inventory : __instance.Profile?.Inventory;
            if (inventory is null)
            {
                return;
            }

            var items = new Il2CppSystem.Collections.Generic.List<Item>();
            inventory.GetPlayerItemsNonAlloc(items, raid ? EPlayerItems.Equipment : EPlayerItems.Equipment | EPlayerItems.Stash);
            var has = 0;
            for (var i = 0; i < items.Count; i++)
            {
                if (condition.target.Contains(items[i].StringTemplateId))
                {
                    has++;
                }
            }

            var enough = has >= condition.value;
            line.text = (enough ? raid ? $"{key}_carried" : $"{key}_stash" : key).Localized();
            // The small line below: what to do after the raid, and the reward as before
            if (__instance.GetComponentInParent<MainQuestTaskView>()?._descriptionField is { } small)
            {
                var hint = $"{key}_hint".Localized();
                var reward = hint.IndexOf('\n');
                small.text = enough && raid ? $"{key}_carried_hint".Localized() + (reward < 0 ? "" : hint[reward..]) : hint;
            }
        }
        catch (Exception ex)
        {
            _log.LogError($"The next step for something to hand over is not shown: {ex}");
        }
    }

    private static void AfterIsPrimary(MainQuest quest, ref bool __result)
    {
        try
        {
            if (quest?.Chapter?.Id != Chapter)
            {
                return;
            }

            // The game also keeps whatever has not been marked as read, so old calls would pile up below the running part
            __result = quest.QuestStatus switch
            {
                EQuestStatus.Started or EQuestStatus.AvailableForFinish => true,
                EQuestStatus.Success => false,
                _ => __result,
            };
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }
}
