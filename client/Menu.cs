using System.Text.Json;
using BepInEx.Configuration;
using BepInEx.Logging;
using SPTushonka.Common.Http;

namespace RedValuables.Client;

/// <summary>The F12 settings. Loot is made on the server, so every change is sent there and applies from the next raid.</summary>
public class Menu
{
    private const string General = "1. General";
    private const string Places = "2. Chance per place (percent)";
    private const string Maps = "3. Map multiplier";
    private const string Sound = "4. Find sound";
    private const string Voice = "6. Laptop calls";
    private const string Hunting = "5. Hunters";

    private readonly ManualLogSource _log;
    private readonly System.Threading.Timer _timer;
    private readonly Lock _sending = new();

    private readonly ConfigEntry<bool> _enabled;
    private readonly ConfigEntry<bool> _always;
    private readonly ConfigEntry<bool> _logSpawns;
    private readonly ConfigEntry<int> _max;
    private readonly ConfigEntry<bool> _luck;
    private readonly ConfigEntry<float> _marked;
    private readonly ConfigEntry<float> _highValue;
    private readonly ConfigEntry<float> _boss;
    private readonly ConfigEntry<bool> _huntersOn;
    private readonly ConfigEntry<float> _hunters;
    private readonly ConfigEntry<float> _huntersRed;
    private readonly ConfigEntry<float> _huntersKeys;
    private readonly ConfigEntry<float> _talbot;
    private readonly ConfigEntry<int> _huntersMost;
    private readonly ConfigEntry<float> _keyPrice;
    private readonly ConfigEntry<int> _keyLowest;
    private readonly ConfigEntry<float> _keysFound;
    private readonly ConfigEntry<bool> _huntersAlways;
    private readonly List<(ConfigEntry<float> Entry, string[] Names)> _containers = [];
    private readonly List<(ConfigEntry<float> Entry, string[] Names)> _maps = [];

    /// <summary>Template ids of the red items, as told by the server.</summary>
    public HashSet<string> RedIds { get; private set; } = [];
    public ConfigEntry<bool> SoundOn { get; }
    public ConfigEntry<int> SoundVolume { get; }
    public ConfigEntry<bool> VoiceOn { get; }
    public ConfigEntry<int> VoiceVolume { get; }
    public ConfigEntry<bool> HuntersTrack { get; }
    public ConfigEntry<float> HuntersFind { get; }
    public ConfigEntry<bool> HuntersOnlyContraband { get; }
    public ConfigEntry<float> HuntersWarning { get; }
    public ConfigEntry<bool> HunterSofterAim { get; }
    public ConfigEntry<bool> HunterVoiceOn { get; }
    public ConfigEntry<int> HunterVoiceVolume { get; }

