using BepInEx.Logging;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// Talbot's SIG Spear is black, with everything that sits on it. It uses the game's own models, which only come in coyote tan. The
/// same parts on any other rifle keep their colour.
/// </summary>
internal static class GunLook
{
    private const string Rifle = "18c5baac469c770f7bcc4f9e";
    private const string Prefix = "TheBroker_";
    private const string Copy = " (Instance)";
    private static readonly Color Shine = new(0.6f, 0.6f, 0.62f, 1);
    private static readonly Color Reflection = new(0.32f, 0.32f, 0.34f, 1);

    /// <summary>
    /// The tan parts: what their materials' names begin with, and the colour that turns that tan into a neutral black. Barrel, gas
    /// block, flash hider, hinge, light and foregrip are black already.
    /// </summary>
    private static readonly Dictionary<string, (string Material, Color Paint)> Parts = new()
    {
        [Rifle] = ("weapon_sig_mcx_spear", new Color(0.44f, 0.52f, 0.68f, 1)),
        ["652911675ae2ae97b80fdf3c"] = ("pistolgrip_ar15_sig_reduced_angle", new Color(0.43f, 0.47f, 0.61f, 1)),
        ["65293c7a17e14363030ad308"] = ("mag_ar10_lancer_l7_awm", new Color(0.39f, 0.43f, 0.53f, 1)),
        ["6529119424cbe3c74a05e5bb"] = ("reciever_mcx_sig_spear_upper", new Color(0.44f, 0.52f, 0.68f, 1)),
        ["6529109524cbe3c74a05e5b7"] = ("charge_spear_sig_spear_std", new Color(0.41f, 0.49f, 0.64f, 1)),
        ["652910ef50dc782999054b97"] = ("handguard_mcx_sig_spear_m_lok", new Color(0.35f, 0.39f, 0.45f, 1)),
        ["6567e751a715f85433025998"] = ("mount_all_sig_alpha4_ultralight_30mm", new Color(0.43f, 0.48f, 0.64f, 1)),
        ["6567e7681265c8a131069b0f"] = ("scope_30mm_sig_tango6t_1_6x24", new Color(0.52f, 0.59f, 0.72f, 1)),
        ["6529366450dc782999054ba0"] = ("stock_base_sig_low_profile_tube", new Color(0.46f, 0.56f, 0.7f, 1)),
        ["6529370c405a5f51dd023db8"] = ("stock_ar15_magpul_moe_sl_k_carbine", new Color(0.37f, 0.4f, 0.52f, 1)),
        ["652911e650dc782999054b9d"] = ("silencer_clutchlok_sig_slx68", new Color(0.47f, 0.53f, 0.66f, 1)),
    };

    /// <summary>
    /// The black copies of the game's materials, by the name of the original. A copy, because the game itself writes the heat of the
    /// handguard and the suppressor over anything that is only set on the model.
    /// </summary>
    private static readonly Dictionary<string, (Material From, Material Black)> Blacks = [];
    private static ManualLogSource _log = null!;
    private static bool _reported;

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        new Harmony("com.invicta.thebroker.gun").Patch(
            AccessTools.Method(typeof(ObjectsFactory), nameof(ObjectsFactory.AssembleMods)),
            prefix: new HarmonyMethod(typeof(GunLook), nameof(Paint))
        );
    }

    /// <summary>Whether this is Talbot's rifle or a painted part on it. Its icon has to be drawn anew then.</summary>
    public static bool IsBlack(Item? item)
    {
        return item is not null && Parts.ContainsKey(item.TemplateId.ToString()) && OnRifle(item);
    }

    private static bool OnRifle(Item item)
    {
        for (var depth = 0; item is not null && depth < 8; depth++)
        {
            if (item.TemplateId.ToString() == Rifle)
            {
                return true;
            }

            item = item.CurrentAddress?.Container?.ParentItem!;
        }

        return false;
    }

    /// <summary>
    /// The game puts every part together on its own, the rifle first. Models are used again, so one that was on Talbot's rifle gets
    /// its own colour back when it goes on another.
    /// </summary>
    private static void Paint(ContainerCollection collection, GameObject itemGameObject)
    {
        try
        {
            var item = collection?.TryCast<Item>();
            if (item is null || itemGameObject == null || !Parts.TryGetValue(item.TemplateId.ToString(), out var part))
            {
                return;
            }

            var black = OnRifle(item);
            var painted = 0;
            foreach (var renderer in itemGameObject.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                var changed = false;
                for (var i = 0; i < materials.Length; i++)
                {
                    if (materials[i] != null && (black ? Black(materials[i], part.Material, part.Paint) : Original(materials[i])) is { } other)
                    {
                        materials[i] = other;
                        changed = true;
                        painted++;
                    }
                }

                if (changed)
                {
                    renderer.sharedMaterials = materials;
                }
            }

            if (black && painted > 0 && !_reported)
            {
                _reported = true;
                _log.LogInfo($"Talbot's rifle is black, first part {part.Material}, {painted} painted");
            }
        }
        catch (Exception ex)
        {
            _log.LogError($"A part of Talbot's rifle has the wrong colour: {ex}");
        }
    }

    private static Material? Black(Material from, string start, Color paint)
    {
        var name = from.name.Replace(Copy, "");
        // The glass of the scope stays clear
        if (!name.StartsWith(start) || name.Contains("glass") || name.Contains("linza"))
        {
            return null;
        }

        if (Blacks.TryGetValue(name, out var known) && known.Black != null && known.From != null && known.From.Pointer == from.Pointer)
        {
            return known.Black;
        }

        var black = new Material(from) { name = Prefix + name };
        var colour = from.GetColor("_Color");
        black.SetColor("_Color", new Color(colour.r * paint.r, colour.g * paint.g, colour.b * paint.b, colour.a));
        black.SetColor("_SpecColor", Shine);
        black.SetColor("_ReflectColor", Reflection);
        Blacks[name] = (from, black);
        return black;
    }

    private static Material? Original(Material material)
    {
        var name = material.name.Replace(Copy, "");
        return name.StartsWith(Prefix) && Blacks.TryGetValue(name[Prefix.Length..], out var known) && known.From != null ? known.From : null;
    }
}
