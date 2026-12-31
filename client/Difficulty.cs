using BepInEx.Configuration;
using UnityEngine;

namespace RedValuables.Client;

public enum Difficulty
{
    Relaxed,
    Standard,
    Hardcore,
    /// <summary>The player's own mix of settings.</summary>
    Custom,
}

/// <summary>One choice at the top of the F12 menu that sets several others. Changing one of those by hand makes it Custom.</summary>
internal sealed class DifficultyPresets
{
    private static readonly Difficulty[] Choices = [Difficulty.Relaxed, Difficulty.Standard, Difficulty.Hardcore, Difficulty.Custom];

    private readonly ConfigEntry<Difficulty> _choice;
    private readonly List<(ConfigEntryBase Entry, object Relaxed, object Hardcore)> _settings = [];
    private bool _busy;

    public DifficultyPresets(ConfigFile config)
    {
        _choice = config.Bind(
            "Main menu",
            "Difficulty",
            Difficulty.Standard,
            new ConfigDescription(
                "Sets several options below at once. You can still change each of them, this then shows Custom.\n\n"
                    + "Relaxed: about half more contraband, bad luck protection on, fewer hunters, never more than 3 together, who give you 10 seconds, more keys left in raids.\n"
                    + "Standard: how the mod is meant to be played.\n"
                    + "Hardcore: about a third less contraband, twice as many hunters who give you 2 seconds and aim like Black Division, fewer keys left in raids.\n\n"
                    + "Choosing one replaces your own values for these options. Applies from the next raid.",
                null,
                // Above all sections
                new ConfigurationManagerAttributes { Category = "", Order = 200_000, CustomDrawer = Draw }
            )
        );
    }

    /// <summary>A setting that belongs to the presets. Its value for Standard is its own default.</summary>
    public void Add<T>(ConfigEntry<T> entry, T relaxed, T hardcore)
        where T : notnull => _settings.Add((entry, relaxed, hardcore));

    /// <summary>Once all settings are there: shows what they add up to, also for somebody who comes from an older version.</summary>
    public void Start(ConfigFile config)
    {
        Show();
        config.SettingChanged += (_, args) =>
        {
            if (_busy)
            {
                return;
            }

            if (args.ChangedSetting == _choice)
            {
                Apply();
            }
            else if (_settings.Exists(setting => setting.Entry == args.ChangedSetting))
            {
                Show();
            }
        };
    }

    private void Show()
    {
        _busy = true;
        try
        {
            _choice.Value = Array.Find(Choices, choice => choice == Difficulty.Custom || _settings.TrueForAll(setting => Same(setting.Entry.BoxedValue, Value(setting, choice))));
        }
        finally
        {
            _busy = false;
        }
    }

    private void Apply()
    {
        if (_choice.Value == Difficulty.Custom)
        {
            return;
        }

        _busy = true;
        try
        {
            foreach (var setting in _settings)
            {
                setting.Entry.BoxedValue = Value(setting, _choice.Value);
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private static object Value((ConfigEntryBase Entry, object Relaxed, object Hardcore) setting, Difficulty choice) =>
        choice switch
        {
            Difficulty.Relaxed => setting.Relaxed,
            Difficulty.Hardcore => setting.Hardcore,
            _ => setting.Entry.DefaultValue,
        };

    private static bool Same(object a, object b) => a is float x && b is float y ? Math.Abs(x - y) < 0.001f : a.Equals(b);

    private void Draw(ConfigEntryBase entry)
    {
        foreach (var choice in Choices)
        {
            var text = choice == _choice.Value ? $"[ {choice} ]" : choice.ToString();
            if (GUILayout.Button(new GUIContent(text, null, entry.Description.Description), GUILayout.ExpandWidth(true)))
            {
                _choice.Value = choice;
            }
        }
    }
}
