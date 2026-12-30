using BepInEx.Logging;
using EFT;
using EFT.UI;
using HarmonyLib;

namespace RedValuables.Client;

/// <summary>The game only draws a progress bar for a target of 2 or more. The Broker's objectives for one boss get theirs here.</summary>
internal static class BarPatches
{
    private static ManualLogSource _log = null!;

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        var harmony = new Harmony("com.invicta.thebroker.bars");
        var postfix = new HarmonyMethod(typeof(BarPatches), nameof(ShowBar));
        harmony.Patch(AccessTools.Method(typeof(QuestObjectiveView), nameof(QuestObjectiveView.Show)), postfix: postfix);
        harmony.Patch(AccessTools.Method(typeof(QuestObjectiveView), nameof(QuestObjectiveView.OnConditionChanged)), postfix: postfix);
    }

    private static void ShowBar(QuestObjectiveView __instance)
    {
        try
        {
            var condition = __instance?.Condition;
            if (condition is null || !SafePatches.Bars.TryGetValue(condition.id.ToString(), out var id))
            {
                return;
            }

            var value = 0;
            if (__instance!.Profile?.TaskConditionCounters?.TryGetValue(new MongoID(id), out var counter) == true)
            {
                value = counter.Value;
            }

            // Once it is done the game shows its own check mark
            if (value >= 1 || __instance._doneIcon?.gameObject.activeSelf == true)
            {
                return;
            }

            __instance._progressBlock.SetActive(true);
            __instance._progress.fillAmount = 0;
            __instance._counter.gameObject.SetActive(true);
            __instance._counter.text = "0/1";
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }
}
