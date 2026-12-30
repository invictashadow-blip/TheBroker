using BepInEx.Logging;
using ChatShared;
using EFT;
using EFT.Dialogs;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// The Visit button on The Broker's trader page. The game only offers it for traders who can be visited in their own room,
/// so here it answers his waiting call on the hideout laptop, the same way the button in the messenger does.
/// </summary>
internal static class VisitPatches
{
    private static ManualLogSource _log = null!;
    private static TraderScreensGroup? _page;
    private static bool _shown;
    private static float _next;

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        var harmony = new Harmony("com.invicta.thebroker.visit");
        // The click first: a button that is lit has to work
        harmony.Patch(
            AccessTools.Method(typeof(TraderScreensGroup), nameof(TraderScreensGroup.StartDialogue)),
            prefix: new HarmonyMethod(typeof(VisitPatches), nameof(BeforeVisit))
        );
        harmony.Patch(
            AccessTools.Method(typeof(TraderScreensGroup), nameof(TraderScreensGroup.SelectTrader)),
            postfix: new HarmonyMethod(typeof(VisitPatches), nameof(AfterSelect))
        );
    }

    private static bool IsBroker(TraderScreensGroup page) => page.Trader is { } trader && trader.Id == CallPatches.BrokerId;

    private static bool IsCalling() => DialogInvitationMessagesStorage.Instance.TraderHasMessageData(CallPatches.BrokerId);

    private static void AfterSelect(TraderScreensGroup __instance)
    {
        try
        {
            _page = null;
            if (IsBroker(__instance))
            {
                _page = __instance;
                Light(IsCalling());
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static void Light(bool calling)
    {
        _shown = calling;
        _page!._dialogueStartButton.Init(calling, calling);
    }

    /// <summary>A call can come in while his page is open, for example right after a task is handed in there.</summary>
    public static void Tick()
    {
        if (_page is null || Time.unscaledTime < _next)
        {
            return;
        }

        _next = Time.unscaledTime + .5f;
        try
        {
            if (_page == null || !_page.gameObject.activeInHierarchy)
            {
                _page = null;
                return;
            }

            if (IsCalling() != _shown)
            {
                Light(!_shown);
            }
        }
        catch (Exception ex)
        {
            _page = null;
            _log.LogError(ex);
        }
    }

    private static bool BeforeVisit(TraderScreensGroup __instance)
    {
        try
        {
            if (!IsBroker(__instance))
            {
                return true;
            }

            // He has no room of his own to visit, so the game's own way would lead nowhere
            if (IsCalling() && TarkovApplication.Exist(out var app) && app._menuOperation is { } menu)
            {
                _log.LogInfo("Visiting The Broker on the hideout laptop");
                menu.OpenHideoutAtDialogueSync(EDialogEntryPoint.ViaNotebook);
            }
        }
        catch (Exception ex)
        {
            _log.LogError($"Visit did not work, the button in the messenger still does: {ex}");
        }

        return false;
    }
}
