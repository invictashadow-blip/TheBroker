using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Common.Http;
using UnityEngine;
using INightVision = BSG.CameraEffects.INightVision;
using NightVision = BSG.CameraEffects.NightVision;

namespace RedValuables.Client;

/// <summary>
/// The hunters' goggles use the model of the normal GPNVG-18. Here they get their black finish, and their blue picture in the
/// hideout, where the game shows the same built-in green picture for every pair of goggles.
/// </summary>
internal static class GogglePatches
{
    private const string Goggles = "ef33ae29f5d286b2626e458d";
    private const string Normal = "5c0558060db834001b735271";
    private const string Painted = "nvg_l3_gpnvg-18_anvis";

    private const string LeaderGoggles = "cd8de4ab6e4cb9a870d030d2";
    private const string BrokerMask = "82b3af7410c8b3d9c05a6c9f";
    private const string LeaderMask = "8506ddf91d5a79049166daca";
    private const string Lenses = "glass";
    /// <summary>The part with the tubes. Its front lenses are only painted on, so coloured ones need a paint of their own.</summary>
    private const string Tubes = "nvg_l3_gpnvg-18_anvis_LOD0";
    private const string Clear = "No contraband signal in this raid";

    /// <summary>What to paint: the start of the material's name, the colour and the shine. No colour takes the paint off again.</summary>
    private sealed record Finish(string Material, Color? Paint = null, Color Shine = default, Color? Reflection = null, string? Picture = null, Finish? Also = null)
    {
        public MaterialPropertyBlock? Block;
    }

    private static readonly Dictionary<string, Finish> Finishes = new()
    {
        [Normal] = new(Painted, Also: new Finish(Lenses)),
        // The paint is sand coloured. More blue than red takes the yellow out of it, so what is left is a neutral black
        // Hunters blue, Talbot red: the lenses in front, the glass in front of the eyes and the glow
        [Goggles] = Black(
            new Color(0.17f, 0.19f, 0.28f, 1),
            "goggles_hunters.png",
            new Finish(Lenses, new Color(0.03f, 0.25f, 1, 1), new Color(0.15f, 0.4f, 1, 1), new Color(0.05f, 0.3f, 1, 1))
        ),
        [LeaderGoggles] = Black(
            new Color(0.17f, 0.17f, 0.2f, 1),
            "goggles_talbot.png",
            new Finish(Lenses, new Color(1, 0.05f, 0.03f, 1), new Color(1, 0.2f, 0.15f, 1), new Color(1, 0.08f, 0.05f, 1))
        ),
    };

    /// <summary>
    /// The black finish. The paint is sand coloured, so the black has more blue than red to take the yellow out of it. The part with the
    /// tubes has it in its picture already, together with the coloured lenses (mk_lenses.py).
    /// </summary>
    private static Finish Black(Color paint, string tubes, Finish lenses)
    {
        var shine = new Color(0.35f, 0.35f, 0.38f, 1);
        return new Finish(Painted, paint, shine, Also: new Finish(Tubes, Color.white, shine, Picture: tubes, Also: lenses));
    }

    /// <summary>The small light in the model that shines on the wearer's face while they are on. The first is the game's own.</summary>
    private static readonly Dictionary<string, Color> Glows = new()
    {
        [Normal] = new Color(0.2828f, 1, 0, 1),
        [Goggles] = new Color(0.1f, 0.35f, 1, 1),
        [LeaderGoggles] = new Color(1, 0.05f, 0.03f, 1),
    };
    private static ManualLogSource _log = null!;
    private static string _folder = "";
    private static Sprite? _green;
    private static bool _noGreen;
    /// <summary>The colour of the picture after it was set here. Any other one is the game's.</summary>
    private static Color _own;
    private static string? _worn;
    private static bool _off;
    private static bool _noHideout;
    private static float _nextLook;
    private static IntPtr _sensing;
    private static readonly HashSet<string> Reported = [];