    public Menu(ConfigFile config, ManualLogSource log)
    {
        _log = log;
        _timer = new System.Threading.Timer(_ => Send());

        var presets = new DifficultyPresets(config);
        // The sections in the settings file stay as they are, so saved values are kept. These are only what the menu shows
        var general = new MenuSection(config, "General", "Contraband on or off, and how much of it per raid.", "Contraband spawns", "Most per raid", "Bad luck protection");
        var chances = new MenuSection(config, "Chance per place", "How likely each safe, room and boss holds contraband.", "Safes", "Open safes on Factory", "Bank safes", "Labyrinth supply crates", "Marked rooms", "High-value key rooms", "Bosses");
        var maps = new MenuSection(config, "Chance per map modifier", "Makes contraband more or less likely per map.", "The Labyrinth", "The Lab", "Icebreaker", "Customs", "Interchange", "Lighthouse", "Reserve", "Shoreline", "Streets of Tarkov", "Woods", "Factory", "Ground Zero");
        var hunters = new MenuSection(config, "Hunters", "The Broker's old unit: on or off, and how often they come.", "Hunters appear", "Chance they come", "Chance they come for a find", "Contraband on hunters", "Keys on hunters", "Hunters track you", "Only attack for contraband", "Warning before they attack", "Softer aim", "Hunters speak", "Voice volume");
        var keys = new MenuSection(config, "Safe keys", "Price and rarity of the keys to safes and valuable rooms.", "Price on the flea market", "Lowest price", "How many are left in raids");
        var sound = new MenuSection(config, "Find sound", "The sound when you find contraband.", "On or off", "Volume");
        var voice = new MenuSection(config, "Laptop voice", "The Broker's voice when he calls the hideout laptop.", "On or off", "Volume");
        var testing = new MenuSection(config, "Testing", "For trying things out. Leave these off for normal play.", "Always spawn contraband", "List spawns in server console", "Hunters always come");

        _enabled = config.Bind(General, "Red items spawn", true, Text(general, "Contraband spawns", "Turn off to stop new contraband. The pieces you own stay."));
        _always = config.Bind(
            General,
            "Always spawn (testing)",
            false,
            Text(testing, "Always spawn contraband", "Every safe, high-value room and boss gets a piece of contraband, and each item is equally likely. Ignores all chances and the limit per raid.")
        );
        _logSpawns = config.Bind(
            General,
            "List spawns in server console",
            false,
            Text(testing, "List spawns in server console", "The server console shows each piece of contraband and where it is. Spoils the raid.")
        );
        _max = config.Bind(
            General,
            "Most red items per raid",
            3,
            new ConfigDescription("Limit for the map. Items carried by bosses are not counted.", new AcceptableValueRange<int>(0, 20), general.Add("Most contraband per raid"))
        );
        _luck = config.Bind(
            General,
            "Bad luck protection",
            false,
            Text(general, "Bad luck protection", "After 5 raids in a row without finding contraband, every further one raises all chances by a quarter of the normal ones, up to three times as much. A find sets them back to normal. Only raids in which you opened a safe or killed a boss count. The open safes on Factory do not. Applies from the next raid.")
        );

        _containers.Add((Chance(config, chances, "Safes", 2), ["Safe", "Elevator safe"]));
        // Two safes on Factory need no key and are quick to reach. Those in its keycard room are bank safes.
        _containers.Add((Chance(config, chances, "Open safes on Factory", 0.25f), ["Factory safe"]));
        _containers.Add((Chance(config, chances, "Bank safes", 3), ["Bank safe"]));
        _containers.Add((Chance(config, chances, "Large bank safes", 3), ["Large bank safe"]));
        _containers.Add((Chance(config, chances, "Labyrinth supply crates", 1), ["Technical supply crate"]));
        _marked = Chance(config, chances, "Marked rooms", 10);
        _highValue = Chance(config, chances, "High-value key rooms", 3, "On maps with many of them each room gets a part of this: two thirds on Customs, Interchange, Lighthouse and Shoreline, half on Reserve and Streets. Rooms behind an expensive key get up to twice that. The rooms behind the coloured Labs keycards get several times as much.");
        _boss = Chance(config, chances, "Bosses", 5);

        AddMap(config, maps, "The Labyrinth", 3.5f, "labyrinth");
        AddMap(config, maps, "The Lab", 2.5f, "laboratory", "laboratory_dark", "laboratory_event");
        AddMap(config, maps, "Icebreaker", 1.5f, "icebreaker");
        AddMap(config, maps, "Customs", 1, "bigmap");
        AddMap(config, maps, "Interchange", 1, "interchange");
        AddMap(config, maps, "Lighthouse", 1, "lighthouse");
        AddMap(config, maps, "Reserve", 1, "rezervbase");
        AddMap(config, maps, "Shoreline", 1, "shoreline");
        AddMap(config, maps, "Streets of Tarkov", 1, "tarkovstreets");
        AddMap(config, maps, "Woods", 1, "woods");
        AddMap(config, maps, "Factory", 0.75f, "factory4_day", "factory4_night");
        AddMap(config, maps, "Ground Zero (level 21+)", 0.75f, "sandbox_high");
        AddMap(config, maps, "Ground Zero", 0.5f, "sandbox");

        SoundOn = config.Bind(Sound, "Play a sound when you find a red item", true, Text(sound, "Play a sound when you find contraband", "Plays for every piece of contraband you find, when a search reveals it or you pick it up. Moving it around afterwards stays silent."));
        SoundVolume = config.Bind(
            Sound,
            "Volume",
            50,
            new ConfigDescription("Moving the slider plays the sound. Separate from the game's own volume.", new AcceptableValueRange<int>(0, 100), sound.Add("Volume"))
        );

        VoiceOn = config.Bind(Voice, "The Broker speaks", true, Text(voice, "The Broker speaks", "Turn off to only read his subtitles."));
        VoiceVolume = config.Bind(
            Voice,
            "Volume",
            85,
            new ConfigDescription("Applies from his next line. The game's own volume settings apply on top.", new AcceptableValueRange<int>(0, 100), voice.Add("Volume"))
        );

        _keyPrice = config.Bind(
            "Safe keys",
            "Price on the flea market",
            3f,
            new ConfigDescription("How many times the usual price other sellers ask for keys to safes and valuable rooms. Works on top of live price mods. Very cheap keys go up twice as much, and those that cost millions already by a quarter. The coloured Labs keycards have a price of their own: 4 million for Yellow up to 25 million for Black at 3 times. 1 is normal. Applies to new offers.", new AcceptableValueRange<float>(1, 10), keys.Add("Price on the flea market"))
        );
        _keyLowest = config.Bind(
            "Safe keys",
            "Lowest price",
            300000,
            new ConfigDescription("What a new one of those keys costs at least on the flea market, in roubles. Used keys cost less, as always. 0 turns it off. Applies to new offers.", new AcceptableValueRange<int>(0, 1000000), keys.Add("Lowest price"))
        );
        _keysFound = config.Bind(
            "Safe keys",
            "How many are left in raids",
            50f,
            new ConfigDescription("How many percent of those keys are left on the map and on Scavs, PMCs and other bots. 100 is normal. Bosses, hunters and keys placed for a quest are not touched.", new AcceptableValueRange<float>(0, 100), keys.Add("How many are left in raids"))
        );

        _huntersOn = config.Bind(
            Hunting,
            "Hunters appear",
            true,
            Text(hunters, "Hunters appear", "Turn off to play without the hunters. The story still works: the Raiders on Reserve and The Lab then count as hunters and carry their tags.")
        );
        _hunters = config.Bind(
            Hunting,
            "Chance they come",
            20f,
            new ConfigDescription(
                "Chance in percent that the hunters are there from the start when there is contraband on the map or on a boss. They start to appear in part 3 of the story The Hunting Party, and always come when a story task needs them.",
                new AcceptableValueRange<float>(0, 100),
                hunters.Add("Chance they come")
            )
        );
        HuntersFind = config.Bind(
            Hunting,
            "Chance they come for a find",
            35f,
            new ConfigDescription(
                "If the hunters are not there yet: chance in percent that they come after you have found your first piece of contraband in the raid. They come once per raid at most.",
                new AcceptableValueRange<float>(0, 100),
                hunters.Add("Chance they come for a find")
            )
        );
        _huntersRed = config.Bind(
            Hunting,
            "Contraband on hunters",
            3f,
            new ConfigDescription("Chance in percent that each hunter carries a piece of contraband. The map multiplier does not apply.", new AcceptableValueRange<float>(0, 100), hunters.Add("Contraband on hunters"))
        );
        _huntersKeys = config.Bind(
            Hunting,
            "Keys on hunters",
            50f,
            new ConfigDescription("Chance in percent that each hunter carries a key to a safe or storage room, mostly for the map you are on, or a keycard for The Lab.", new AcceptableValueRange<float>(0, 100), hunters.Add("Keys on hunters"))
        );
        _huntersMost = config.Bind(
            Hunting,
            "Most hunters in a squad",
            4,
            new ConfigDescription("The largest squad that can come, its leader included. At 4 it is 3 or 4 of them, and one more when Talbot is back. Factory always has 2, and the last fight of the story always has its full squad.", new AcceptableValueRange<int>(2, 4), hunters.Add("Most hunters in a squad"))
        );
        _talbot = config.Bind(
            Hunting,
            "Talbot returns",
            20f,
            new ConfigDescription("Once you have finished the story: chance in percent that Talbot leads the hunters when they come to The Lab. 0 keeps him away.", new AcceptableValueRange<float>(0, 100), hunters.Add("Talbot returns"))
        );
        HuntersTrack = config.Bind(
            Hunting,
            "Hunters track you",
            true,
            Text(hunters, "Hunters track you", "The hunters slowly walk towards you, wherever you are. Turn off to keep them around the place they start from.")
        );
        HuntersOnlyContraband = config.Bind(
            Hunting,
            "Only attack for contraband",
            true,
            Text(hunters, "Only attack for contraband", "The hunters leave you alone until you carry contraband or shoot at them. Turn off and they attack on sight. Applies from the next raid.")
        );
        HuntersWarning = config.Bind(
            Hunting,
            "Warning before they attack",
            5f,
            new ConfigDescription("Seconds between their call that they have found your contraband and the first shot. They only call out once they are close. If you shoot first, they do not wait. Not for hunters that a story task sends to fight you.", new AcceptableValueRange<float>(0, 15), hunters.Add("Warning before they attack"))
        );
        HunterSofterAim = config.Bind(
            Hunting,
            "Softer aim",
            true,
            Text(hunters, "Softer aim", "The hunters see less far and aim slower and less precisely than Black Division. Turn off and they fight like Black Division. Talbot always does.")
        );
        HunterVoiceOn = config.Bind(Hunting, "Hunters speak", true, Text(hunters, "Hunters speak", "They say so when they search for contraband and when they have found somebody who carries it."));
        HunterVoiceVolume = config.Bind(
            Hunting,
            "Voice volume",
            85,
            new ConfigDescription("Volume of those lines. The game's own volume settings apply on top.", new AcceptableValueRange<int>(0, 100), hunters.Add("Voice volume"))
        );
        _huntersAlways = config.Bind(
            Hunting,
            "Always come (testing)",
            false,
            Text(testing, "Hunters always come", "The hunters come to every raid, also without contraband on the map and before The Broker's story has started. Not on Ground Zero below level 21, Labyrinth, Icebreaker and Terminal.")
        );

        // The hunters came more often up to 1.0.1. Whoever never changed those two chances gets the new ones, once
        var rarer = config.Bind("Main menu", "Hunters are rarer", false, new ConfigDescription("Already done.", null, new ConfigurationManagerAttributes { Browsable = false }));
        if (!rarer.Value)
        {
            if (_hunters.Value == 50f)
            {
                _hunters.Value = (float)_hunters.DefaultValue;
            }

            if (HuntersFind.Value == 80f)
            {
                HuntersFind.Value = (float)HuntersFind.DefaultValue;
            }

            rarer.Value = true;
        }

        // Relaxed, then Hardcore. Standard is the default of each
        foreach (var (entry, relaxed, hardcore) in new[] { (0, 3f, 1.25f), (1, 0.4f, 0.15f), (2, 4.5f, 2f), (3, 4.5f, 2f), (4, 1.5f, 0.65f) })
        {
            presets.Add(_containers[entry].Entry, relaxed, hardcore);
        }

        presets.Add(_marked, 15, 6.5f);
        presets.Add(_highValue, 4.5f, 2);
        presets.Add(_boss, 7.5f, 3.25f);
        presets.Add(_max, 4, 2);
        presets.Add(_luck, true, false);
        presets.Add(_hunters, 10, 40);
        presets.Add(HuntersFind, 20, 60);
        presets.Add(_huntersMost, 3, 4);
        presets.Add(HuntersWarning, 10, 2);
        presets.Add(HunterSofterAim, true, false);
        presets.Add(_keysFound, 75, 35);
        presets.Start(config);

        config.SettingChanged += (_, args) =>
        {
            if (args.ChangedSetting.Definition.Section is not (Sound or Voice or "Menu" or "Main menu"))
            {
                SendSoon();
            }
        };
    }

