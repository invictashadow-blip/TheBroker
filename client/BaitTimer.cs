using BepInEx.Logging;
using UnityEngine;
using UnityEngine.UI;

namespace RedValuables.Client;

/// <summary>
/// The timer at the bait is blue. The game uses the same panel when something is hidden, so it gets its own colours back afterwards.
/// </summary>
internal static class BaitTimer
{
    private const float Blue = 0.58f;

    private static readonly List<(Graphic Part, Color Own)> Painted = [];
    private static readonly List<(Image Part, Sprite? Own)> Swapped = [];
    private static readonly Dictionary<int, Sprite> Blues = [];

    /// <summary>The colour is not worth losing the timer over.</summary>
    public static void Paint(Component? panel, ManualLogSource log)
    {
        try
        {
            PaintParts(panel, log);
        }
        catch (Exception ex)
        {
            log.LogWarning($"The timer at the bait keeps its own colour: {ex.Message}");
        }

        try
        {
            PaintPictures(panel, log);
        }
        catch (Exception ex)
        {
            log.LogWarning($"The glow of the timer keeps its own colour: {ex.Message}");
        }
    }

    /// <summary>The glow is a green picture, so no colour on top of it makes it blue. It gets a blue copy of the picture.</summary>
    private static void PaintPictures(Component? panel, ManualLogSource log)
    {
        if (panel == null)
        {
            return;
        }

        foreach (var part in panel.GetComponentsInChildren<Image>(true))
        {
            if (part.sprite == null || !part.gameObject.name.Contains("Glow", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Swapped.Add((part, part.overrideSprite == part.sprite ? null : part.overrideSprite));
            part.overrideSprite = BlueCopy(part.sprite);
            log.LogInfo($"The timer's {part.gameObject.name} is blue");
        }
    }

    private static Sprite BlueCopy(Sprite sprite)
    {
        if (Blues.TryGetValue(sprite.GetInstanceID(), out var known) && known != null)
        {
            return known;
        }

        // The game's pictures cannot be read directly, only what the graphics card draws of them
        var texture = sprite.texture;
        var area = sprite.textureRect;
        var target = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var before = RenderTexture.active;
        var copy = new Texture2D((int)area.width, (int)area.height, TextureFormat.RGBA32, false);
        try
        {
            Graphics.Blit(texture, target);
            RenderTexture.active = target;
            copy.ReadPixels(area, 0, 0, false);
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
        }

        var pixels = copy.GetPixels32();
        for (var i = 0; i < pixels.Length; i++)
        {
            var own = pixels[i];
            Color.RGBToHSV(own, out _, out var saturation, out var bright);
            Color32 blue = Color.HSVToRGB(Blue, saturation, bright);
            blue.a = own.a;
            pixels[i] = blue;
        }

        copy.SetPixels32(pixels);
        copy.Apply(false, false);
        copy.wrapMode = TextureWrapMode.Clamp;
        copy.hideFlags = HideFlags.HideAndDontSave;
        var made = Sprite.Create(
            copy,
            new Rect(0, 0, copy.width, copy.height),
            new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height),
            sprite.pixelsPerUnit,
            0,
            SpriteMeshType.FullRect,
            sprite.border
        );
        made.hideFlags = HideFlags.HideAndDontSave;
        Blues[sprite.GetInstanceID()] = made;
        return made;
    }

    private static void PaintParts(Component? panel, ManualLogSource log)
    {
        Restore();
        if (panel == null)
        {
            return;
        }

        var parts = panel.GetComponentsInChildren<Graphic>(true).ToList();
        log.LogInfo("Timer parts: " + string.Join(", ", parts.Select(part => $"{part.gameObject.name} {Show(part.color)}")));
        // Only what has a colour changes. Black, white and grey stay as they are
        var coloured = parts.Where(part => Saturation(part.color) > 0.15f).ToList();
        foreach (var part in coloured.Count > 0 ? coloured : parts.Where(part => part.TryCast<TMPro.TMP_Text>() is not null).ToList())
        {
            var own = part.color;
            Painted.Add((part, own));
            var bright = Mathf.Max(own.r, own.g, own.b);
            var blue = Color.HSVToRGB(Blue, Mathf.Max(Saturation(own), 0.65f), coloured.Count > 0 ? bright : 1);
            blue.a = own.a;
            part.color = blue;
        }
    }

    public static void Restore()
    {
        foreach (var (part, own) in Painted)
        {
            // Gone with the raid it belonged to
            if (part != null)
            {
                part.color = own;
            }
        }

        Painted.Clear();
        foreach (var (part, own) in Swapped)
        {
            if (part != null)
            {
                part.overrideSprite = own;
            }
        }

        Swapped.Clear();
    }

    private static float Saturation(Color color)
    {
        var bright = Mathf.Max(color.r, color.g, color.b);
        return bright <= 0.05f ? 0 : 1 - Mathf.Min(color.r, color.g, color.b) / bright;
    }

    private static string Show(Color color) => $"{color.r:0.00}/{color.g:0.00}/{color.b:0.00}/{color.a:0.00}";
}
