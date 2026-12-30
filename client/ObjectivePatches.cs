using BepInEx.Logging;
using EFT.Quests;
using EFT.UI.Quests;
using HarmonyLib;

namespace RedValuables.Client;

/// <summary>
/// The story page only shows finished objectives after a click on "show all", which then lists those of every part.
/// In our chapter the finished ones of the running part stay in the list, with their check mark.
/// </summary>
internal static class ObjectivePatches
{
    private const string Chapter = "902452c1a187b79f06024d8d";
    private static ManualLogSource _log = null!;

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        new Harmony("com.invicta.thebroker.objectives").Patch(
            AccessTools.Method(typeof(MainQuestTaskListView), nameof(MainQuestTaskListView.IsPrimary)),
            postfix: new HarmonyMethod(typeof(ObjectivePatches), nameof(AfterIsPrimary))
        );
        new Harmony("com.invicta.thebroker.objectives.done").Patch(
            AccessTools.Method(typeof(MainQuestTaskView), nameof(MainQuestTaskView.Show)),
            prefix: new HarmonyMethod(typeof(ObjectivePatches), nameof(BeforeShow))
        );
    }

    /// <summary>
    /// A finished part whose objective is not on the game's list of finished ones shows up in red, as if it had failed. The game
    /// leaves crafted things off that list. Our parts only finish with everything done.
    /// </summary>
    private static void BeforeShow(MainQuest quest, Condition condition)
    {
        try
        {
            if (quest?.QuestStatus == EQuestStatus.Success && quest.Chapter?.Id == Chapter && condition is not null && !quest.CompletedConditions.Contains(condition))
            {
                quest.CompletedConditions.Add(condition);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static void AfterIsPrimary(MainQuest quest, ref bool __result)
    {
        try
        {
            if (!__result && quest?.QuestStatus is EQuestStatus.Started or EQuestStatus.AvailableForFinish && quest?.Chapter?.Id == Chapter)
            {
                __result = true;
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }
}