    /// <summary>Waits until a slider has stopped moving, then sends once.</summary>
    public void SendSoon()
    {
        _timer.Change(400, Timeout.Infinite);
    }

    private void Send()
    {
        try
        {
            lock (_sending)
            {
                var ids = RequestHandler.PostJson("/redvaluables/settings", ToJson());
                RedIds = JsonSerializer.Deserialize<HashSet<string>>(ids) ?? [];
            }
        }
        catch (Exception ex)
        {
            _log.LogError($"The server did not take the settings. Is the server part of The Broker installed? {ex.GetBaseException().Message}");
        }
    }

    private string ToJson()
    {
        return JsonSerializer.Serialize(
            new
            {
                SpawnsEnabled = _enabled.Value,
                AlwaysSpawn = _always.Value,
                LogSpawns = _logSpawns.Value,
                MaxPerRaid = _max.Value,
                BadLuckProtection = _luck.Value,
                MarkedRoomChance = _marked.Value,
                HighValueRoomChance = _highValue.Value,
                BossChance = _boss.Value,
                HuntersEnabled = _huntersOn.Value,
                HuntersContraband = _huntersRed.Value,
                HuntersKeys = _huntersKeys.Value,
                SafeKeyPrice = _keyPrice.Value,
                SafeKeyLowest = _keyLowest.Value,
                SafeKeysFound = _keysFound.Value,
                HuntersChance = _hunters.Value,
                TalbotChance = _talbot.Value,
                HuntersMost = _huntersMost.Value,
                HuntersAlways = _huntersAlways.Value,
                HuntersOnlyContraband = HuntersOnlyContraband.Value,
                Containers = Flatten(_containers),
                MapMultipliers = Flatten(_maps),
            }
        );
    }

