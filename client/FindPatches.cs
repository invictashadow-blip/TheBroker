using BepInEx.Logging;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;

namespace RedValuables.Client;

/// <summary>Notices when you find a red item: a search reveals it, or you pick it up from the floor or a shelf.</summary>
internal static class FindPatches
{
    private static readonly HashSet<string> Seen = [];
    private static Menu _menu = null!;
    private static FindSound _sound = null!;
    private static ManualLogSource _log = null!;

    public static void Enable(Menu menu, FindSound sound, ManualLogSource log)
    {
        _menu = menu;
        _sound = sound;
        _log = log;

        var preview = new System.Threading.Timer(_ => Play());
        menu.SoundVolume.SettingChanged += (_, _) => preview.Change(300, Timeout.Infinite);
        menu.SoundOn.SettingChanged += (_, _) => preview.Change(300, Timeout.Infinite);

        var harmony = new Harmony("com.invicta.thebroker");
        harmony.Patch(
            AccessTools.Method(typeof(Player), nameof(Player.InventoryControllerOnItemFound)),
            postfix: new HarmonyMethod(typeof(FindPatches), nameof(Found))
        );
        harmony.Patch(
            AccessTools.Method(typeof(Player), nameof(Player.OnItemAddedOrRemoved)),
            postfix: new HarmonyMethod(typeof(FindPatches), nameof(Moved))
        );
    }

    private static void Found(Player __instance, Item __0)
    {
        Handle(__instance, __0, true, "search");
    }

    private static void Moved(Player __instance, Item __0, bool __2)
    {
        // An item you already own leaves its old slot before it enters the new one, so it is known by then
        Handle(__instance, __0, __2, "pickup");
    }

    private static void Handle(Player player, Item item, bool isFind, string how)
    {
        try
        {
            if (item is null || player is null || !player.IsYourPlayer || !_menu.RedIds.Contains(item.StringTemplateId))
            {
                return;
            }

            // Taking a red from your stash in the hideout is not a find
            if (!Seen.Add(item.Id) || !isFind || player.TryCast<HideoutPlayer>() is not null)
            {
                return;
            }

            _log.LogInfo($"Contraband found by {how}: {item.StringTemplateId}");
            Play();
            HunterCalls.Found();
            LuckNews.Found();
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static void Play()
    {
        if (_menu.SoundOn.Value)
        {
            _sound.Play(_menu.SoundVolume.Value);
        }
    }
}
