using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace RedValuables;

/// <summary>Shape of broker.json. The ids in it are saved in player profiles, so they must never change.</summary>
public record BrokerData
{
    public string Id { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string FullName { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string Location { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Trader standing needed for each loyalty level. Only the quests give standing.</summary>
    public List<double> LevelStanding { get; set; } = [];
    /// <summary>Containers that count for the "loot safes" objectives.</summary>
    public List<string> Safes { get; set; } = [];
    public BrokerContainer Container { get; set; } = new();
    public List<BrokerCrate> Crates { get; set; } = [];
    /// <summary>Who counts as a boss in the quests.</summary>
    public List<string> BossRoles { get; set; } = [];
    public BrokerTalk? SkierTalk { get; set; }
    /// <summary>The conversation his calls over the hideout laptop start in, one of <see cref="Calls"/>.</summary>
    public string MainDialogue { get; set; } = "";
    public List<TraderDialogElement> Calls { get; set; } = [];
    public List<BrokerOffer> Offers { get; set; } = [];
    public List<BrokerQuest> Quests { get; set; } = [];
}

public record BrokerContainer
{
    public string Id { get; set; } = "";
    public string GridId { get; set; } = "";
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string Description { get; set; } = "";
    public string LookFrom { get; set; } = "";
    public string Bundle { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
}

public record BrokerCrate
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public string Description { get; set; } = "";
    public string LookFrom { get; set; } = "";
    /// <summary>Own model with its size in the stash. Empty keeps the look of the copied item.</summary>
    public string Bundle { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public List<BrokerCrateGroup> Groups { get; set; } = [];
    public BrokerGun? Gun { get; set; }
}

public record BrokerCrateGroup
{
    public int Count { get; set; }
    /// <summary>Item id and its relative chance.</summary>
    public Dictionary<MongoId, double> Pool { get; set; } = [];
}

/// <summary>A built gun that comes with loaded magazines, one of them in the gun.</summary>
public record BrokerGun
{
    public string Preset { get; set; } = "";
    public string Ammo { get; set; } = "";
    /// <summary>Loaded magazines per gun, including the one in it.</summary>
    public int Magazines { get; set; }
    public int Count { get; set; } = 1;
}

public record BrokerOffer
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Tpl { get; set; } = "";
    public int Level { get; set; }
    /// <summary>Quest that has to be finished first. Empty means always open.</summary>
    public string Quest { get; set; } = "";
    public List<string> Cost { get; set; } = [];
    /// <summary>Ids of the quest reward that shows this trade as unlocked.</summary>
    public string RewardId { get; set; } = "";
    public string RewardItemId { get; set; } = "";
}

public record BrokerQuest
{
    public string Id { get; set; } = "";
    public string TraderId { get; set; } = "";
    public string Image { get; set; } = "";
    public int MinLevel { get; set; }
    /// <summary>How many safes to loot. The client plugin counts them, the game itself has no such objective.</summary>
    public int Safes { get; set; }
    public string SafesConditionId { get; set; } = "";
    public string SafesCounterId { get; set; } = "";
    public string SafesPlaceId { get; set; } = "";
    public string SafesText { get; set; } = "";
    /// <summary>Hideout area that has to be built, by the game's own number.</summary>
    public int HideoutArea { get; set; }
    public int HideoutLevel { get; set; }
    public string HideoutConditionId { get; set; } = "";
    public string HideoutText { get; set; } = "";
    public int Bosses { get; set; }
    public string BossesConditionId { get; set; } = "";
    public string BossesCounterId { get; set; } = "";
    public string BossesKillId { get; set; } = "";
    public string BossesText { get; set; } = "";
    public string UnlockTraderId { get; set; } = "";
    public string UnlockRewardId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Success { get; set; } = "";
    public string Previous { get; set; } = "";
    public string StartConditionId { get; set; } = "";
    public List<BrokerHandIn> HandIns { get; set; } = [];
    public double Experience { get; set; }
    public string ExperienceId { get; set; } = "";
    public double Standing { get; set; }
    public string StandingId { get; set; } = "";
    public List<BrokerReward> Rewards { get; set; } = [];
    public List<BrokerSkill> Skills { get; set; } = [];
    public BrokerQuestTalk? Talk { get; set; }
}

public record BrokerSkill
{
    public string Id { get; set; } = "";
    public string Skill { get; set; } = "";
    public int Levels { get; set; }
}

/// <summary>An objective that is done once the player has heard a trader out in person.</summary>
public record BrokerQuestTalk
{
    public string ConditionId { get; set; } = "";
    public string VisibilityId { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>Set to 1 by the last line of the conversation.</summary>
    public string Variable { get; set; } = "";
    /// <summary>1 while the trader still has to be visited.</summary>
    public string Pending { get; set; } = "";
    public string PendingRewardId { get; set; } = "";
    public string DialogueRewardId { get; set; } = "";
}

/// <summary>Skier's conversation in the game's own format, and what changes in their greetings so it comes up first.</summary>
public record BrokerTalk
{
    public required TraderDialogElement Dialog { get; set; }
    public string HubId { get; set; } = "";
    public List<TraderDialogLine> HubLines { get; set; } = [];
    public Dictionary<MongoId, string> HubTexts { get; set; } = [];
    public string Pending { get; set; } = "";
    public string FirstMeetingDialog { get; set; } = "";
    public required TraderDialogQuestStatusCondition FirstMeetingCondition { get; set; }
}

public record BrokerHandIn
{
    public string ConditionId { get; set; } = "";
    /// <summary>Any one of these.</summary>
    public List<string> Tpls { get; set; } = [];
    public string Text { get; set; } = "";
}

public record BrokerReward
{
    public string Id { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string Tpl { get; set; } = "";
}