    public static void Enable(string folder, ManualLogSource log)
    {
        _folder = folder;
        _log = log;
        var harmony = new Harmony("com.invicta.thebroker.goggles");
        harmony.Patch(
            AccessTools.Method(typeof(ObjectsFactory), nameof(ObjectsFactory.AssembleMods)),
            prefix: new HarmonyMethod(typeof(GogglePatches), nameof(Paint))
        );
        harmony.Patch(
            AccessTools.Method(typeof(IconsHash), nameof(IconsHash.GetItemHash)),
            postfix: new HarmonyMethod(typeof(GogglePatches), nameof(OwnIcon))
        );
        harmony.Patch(
            AccessTools.Method(typeof(PlayerCameraController), nameof(PlayerCameraController.OnNightVisionChanged)),
            postfix: new HarmonyMethod(typeof(GogglePatches), nameof(Sense))
        );
        harmony.Patch(
            AccessTools.Method(typeof(BaseNotificationView), nameof(BaseNotificationView.Init)),
            postfix: new HarmonyMethod(typeof(GogglePatches), nameof(GreenMark))
        );
    }

    /// <summary>Models are used again for the next pair, so a normal one has to lose the black finish here as well.</summary>
    private static void Paint(ContainerCollection collection, GameObject itemGameObject)
    {
        try
        {
            var id = collection?.TryCast<Item>()?.TemplateId.ToString();
            if (id is null || itemGameObject == null || !Finishes.TryGetValue(id, out var finish))
            {
                return;
            }

            var painted = Cover(finish, itemGameObject);
            var lights = itemGameObject.GetComponentsInChildren<Light>(true);
            foreach (var light in lights)
            {
                light.color = Glows[id];
            }

            if (finish.Block is not null && Reported.Add(id))
            {
                _log.LogInfo($"Painted {id}, {painted} parts and {lights.Length} lights");
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static int Cover(Finish finish, GameObject model)
    {
        if (finish.Paint is { } colour && finish.Block is null)
        {
            finish.Block = new MaterialPropertyBlock();
            finish.Block.SetColor("_Color", colour);
            finish.Block.SetColor("_SpecColor", finish.Shine);
            if (finish.Reflection is { } reflection)
            {
                finish.Block.SetColor("_ReflectColor", reflection);
            }

            if (finish.Picture is { } picture)
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave };
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(Path.Combine(_folder, picture))))
                {
                    throw new InvalidDataException($"{picture} is not a picture");
                }

                finish.Block.SetTexture("_MainTex", texture);
            }
        }

