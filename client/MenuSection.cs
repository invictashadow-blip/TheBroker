using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// A part of the F12 menu that opens and closes with a click. The menu itself can only fold a whole mod, so a closed section
/// hides its settings and asks the menu to read them again.
/// </summary>
internal sealed class MenuSection
{
    private static int _sections;

    private readonly string _title;
    private readonly ConfigEntry<bool> _open;
    private readonly List<ConfigurationManagerAttributes> _settings = [];
    private int _order;

    public MenuSection(ConfigFile config, string title, string about, params string[] findBy)
    {
        _title = title;
        _order = 100_000 - 1_000 * _sections++;
        // Searching the menu also looks in descriptions, so a closed section is still found by what is in it
        var text = findBy.Length == 0 ? about : $"{about}\n\n{string.Join(", ", findBy)}";
        _open = config.Bind(
            "Menu",
            $"{title} open",
            false,
            new ConfigDescription(
                text,
                null,
                new ConfigurationManagerAttributes
                {
                    Category = "",
                    Order = _order--,
                    HideSettingName = true,
                    HideDefaultButton = true,
                    CustomDrawer = Draw,
                }
            )
        );
    }

    public ConfigurationManagerAttributes Add(string shownName)
    {
        var tag = new ConfigurationManagerAttributes
        {
            Category = "",
            Order = _order--,
            ShowRangeAsPercent = false,
            DispName = "      " + shownName,
            Browsable = _open.Value,
        };
        _settings.Add(tag);
        return tag;
    }

    private void Draw(ConfigEntryBase entry)
    {
        if (!GUILayout.Button(new GUIContent($"{(_open.Value ? "-" : "+")}   {_title}", null, entry.Description.Description), GUILayout.ExpandWidth(true)))
        {
            return;
        }

        _open.Value = !_open.Value;
        foreach (var setting in _settings)
        {
            setting.Browsable = _open.Value;
        }

        // Reads the settings again. The mod itself stays unfolded
        var menu = IL2CPPChainloader.Instance.Plugins["com.bepis.bepinex.configurationmanager"].Instance;
        menu.GetType().GetMethod("BuildSettingList", BindingFlags.Instance | BindingFlags.Public, [])!.Invoke(menu, null);
    }
}
