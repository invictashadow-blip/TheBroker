using System.Reflection;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.UI.SessionEnd;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using JsonType;

namespace RedValuables.Client;

/// <summary>
/// Calls the hunters "Hunter" instead of the raiders they are built on: in the game's own kill list, and on the map of the
/// Field Tablet mod when that is installed, where they get a marker of their own.
/// </summary>
internal static class HunterPatches
{
    private const WildSpawnType Role = WildSpawnType.pmcBotBlackDiv;
    private const string RoleName = nameof(WildSpawnType.pmcBotBlackDiv);
    private const string VanillaKey = "ScavRole/BlackDivision";

    // The server adds the text for this key
    private const string HunterKey = "ScavRole/BrokerHunter";

    private const string Talbot = "Talbot";

    // The maps where these raiders are at home and keep their own name
    private static readonly string[] VanillaMaps = ["icebreaker", "terminal", "laboratory_dark"];
    private static ManualLogSource _log = null!;

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        var harmony = new Harmony("com.invicta.thebroker.hunters");
        harmony.Patch(
            AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted)),
            postfix: new HarmonyMethod(typeof(HunterPatches), nameof(RaidStarted))
        );
        harmony.Patch(
            AccessTools.Method(typeof(LocalGame), nameof(LocalGame.Create)),
            prefix: new HarmonyMethod(typeof(HunterPatches), nameof(RaidCreated))
        );
    }

    /// <summary>The list after the raid only knows the kind of bot. Talbot is one of the hunters for the game, but a boss for the player.</summary>
    public static void EnableKillList()
    {
        new Harmony("com.invicta.thebroker.killlist").Patch(
            AccessTools.Method(typeof(KillListVictim), nameof(KillListVictim.Show)),
            postfix: new HarmonyMethod(typeof(HunterPatches), nameof(VictimShown))
        );
    }

    private static void VictimShown(KillListVictim __instance, VictimStats victim)
    {
        try
        {
            if (victim?.Role != Role || victim.Name != Talbot)
            {
                return;
            }

            var hunter = LocalizationExtensions.Localized(HunterKey, "");
            var boss = LocalizationExtensions.Localized("ScavRole/Boss", "");
            foreach (var field in new[] { __instance._faction, __instance._status, __instance._level, __instance._name })
            {
                if (field != null && field.text is { Length: > 0 } text && text.Contains(hunter, StringComparison.OrdinalIgnoreCase))
                {
                    // The list writes the kinds in capitals
                    var capitals = text.Contains(hunter.ToUpperInvariant());
                    field.text = text.Replace(hunter, capitals ? boss.ToUpperInvariant() : boss, StringComparison.OrdinalIgnoreCase);
                    return;
                }
            }

            _log.LogWarning($"Talbot has no kind in the kill list: {__instance._name?.text} | {__instance._faction?.text} | {__instance._status?.text} | {__instance._level?.text}");
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    /// <summary>Returns false when the tablet is not there or does not look as expected; it then shows hunters as Scavs.</summary>
    public static bool EnableTablet()
    {
        var bots = AccessTools.TypeByName("FieldTablet.Bots");
        var isVanilla = bots?.GetMethod("IsVanilla", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, [typeof(string)]);
        var factionName = bots?.GetMethod("FactionName", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, [typeof(string)]);
        if (isVanilla?.ReturnType != typeof(bool) || factionName?.ReturnType != typeof(string))
        {
            return false;
        }

        var harmony = new Harmony("com.invicta.thebroker.tablet");
        harmony.Patch(factionName, prefix: new HarmonyMethod(typeof(HunterPatches), nameof(NameFaction)));
        harmony.Patch(isVanilla, prefix: new HarmonyMethod(typeof(HunterPatches), nameof(CheckVanilla)));
        try
        {
            // Its own description of a bot. Not public, so the patch is made to measure
            var classify = bots!.GetMethod("Classify", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, [typeof(Player)])!;
            harmony.Patch(classify, postfix: new HarmonyMethod(typeof(TabletBoss<>).MakeGenericType(classify.ReturnType).GetMethod("Classified")!));
        }
        catch (Exception ex)
        {
            _log.LogWarning($"Talbot shows as a hunter on the Field Tablet: {ex.Message}");
        }

        return true;
    }

    internal static bool IsHuntingGround(GameWorld? world) =>
        world is not null && !VanillaMaps.Contains(world.LocationId ?? "", StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The game takes the loot from the server's answer to the raid start, but the bosses from the map data it loaded in the menu.
    /// The hunters are only in that answer, so they are carried over here.
    /// </summary>
    private static void RaidCreated(LocationSettings.Location location, LocalRaidSettings raidSettings)
    {
        try
        {
            HunterCalls.Clear();
            var raid = raidSettings?.selectedLocation;
            if (location is null || raid is null || raid.Pointer == location.Pointer || VanillaMaps.Contains(location.Id ?? "", StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            // The menu data is used for more than one raid, so the squad of the last one has to go
            var waves = new List<BossLocationSpawn>();
            foreach (var wave in location.BossLocationSpawn ?? new Il2CppReferenceArray<BossLocationSpawn>(0))
            {
                if (wave is not null && wave.BossName != RoleName)
                {
                    waves.Add(wave);
                }
            }

            var others = waves.Count;
            var waiting = false;
            foreach (var wave in raid.BossLocationSpawn ?? new Il2CppReferenceArray<BossLocationSpawn>(0))
            {
                if (wave is null || wave.BossName != RoleName)
                {
                    continue;
                }

                if (HunterCalls.Hold(wave))
                {
                    waiting = true;
                }
                else
                {
                    waves.Add(wave);
                }
            }

            location.BossLocationSpawn = new Il2CppReferenceArray<BossLocationSpawn>(waves.ToArray());
            if (waves.Count == others && !waiting)
            {
                _log.LogInfo($"No hunters in this raid on {location.Id}");
                return;
            }

            // Who the hunters fight is part of the same answer
            if (raid.BotLocationModifier is not null)
            {
                location.BotLocationModifier = raid.BotLocationModifier;
            }

            if (!waiting)
            {
                _log.LogInfo($"Hunters join this raid on {location.Id}: {waves[^1].BossZone}");
            }
        }
        catch (Exception ex)
        {
            _log.LogError($"The hunters could not join the raid: {ex}");
        }
    }

    // The name stays set after the raid, so the kill list on the end screen has it too
    private static void RaidStarted(GameWorld __instance)
    {
        try
        {
            if (WildSpawnTypeExtension._spawnTypeSettings.TryGetValue(Role, out var settings))
            {
                settings.ScavRoleKey = IsHuntingGround(__instance) ? HunterKey : VanillaKey;
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static bool IsHunter(string? role)
    {
        try
        {
            return string.Equals(role, nameof(WildSpawnType.pmcBotBlackDiv), StringComparison.OrdinalIgnoreCase)
                && IsHuntingGround(Singleton<GameWorld>.Instance);
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
            return false;
        }
    }

    private static bool CheckVanilla(string __0, ref bool __result)
    {
        if (!IsHunter(__0))
        {
            return true;
        }

        __result = false;
        return false;
    }

    private static bool NameFaction(string __0, ref string __result)
    {
        if (!IsHunter(__0))
        {
            return true;
        }

        __result = "Hunter";
        return false;
    }
}

/// <summary>Talbot is a boss on the Field Tablet, with its marker for bosses and his name.</summary>
public static class TabletBoss<T>
    where T : struct
{
    public static void Classified(Player __0, ref T __result)
    {
        try
        {
            if (__0?.Profile?.Nickname != "Talbot" || __0.Profile.Info?.Settings?.Role != WildSpawnType.pmcBotBlackDiv)
            {
                return;
            }

            object known = __result;
            var kind = typeof(T).GetField("Kind")!;
            kind.SetValue(known, Enum.Parse(kind.FieldType, "Boss"));
            typeof(T).GetField("Type")!.SetValue(known, "Boss");
            __result = (T)known;
        }
        catch
        {
            // Then he stays a hunter there
        }
    }
}