    private static Dictionary<string, float> Flatten(List<(ConfigEntry<float> Entry, string[] Names)> settings)
    {
        return settings.SelectMany(s => s.Names.Select(name => (name, s.Entry.Value))).ToDictionary(p => p.name, p => p.Value);
    }

    private ConfigEntry<float> Chance(ConfigFile config, MenuSection section, string name, float value, string more = "")
    {
        return config.Bind(
            Places,
            name,
            value,
            new ConfigDescription(
                "Chance in percent that each one holds a piece of contraband, before the map multiplier. " + more + (more == "" ? "" : " ") + "Applies from the next raid.",
                new AcceptableValueRange<float>(0, 100),
                section.Add(name)
            )
        );
    }

    private void AddMap(ConfigFile config, MenuSection section, string name, float value, params string[] ids)
    {
        var entry = config.Bind(
            Maps,
            name,
            value,
            new ConfigDescription(
                "Multiplies every chance on this map. 0 means no contraband here, 1 is normal, 2 is twice as often.",
                new AcceptableValueRange<float>(0, 10),
                section.Add(name)
            )
        );
        _maps.Add((entry, ids));
    }

    private static ConfigDescription Text(MenuSection section, string shownName, string text)
    {
        return new ConfigDescription(text, null, section.Add(shownName));
    }
}

/// <summary>The settings menu finds this class by its name and reads these fields.</summary>
internal sealed class ConfigurationManagerAttributes
{
    public string? DispName;
    public string? Category;
    public bool? HideSettingName;
    public bool? HideDefaultButton;
    public Action<ConfigEntryBase>? CustomDrawer;
    public int? Order;
    public bool? Browsable;
    public bool? ShowRangeAsPercent;
}
