namespace RedValuables;

public record ModConfig
{
    /// <summary>Master switch for spawning. Items stay registered when false, so a stash that holds them stays valid.</summary>
    public bool SpawnsEnabled { get; set; } = true;
    /// <summary>Adds The Broker, the trader who takes red items, and the quests.</summary>
    public bool BrokerEnabled { get; set; } = true;
    /// <summary>For testing: each side quest asks for one safe and one boss at most. Objectives already done stay done.</summary>
    public bool ShortQuests { get; set; }
    /// <summary>For testing: every listed container, room and boss gets a red item, and MaxPerRaid is ignored.</summary>
    public bool AlwaysSpawn { get; set; }
    /// <summary>Use the models shipped in the bundles folder. When false, those items use their vanilla stand-in model.</summary>
    public bool UseCustomModels { get; set; } = true;
    /// <summary>Print every red spawn and its place to the server console. Spoils the raid.</summary>
    public bool LogSpawns { get; set; }
    /// <summary>Most red items the map itself can hold in one raid. Items carried by bosses are not counted.</summary>
    public int MaxPerRaid { get; set; } = 3;
    /// <summary>Raises all chances after several raids in a row without a find, see Luck.cs.</summary>
    public bool BadLuckProtection { get; set; }
    /// <summary>Multiplies the trader value of every red item.</summary>
    public double ValueMultiplier { get; set; } = 1;
    /// <summary>Lets players list red items on the flea market.</summary>
    public bool SellableOnFlea { get; set; }
    /// <summary>Chance in percent that each marked room holds one red item, per raid.</summary>
    public double MarkedRoomChance { get; set; }
    /// <summary>Chance in percent that each other high-value room holds one red item, per raid.</summary>
    public double HighValueRoomChance { get; set; }
    /// <summary>Chance in percent that each boss carries one red item.</summary>
    public double BossChance { get; set; }
    /// <summary>When off no hunters come, and raiders stand in for them in the story.</summary>
    public bool HuntersEnabled { get; set; } = true;
    /// <summary>Chance in percent that a hunter carries one red item. Not multiplied per map.</summary>
    public double HuntersContraband { get; set; } = 3;
    /// <summary>Chance in percent that a hunter carries a key or keycard.</summary>
    public double HuntersKeys { get; set; } = 50;
    /// <summary>How many times their usual flea price the keys to safes and valuable rooms cost. 1 leaves them alone.</summary>
    public double SafeKeyPrice { get; set; } = 3;
    /// <summary>What a new one of those keys costs at least, in roubles. Used ones cost less. 0 turns it off.</summary>
    public double SafeKeyLowest { get; set; } = 300000;
    /// <summary>How many percent of those keys stay on the map and on ordinary bots. 100 leaves them alone.</summary>
    public double SafeKeysFound { get; set; } = 50;
    /// <summary>Chance in percent that the hunters are there from the start when a map or a boss holds contraband. The client plugin decides about finds.</summary>
    public double HuntersChance { get; set; } = 20;
    /// <summary>Once the story is finished: chance in percent that Talbot is with the hunters who come to The Lab.</summary>
    public double TalbotChance { get; set; } = 20;
    /// <summary>With their leader, 2 to 4. The last fight of the story always has its full squad.</summary>
    public int HuntersMost { get; set; } = 4;
    /// <summary>For testing: the hunters come to every raid, with or without contraband and before the story.</summary>
    public bool HuntersAlways { get; set; }
    /// <summary>The hunters leave players alone who carry no contraband. The client plugin turns them hostile.</summary>
    public bool HuntersOnlyContraband { get; set; } = true;
    public List<ContainerRule> Containers { get; set; } = [];
    /// <summary>All chances above are multiplied by this per map. A map that is not listed uses 1.</summary>
    public Dictionary<string, double> MapMultipliers { get; set; } = [];
    /// <summary>Maps that never get a red item, not even in test mode. Terminal is one, because you do not keep its loot.</summary>
    public List<string> ExcludedMaps { get; set; } = [];
    public List<string> Bosses { get; set; } = [];
}

public record ContainerRule
{
    public string Name { get; set; } = "";
    public string Tpl { get; set; } = "";
    public double Chance { get; set; }
    /// <summary>Only on these maps. Empty means every map.</summary>
    public List<string> Maps { get; set; } = [];
}

public record RedItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Jewelry, Electronics, Info or MedicalSupplies.</summary>
    public string Category { get; set; } = "Jewelry";
    /// <summary>Vanilla item whose 3D model and grid size this item uses.</summary>
    public string ModelFrom { get; set; } = "";
    /// <summary>Key of a model shipped in the bundles folder. Empty means the vanilla model.</summary>
    public string Bundle { get; set; } = "";
    public double Value { get; set; }
    /// <summary>Relative chance of being the item chosen once a red spawn happens.</summary>
    public double Weight { get; set; }
}

public record Room
{
    public string Name { get; set; } = "";
    public bool Marked { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Radius { get; set; }
    /// <summary>Part of the set chance this room gets. Lower on maps with many rooms.</summary>
    public double Share { get; set; } = 1;
    /// <summary>The exact room, for those behind a locked door. The position and radius are not used then.</summary>
    public List<RoomBox> Boxes { get; set; } = [];
    /// <summary>Where a piece may lie when no loose loot lies in the room this raid.</summary>
    public List<RoomSpot> Spots { get; set; } = [];
}

public record RoomSpot
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float[] Rotation { get; set; } = [0, 0, 0];
}

public record RoomBox
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float Length { get; set; }
    /// <summary>Rotation as x, y, z, w.</summary>
    public float[] Turn { get; set; } = [0, 0, 0, 1];
}
