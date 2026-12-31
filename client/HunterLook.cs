using System.Runtime.InteropServices;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.Visual;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// The hunters are ghosts: all black, without a patch, a number or a logo. The game's own clothes are repainted while it runs, so
/// nothing of the game has to come with the mod, and everybody else who wears them keeps the normal look. After the story the player
/// can wear them as well.
/// </summary>
internal static class HunterLook
{
    /// <summary>
    /// The painted pictures are kept bright and the material makes them dark again. In a dark picture the compression would leave
    /// only a handful of shades.
    /// </summary>
    private const float Bright = 5;

    private readonly record struct Box(int X, int Y, int HalfWidth, int HalfHeight);

    /// <summary>The clothes and vests to paint, and where their marks are: on a picture of 1024 pixels, counted from the top.</summary>
    private static readonly Dictionary<string, Box[]> Clothes = new()
    {
        // Black Division's shield, the number of the operator, the maker of the jacket
        ["Top_BD_Operator_04"] = [new(187, 509, 44, 50), new(27, 352, 34, 60), new(168, 406, 28, 20)],
        ["Top_BD_Team_Leader_01"] = [new(656, 480, 40, 50), new(389, 464, 52, 34)],
        ["Pants_BD_Operator_04"] = [],
        ["Warbelt_BD_Operator_04"] = [],
        ["Pants_BD_Team_Leader_01"] = [],
        ["Warbelt_BD_Team_Leader_01"] = [],
        ["item_equipment_armor_BD4_firstspear"] = [],
        // The word on the collar
        ["item_equipment_armor_BD4_firstspear_items_1"] = [new(379, 230, 80, 30), new(680, 667, 28, 80)],
        ["item_equipment_armor_BD4_firstspear_items_2"] = [],
        ["item_equipment_armor_BD1_spiritus"] = [],
        ["item_equipment_armor_BD1_spiritus_pouches"] = [],
        // The maker of the gloves
        ["Hands_bear_ops_windshirt_black"] = [new(709, 533, 50, 32), new(264, 798, 50, 32)],
        // The shield and the numbers
        ["Hands_BP_BD_Set2"] = [new(711, 695, 45, 40), new(585, 722, 48, 34), new(935, 485, 30, 36)],
    };

    /// <summary>
    /// The same clothes as a reward for the player (Wardrobe.cs on the server), with the sleeves for the view in first person. A vest is
    /// not part of an outfit and keeps its look. The sleeves also belong to outfits of the game, so they only turn black under our jackets.
    /// </summary>
    private static readonly string[] Jackets = ["Top_BD_Operator_04", "Top_BD_Team_Leader_01"];
    private static readonly string[] Trousers = ["Pants_BD_Operator_04", "Warbelt_BD_Operator_04", "Pants_BD_Team_Leader_01", "Warbelt_BD_Team_Leader_01"];
    private static readonly string[] Sleeves = ["Hands_bear_ops_windshirt_black", "Hands_BP_BD_Set2"];

    private const string Prefix = "TheBroker_";

    /// <summary>One picture of a piece of clothing, on its way to black.</summary>
    private sealed record Sheet(string Property, bool Linear, Action<byte[], int, int> Change);

    /// <summary>Somebody to dress. A hunter with everything he has on, or the player's body in a raid, the hideout or the menu.</summary>
    private sealed record Wearer(Component Body, bool Hunter);

    /// <summary>Finished ones by name. Null while there was a problem with it, then the clothes stay as they are.</summary>
    private static readonly Dictionary<string, Material?> Painted = [];
    private static readonly List<Wearer> Waiting = [];
    private static ManualLogSource _log = null!;

    // The piece that is being painted, one small step per frame
    private static string? _name;
    private static Material? _material;
    private static readonly Queue<Sheet> Sheets = new();
    private static Task<byte[]>? _work;
    private static Texture? _from;
    private static Texture2D? _texture;

    public static void Enable(ManualLogSource log)
    {
        _log = log;
        new Harmony("com.invicta.thebroker.look").Patch(
            AccessTools.Method(typeof(LoddedSkin), nameof(LoddedSkin.Init)),
            postfix: new HarmonyMethod(typeof(HunterLook), nameof(Dressed))
        );
    }

    public static void Wear(Player player) => Waiting.Add(new Wearer(player, true));