        var painted = 0;
        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            var materials = renderer.sharedMaterials;
            for (var i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null && materials[i].name.StartsWith(finish.Material))
                {
                    renderer.SetPropertyBlock(finish.Block, i);
                    painted++;
                }
            }
        }

        return painted + (finish.Also is { } also ? Cover(also, model) : 0);
    }

    // The Broker's crates that looked like ordinary boxes of the game in 1.0.0
    private static readonly HashSet<string> NewCrates =
    [
        "63bfb8b1de1a9bd0e42336e4", // Figurine Pack
        "0a0e7969862fa5b33b90e031", // Secret Document
        "0ea015aace1eb3f35e681637", // Figurine Crate
        "9be8cc01f62561f747ddfce7", // Ammo Crate
        "c790bdc9a1b938f808696f24", // Stim Crate
        "195f539357645a3e7bb1fc4c", // Labs Crate
        "e6ad5a46980f5b6db83c77d4", // Medic Crate
        "cf11e5228503442c1661efef", // Keycard Crate
        "62ca2eefb21d0f46ef0c3bac", // Climber Crate
        "e59ed05eb9886eb55088194a", // LEDX Crate
        "2bd0317a39c00068e9b412c8", // Unit ledger, a green notebook in the first test builds
    ];

    /// <summary>The game keeps the pictures of items it has drawn once. Without this it would go on showing the sand coloured one.</summary>
    private static void OwnIcon(Item item, ref int __result)
    {
        try
        {
            if (Shows(item, 0) is { } id)
            {
                // Each finish needs a number of its own, and a new one when it changes: the hunters' lenses were not blue in 1.0.0
                __result ^= 0x29B1AC + (id == Goggles ? 0x1210 : 0x930);
            }
            else if (item?.TemplateId.ToString() is BrokerMask or LeaderMask)
            {
                // Both were other masks up to 1.0.1, and the game would go on showing those
                __result ^= item.TemplateId.ToString() == BrokerMask ? 0x29C012 : 0x29C021;
            }
            else if (GunLook.IsBlack(item))
            {
                // Coyote tan up to 1.0.1
                __result ^= 0x2B1031;
            }
            else if (item is not null && NewCrates.Contains(item.TemplateId.ToString()))
            {
                // The Secret Document's look changed once more during testing
                __result ^= item.TemplateId.ToString() == "0a0e7969862fa5b33b90e031" ? 0x2A1012 : 0x2A1011;
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    // The painted item itself, or a helmet it is mounted on
    private static string? Shows(Item? item, int depth)
    {
        if (item is null || depth > 3)
        {
            return null;
        }

        var id = item.TemplateId.ToString();
        if (id is Goggles or LeaderGoggles)
        {
            return id;
        }

        if (item.TryCast<Weapon>() is not null || item.TryCast<CompoundItem>()?.Slots is not { } slots)
        {
            return null;
        }

        foreach (var slot in slots)
        {
            if (Shows(slot?.ContainedItem, depth + 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Talbot's goggles find contraband: each time they are switched on in a raid, they tell whether there is any.</summary>
    private static void Sense(PlayerCameraController __instance)
    {
        try
        {
            var player = __instance.Player;
            if (player?.TryCast<HideoutPlayer>() is { } resident)
            {
                // The game has just put its own green picture there
                Recolour(resident);
            }

            var worn = player?.NightVisionObserver?.GetItemComponent();
            var on = worn?.Item?.TemplateId.ToString() == LeaderGoggles && worn.Togglable?.On == true;
            // In a new raid they may still be on from the last one
            var sensing = on ? player!.Pointer : IntPtr.Zero;
            if (sensing == _sensing)
            {
                return;
            }

            _sensing = sensing;
            if (!on || !player!.IsYourPlayer || player.TryCast<HideoutPlayer>() is not null)
            {
                return;
            }

            var found = int.Parse(RequestHandler.PostJson("/redvaluables/signal", "{}")) > 0
                || Singleton<GameWorld>.Instance is { } world && HunterCalls.OnBots(world, false);
            _log.LogInfo($"Talbot's goggles: contraband in this raid: {found}");
            NotificationManager.DisplayWarningNotification(
                found ? "Contraband signal: there is contraband in this raid" : Clear,
                ENotificationDurationType.Long
            );
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    /// <summary>
    /// A warning always has the game's red mark. For "no contraband" it gets a green one, which is the same picture with red and green
    /// swapped. The next message in the same place sets its own picture again.
    /// </summary>
    private static void GreenMark(BaseNotificationView __instance, Notification notification)
    {
        try
        {
            if (_noGreen || notification?.Description != Clear || __instance._icon == null || __instance._icon.sprite is not { } red || red == null)
            {
                return;
            }

            if (_green == null)
            {
                _green = Swapped(red);
            }

            __instance._icon.sprite = _green;
        }
        catch (Exception ex)
        {
            _noGreen = true;
            _log.LogError($"The mark for no contraband stays red: {ex}");
        }
    }

    private static Sprite Swapped(Sprite red)
    {
        var from = red.texture;
        var area = red.textureRect;
        var (width, height) = ((int)area.width, (int)area.height);
        // The game's pictures cannot be read directly, only what has been drawn from them
        var drawn = RenderTexture.GetTemporary(from.width, from.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var before = RenderTexture.active;
        var copy = new Texture2D(width, height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        try
        {
            Graphics.Blit(from, drawn);
            RenderTexture.active = drawn;
            copy.ReadPixels(new Rect(area.x, area.y, width, height), 0, 0, false);
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(drawn);
        }

        var pixels = copy.GetPixels32();
        for (var i = 0; i < pixels.Length; i++)
        {
            var pixel = pixels[i];
            (pixel.r, pixel.g) = (pixel.g, pixel.r);
            pixels[i] = pixel;
        }

        copy.SetPixels32(pixels);
        copy.Apply(false);
        var green = Sprite.Create(copy, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), red.pixelsPerUnit);
        green.hideFlags = HideFlags.HideAndDontSave;
        _log.LogInfo($"Green mark made from {red.name}, {width} x {height} of {from.width} x {from.height}");
        return green;
    }

    /// <summary>
    /// The hideout shows the same built-in green picture for every pair, so there the picture of the pair in the slot is put in its
    /// place. And nobody looks at a screen through night vision: while The Broker is on the laptop the picture is off. The goggles
    /// themselves stay switched on, so it comes back when the call is over.
    /// </summary>
    public static void Tick()
    {
        if (_noHideout || Time.unscaledTime < _nextLook)
        {
            return;
        }

        _nextLook = Time.unscaledTime + 0.1f;
        try
        {
            if (Singleton<GameWorld>.Instance?.MainPlayer is not { } main || main == null || main.TryCast<HideoutPlayer>() is not { } player)
            {
                // The menu or a raid
                _off = false;
                return;
            }

            if (Vision() is not { Enabled: true } vision)
            {
                return;
            }

            Recolour(player);
            if (vision.InProcessSwitching)
            {
                return;
            }

            if (CallPatches.InCall && vision.On)
            {
                vision.StartSwitch(false);
                _off = true;
                _log.LogInfo("Night vision is off during the call");
            }
            else if (!CallPatches.InCall && _off)
            {
                _off = false;
                if (!vision.On && player.NightVisionActive)
                {
                    vision.StartSwitch(true);
                    _log.LogInfo("Night vision is back on after the call");
                }
            }
        }
        catch (Exception ex)
        {
            _noHideout = true;
            _log.LogError($"Night vision in the hideout stays as the game shows it: {ex}");
        }
    }

    /// <summary>
    /// The night vision of the camera, found the way the game finds it. It is not always the same kind of thing: with the newer
    /// cameras it is no longer an object in the scene.
    /// </summary>
    private static INightVision? Vision() => CameraManager.Instance?.EffectsController?.NightVision;

    /// <summary>Puts the real picture of the pair in the slot over the one the hideout has for all of them.</summary>
    private static void Recolour(HideoutPlayer player)
    {
        // What sits in the slot. In the hideout the part the game itself uses is always the built-in night vision
        var worn = player.NightVisionObserver?.GetItemComponent();
        var id = worn?.Item?.TemplateId.ToString();
        var ours = id is Goggles or LeaderGoggles;
        if (id != _worn)
        {
            _worn = id;
            _own = default;
        }

        if (ours && Vision() is { Enabled: true, On: true } vision && Shown(vision) != _own)
        {
            vision.ApplyTemplate(worn!.Template);
            _own = Shown(vision);
        }

        if (Reported.Add($"hideout {id} {player.NightVisionActive}"))
        {
            _log.LogInfo($"In the hideout: goggles {id ?? "none"}, on: {player.NightVisionActive}, picture on: {Vision()?.On}, colour: {(Vision() is { } now ? Shown(now).ToString() : "none")}");
        }
    }

    /// <summary>The colour of the picture right now. Clear if the camera is of a kind that is not known here.</summary>
    private static Color Shown(INightVision vision)
    {
        var camera = vision.Cast<Il2CppSystem.Object>();
        return camera.TryCast<NightVisionController>() is { } modern ? modern._color
            : camera.TryCast<NightVision>() is { } old ? old.Color
            : new Color(0, 0, 0, Time.unscaledTime);
    }
}
