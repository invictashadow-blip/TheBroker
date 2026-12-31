using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace RedValuables;

/// <summary>
/// The hunters' own clothes for the player, once the chapter is finished. They are the game's models, which it only knows as clothes of
/// Black Division. Here they become outfits for BEAR and USEC, and the plugin paints them black (HunterLook.cs). Nothing is saved in the
/// profile but the clothes somebody has on, and the server puts back normal ones if the mod is gone.
/// </summary>
internal static class Wardrobe
{
    private sealed record Outfit(string Name, string Text, MongoId Suite, MongoId Clothing, MongoId From, MongoId? Sleeves = null, MongoId? SleevesFrom = null);

    private static readonly Outfit[] Outfits =
    [
        new("Hunter Light Jacket", "What most of the hunters wear. Black, without a patch, a name or a number.", new("62516ad79ea3bf87e7aa08dd"), new("d20f6ca313e4f8f2e839b630"), new("688ddcdd0551c30a1700d75e"), new("2115072b498f75fd2c2cfc5b"), new("66043d59333907134309d649")),
        new("Hunter Heavy Jacket", "For the hunter who goes in first. A black, quilted jacket with a hood.", new("a5a819bc08ac6ad5aa761a9b"), new("15940ad8d7b5bb8024fa4374"), new("688df7e020025952eb0e0628"), new("2854f7555b1d134ceae9ee01"), new("6a3d23ef9c27a8a7550fe389")),
        new("Hunter Light Trousers", "Black combat trousers with a belt that is ready for a long hunt.", new("17748d26f3d460eea60212a0"), new("959f9d24e4bf3f493a124a2c"), new("688dddcd152c0d0767056496")),
        new("Hunter Heavy Trousers", "Black combat trousers with knee pads and full pouches.", new("ea4aeac489e550ef7c5b623b"), new("126cf3292d3a260e66ebb278"), new("688df7b620025952eb0e0626")),
    ];

    internal static IEnumerable<MongoId> Suites => Outfits.Select(outfit => outfit.Suite);

    /// <summary>Returns what is missing in the game's data. Such an outfit is left out.</summary>
    internal static List<string> Add(TemplateTable templates, LocaleTable locales)
    {
        var all = templates.Customization;
        var missing = new List<string>();
        foreach (var outfit in Outfits)
        {
            var upper = outfit.Sleeves is not null;
            CustomizationItem? sleeves = null;
            if (!all.TryGetValue(outfit.From, out var clothing) || (upper && !all.TryGetValue(outfit.SleevesFrom!.Value, out sleeves)))
            {
                missing.Add(outfit.Name);
                continue;
            }

            all[outfit.Clothing] = Copy(clothing, outfit.Clothing, outfit.Name);
            if (sleeves is not null)
                all[outfit.Sleeves!.Value] = Copy(sleeves, outfit.Sleeves.Value, outfit.Name + " Sleeves");
            var properties = New(outfit.Name);
            properties.Game = ["arena", "regular"];
            properties.ProfileVersionsIgnoresSide = [];
            properties.ShopCustomizationUrl = "";
            if (upper)
            {
                properties.Body = outfit.Clothing;
                properties.Hands = outfit.Sleeves;
            }
            else
                properties.Feet = outfit.Clothing;
            all[outfit.Suite] = new CustomizationItem
            {
                Id = outfit.Suite,
                Name = outfit.Name,
                Parent = upper ? CustomisationTypeId.UPPER : CustomisationTypeId.LOWER,
                Type = "Item",
                Properties = properties,
            };
        }

        foreach (var language in locales.Global.Values)
            language.AddTransformer(locale =>
            {
                foreach (var outfit in Outfits)
                    foreach (var id in new[] { outfit.Suite, outfit.Clothing })
                    {
                        locale![id + " Name"] = outfit.Name;
                        locale[id + " ShortName"] = outfit.Name;
                        locale[id + " Description"] = outfit.Text;
                    }

                return locale;
            });
        return missing;
    }

    internal static void Unlock(List<CustomisationStorage> unlocked, TemplateTable templates)
    {
        foreach (var suite in Suites)
            if (templates.Customization.ContainsKey(suite) && !unlocked.Exists(one => one.Id == suite))
                unlocked.Add(new CustomisationStorage { Id = suite, Source = "achievement", Type = CustomisationType.SUITE });
    }

    private static CustomizationItem Copy(CustomizationItem from, MongoId id, string name)
    {
        var old = from.Properties;
        var properties = New(name);
        properties.Game = old.Game;
        properties.BodyPart = old.BodyPart;
        properties.Prefab = old.Prefab;
        properties.IntegratedArmorVest = false;
        // No watch: it would sit on the wrong sleeve
        properties.WatchPrefab = new Prefab { Path = "", Rcid = "" };
        properties.WatchPosition = old.WatchPosition;
        properties.WatchRotation = old.WatchRotation;
        properties.ProfileVersionsIgnoresSide = old.ProfileVersionsIgnoresSide;
        properties.ShopCustomizationUrl = old.ShopCustomizationUrl;
        return new CustomizationItem { Id = id, Name = name, Parent = from.Parent, Type = from.Type, Prototype = from.Prototype, Properties = properties };
    }

    private static CustomizationProperties New(string name) =>
        new()
        {
            Name = name,
            ShortName = name,
            Description = name,
            Side = ["Bear", "Usec"],
            ProfileVersions = [],
            AvailableAsDefault = false,
        };
}