    /// <summary>A body has got a new piece of clothing. Whose body it is only gets checked afterwards, when the game is done with it.</summary>
    private static void Dressed(PlayerBody playerBody)
    {
        try
        {
            if (playerBody != null && !Waiting.Exists(wearer => wearer.Body.Pointer == playerBody.Pointer))
            {
                Waiting.Add(new Wearer(playerBody, false));
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    /// <summary>Called every frame. Paints one piece at a time in small steps, so the game does not stop for it.</summary>
    public static void Step()
    {
        if (_name is not null)
        {
            try
            {
                Paint();
            }
            catch (Exception ex)
            {
                _log.LogError($"{_name} keeps its colours: {ex}");
                Stop();
            }

            return;
        }

        while (Waiting.Count > 0 && _name is null)
        {
            var wearer = Waiting[0];
            try
            {
                // Black Division wears these clothes as well and has to keep its look. In the menu a body belongs to nobody
                var owner = wearer.Hunter || wearer.Body == null ? null : wearer.Body.GetComponentInParent<Player>(true);
                if (owner != null && Singleton<GameWorld>.Instance?.MainPlayer == null)
                {
                    // Too early to tell whether this is the player
                    return;
                }

                if (wearer.Body == null || (owner != null && !owner.IsYourPlayer && owner.TryCast<HideoutPlayer>() is null) || Dress(wearer))
                {
                    Waiting.RemoveAt(0);
                }
            }
            catch (Exception ex)
            {
                Waiting.Remove(wearer);
                _log.LogError($"Somebody keeps the clothes of Black Division: {ex}");
            }
        }
    }

    /// <summary>False while a piece of it still has to be painted.</summary>
    private static bool Dress(Wearer wearer)
    {
        var renderers = wearer.Body.GetComponentsInChildren<Renderer>(true);
        Func<string, bool> wanted = _ => true;
        if (!wearer.Hunter)
        {
            var jacket = renderers.Any(renderer => renderer.sharedMaterials.Any(material => material != null && Jackets.Any(name => material.name.Contains(name))));
            wanted = name => Jackets.Contains(name) || Trousers.Contains(name) || (jacket && Sleeves.Contains(name));
        }

        foreach (var renderer in renderers)
        {
            foreach (var material in renderer.sharedMaterials)
            {
                if (material != null && Name(material) is { } name && wanted(name) && !Painted.ContainsKey(name))
                {
                    Painted[name] = null;
                    Start(material, name);
                    return false;
                }
            }
        }

        var parts = 0;
        foreach (var renderer in renderers)
        {
            var materials = renderer.sharedMaterials;
            var changed = false;
            for (var i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null && Name(materials[i]) is { } name && wanted(name) && Painted[name] is { } black && black != null)
                {
                    materials[i] = black;
                    changed = true;
                    parts++;
                }
            }

            if (changed)
            {
                renderer.sharedMaterials = materials;
            }
        }

        if (parts > 0)
        {
            _log.LogInfo($"{(wearer.Hunter ? "A hunter" : "The player")} wears black, {parts} parts painted");
        }

        return true;
    }

    // The game sometimes gives a player a copy, whose name ends in " (Instance)". Already painted ones have a name of their own
    private static string? Name(Material material)
    {
        var name = material.name;
        var end = name.IndexOf(" (", StringComparison.Ordinal);
        name = end < 0 ? name : name[..end];
        return Clothes.ContainsKey(name) ? name : null;
    }

    private static void Start(Material from, string name)
    {
        var marks = Clothes[name];
        Sheets.Clear();
        _material = new Material(from) { name = Prefix + name, hideFlags = HideFlags.HideAndDontSave };
        Sheets.Enqueue(new Sheet("_MainTex", false, (pixels, width, height) =>
        {
            foreach (var mark in marks)
            {
                Cover(pixels, width, height, mark);
            }

            Blacken(pixels);
        }));
        if (marks.Length > 0)
        {
            // The marks are also stitched into the surface and shine differently
            foreach (var map in new[] { "_BumpMap", "_SpecMap" })
            {
                Sheets.Enqueue(new Sheet(map, true, (pixels, width, height) => Flatten(pixels, width, height, marks)));
            }
        }

        _name = name;
    }

    /// <summary>The next step for the piece in work: take a picture, change it on another thread, give it back, pack it.</summary>
    private static void Paint()
    {
        if (_material == null)
        {
            Stop();
            return;
        }

        if (Sheets.Count == 0)
        {
            var colour = _material.GetColor("_Color");
            _material.SetColor("_Color", new Color(colour.r / Bright, colour.g / Bright, colour.b / Bright, colour.a));
            Painted[_name!] = _material;
            _name = null;
            return;
        }

        var sheet = Sheets.Peek();
        if (_work is null && _texture is null)
        {
            _from = _material.GetTexture(sheet.Property);
            if (_from == null)
            {
                Sheets.Dequeue();
                return;
            }

            var pixels = Read(_from, sheet.Linear);
            int width = _from.width, height = _from.height;
            _work = Task.Run(() =>
            {
                sheet.Change(pixels, width, height);
                return pixels;
            });
            return;
        }

        if (_from == null)
        {
            // The clothes have left the game in the meantime. Next time again
            Painted.Remove(_name!);
            Stop();
            return;
        }

        if (_work is not null)
        {
            if (!_work.IsCompleted)
            {
                return;
            }

            var pixels = _work.Result;
            _work = null;
            int width = _from.width, height = _from.height;
            _texture = new Texture2D(width, height, TextureFormat.RGBA32, true, sheet.Linear)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = _from.wrapMode,
                filterMode = _from.filterMode,
                anisoLevel = 4,
            };
            // The game was built without the function that takes them back as bytes
            var colours = new Il2CppStructArray<Color32>(width * height);
            MemoryMarshal.Cast<byte, Color32>(pixels.AsSpan(0, width * height * 4)).CopyTo(colours.AsSpan());
            _texture.SetPixels32(colours);
            _texture.Apply(true, false);
            return;
        }

        // Normal maps lose too much when they are compressed quickly, and there are only a few of them
        if (!sheet.Linear)
        {
            _texture!.Compress(false);
        }

        _texture!.Apply(false, true);
        _material.SetTexture(sheet.Property, _texture);
        _texture = null;
        _from = null;
        Sheets.Dequeue();
    }

    private static void Stop()
    {
        if (_texture != null)
        {
            UnityEngine.Object.Destroy(_texture);
        }

        _name = null;
        _work = null;
        _from = null;
        _texture = null;
        _material = null;
        Sheets.Clear();
    }

    private static byte[] Read(Texture from, bool linear)
    {
        int width = from.width, height = from.height;
        var kind = linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB;
        var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, kind);
        var before = RenderTexture.active;
        Texture2D? texture = null;
        try
        {
            Graphics.Blit(from, target);
            RenderTexture.active = target;
            // The full size is enough, the smaller ones are made from it afterwards
            texture = new Texture2D(width, height, TextureFormat.RGBA32, false, linear) { hideFlags = HideFlags.HideAndDontSave };
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            byte[] pixels = texture.GetRawTextureData();
            return pixels;
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            if (texture != null)
            {
                UnityEngine.Object.Destroy(texture);
            }
        }
    }

