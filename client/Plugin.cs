using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace RedValuables.Client;

[BepInPlugin("com.invicta.thebroker", "invictashadow-TheBroker", "1.1.0")]
[BepInDependency("com.sptushonka.core")]
[BepInDependency("com.pappysmokepole.fieldtablet", BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BasePlugin
{
    public override void Load()
    {
        var menu = new Menu(Config, Log);
        menu.SendSoon();
        LuckNews.Enable(Log);

        try
        {
            var folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!;
            var sound = new FindSound(Path.Combine(folder, "red_found.wav"), Log);
            FindPatches.Enable(menu, sound, Log);
        }
        catch (Exception ex)
        {
            Log.LogError($"The find sound is off, everything else works: {ex}");
        }

        try
        {
            SafePatches.Enable(Log);
        }
        catch (Exception ex)
        {
            Log.LogError($"Looted safes are not counted for quests, everything else works: {ex}");
        }

        try
        {
            BarPatches.Enable(Log);
        }
        catch (Exception ex)
        {
            Log.LogError($"Objectives with one boss show no progress bar, everything else works: {ex}");
        }

        try
        {
            ObjectivePatches.Enable(Log);
        }
        catch (Exception ex)
        {
            Log.LogError($"Finished objectives of the story vanish from its page, everything else works: {ex}");
        }

        try
        {
            HidePatches.Enable(Log);
        }
        catch (Exception ex)
        {
            Log.LogError($"The Broker shows with a lock before Skier introduces him, everything else works: {ex}");
        }

        try
        {
            HunterPatches.Enable(Log);
            HunterPatches.EnableKillList();
            if (HunterPatches.EnableTablet())
            {
                Log.LogInfo("Hunters get their own marker on the Field Tablet");
            }
        }
        catch (Exception ex)
        {
            Log.LogError($"Hunters show under the game's own name, everything else works: {ex}");
        }

        try
        {
            GogglePatches.Enable(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, Log);
            GunLook.Enable(Log);
        }
        catch (Exception ex)
        {
            Log.LogError($"The hunters' goggles look like normal ones: {ex}");
        }

        try
        {
            StalkPatches.Enable(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, menu, Log);
        }
        catch (Exception ex)
        {
            Log.LogError($"The hunters stay near their start, everything else works: {ex}");
        }

        try
        {
            CallPatches.Enable(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, menu, Log);
            CallPatches.AddTraderType();
            AddComponent<CallScreen>();
        }
        catch (Exception ex)
        {
            Log.LogError($"The Broker's calls may not work, everything else does: {ex}");
        }

        try
        {
            Portrait.Enable(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, Log);
            MenuPicture.Enable(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, Config, Log);
            VisitPatches.Enable(Log);
        }
        catch (Exception ex)
        {
            Log.LogError($"Visit on The Broker's page stays off, the messenger still works: {ex}");
        }

        try
        {
            CallPatches.HidePopup();
        }
        catch (Exception ex)
        {
            Log.LogError($"The call ends with a popup too many, everything else works: {ex}");
        }
    }
}
