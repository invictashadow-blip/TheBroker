using BepInEx.Logging;
using EFT;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>Keeps The Broker out of the trader lists until Skier has introduced him. The game would show him with a lock.</summary>
internal static class HidePatches
{
    private static ManualLogSource _log = null!;

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        var harmony = new Harmony("com.invicta.thebroker.hide");
        // The row of traders on top of the trading screen. The card updates itself when its trader is unlocked, so he appears right away
        var card = new HarmonyMethod(typeof(HidePatches), nameof(AfterCard));
        harmony.Patch(AccessTools.Method(typeof(TraderCard), nameof(TraderCard.Show)), postfix: card);
        harmony.Patch(AccessTools.Method(typeof(TraderCard), nameof(TraderCard.UpdateView)), postfix: card);
        // The list of all traders, built again each time it opens
        harmony.Patch(AccessTools.Method(typeof(TraderPanel), nameof(TraderPanel.Show)), postfix: new HarmonyMethod(typeof(HidePatches), nameof(AfterPanel)));
    }

    private static void AfterCard(TraderCard __instance) => Apply(__instance, __instance._trader);

    private static void AfterPanel(TraderPanel __instance) => Apply(__instance, __instance._traderInfo);

    private static void Apply(Component view, Profile.TraderInfo? trader)
    {
        try
        {
            if (trader is not null && trader.Id == CallPatches.BrokerId)
            {
                view.gameObject.SetActive(trader.Unlocked);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }
}