    // The pictures are stored from the bottom up
    private static (int Left, int Right, int Bottom, int Top) Place(Box box, int width, int height)
    {
        float x = width / 1024f, y = height / 1024f;
        return (
            Math.Max((int)((box.X - box.HalfWidth) * x), 0),
            Math.Min((int)((box.X + box.HalfWidth) * x), width),
            Math.Max(height - (int)((box.Y + box.HalfHeight) * y), 0),
            Math.Min(height - (int)((box.Y - box.HalfHeight) * y), height)
        );
    }

    /// <summary>Paints over a mark with the darker cloth next to it, with a little grain.</summary>
    private static void Cover(byte[] pixels, int width, int height, Box box)
    {
        var (left, right, bottom, top) = Place(box, width, height);
        List<(int Light, int At)> found = [];
        for (var y = bottom; y < top; y++)
        {
            for (var x = left; x < right; x++)
            {
                var at = (y * width + x) * 4;
                found.Add((pixels[at] + pixels[at + 1] + pixels[at + 2], at));
            }
        }

        if (found.Count == 0)
        {
            return;
        }

        found.Sort();
        // Halfway into the darker part, where neither the letters nor the deepest shadows are
        var cloth = found[found.Count / 5].At;
        byte r = pixels[cloth], g = pixels[cloth + 1], b = pixels[cloth + 2];
        var random = new System.Random(1);
        foreach (var (_, at) in found)
        {
            var grain = random.Next(-3, 4);
            pixels[at] = (byte)Math.Clamp(r + grain, 0, 255);
            pixels[at + 1] = (byte)Math.Clamp(g + grain, 0, 255);
            pixels[at + 2] = (byte)Math.Clamp(b + grain, 0, 255);
        }
    }

    /// <summary>Everything becomes a nearly black grey, bright parts the most. The folds stay visible.</summary>
    private static void Blacken(byte[] pixels)
    {
        for (var at = 0; at + 3 < pixels.Length; at += 4)
        {
            float r = pixels[at] / 255f, g = pixels[at + 1] / 255f, b = pixels[at + 2] / 255f;
            var light = 0.3f * r + 0.59f * g + 0.11f * b;
            var grey = 0.17f * light / (light + 0.28f);
            pixels[at] = Shade(grey * 0.96f + (r - light) * 0.1f);
            pixels[at + 1] = Shade(grey * 0.99f + (g - light) * 0.1f);
            pixels[at + 2] = Shade(grey * 1.06f + (b - light) * 0.1f);
        }
    }

    private static byte Shade(float value) => (byte)Math.Clamp(value * Bright * 255 + 0.5f, 0, 255);

    /// <summary>Gives the place of each mark the average of the whole picture, which is flat cloth.</summary>
    private static void Flatten(byte[] pixels, int width, int height, Box[] boxes)
    {
        var count = width * height;
        var sum = new long[4];
        for (var at = 0; at < count * 4; at++)
        {
            sum[at & 3] += pixels[at];
        }

        foreach (var box in boxes)
        {
            var (left, right, bottom, top) = Place(box, width, height);
            for (var y = bottom; y < top; y++)
            {
                for (var x = left; x < right; x++)
                {
                    for (var channel = 0; channel < 4; channel++)
                    {
                        pixels[(y * width + x) * 4 + channel] = (byte)(sum[channel] / count);
                    }
                }
            }
        }
    }
}
