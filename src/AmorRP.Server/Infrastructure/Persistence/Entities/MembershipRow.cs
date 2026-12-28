namespace AmorRP.Server.Infrastructure.Persistence;

public sealed class MembershipRow
{
    public Guid[] LearnedClassIds { get; set; } = [];
    public Guid[] LearnedRecipeIds { get; set; } = [];
    public Guid[] ClassIds { get; set; } = [];
    public string[] ClassCapabilities { get; set; } = [];
    public string[] BlockedGameplayGrants { get; set; } = [];
    public int? WritingBonus { get; set; }
    public int? AlchemyLimit { get; set; }
    public int? CookingLimit { get; set; }
    public int? GatheringLimit { get; set; }
    public int? BlacksmithingLimit { get; set; }
    public int[] CraftingUpgrades { get; set; } = new int[4];
    public int ClassSelectionVersion { get; set; } = 1;
    public Guid CommunityId { get; set; }
    public Guid CharacterId { get; set; }
    public string Status { get; set; } = "active";
    public Guid[] ReadAnnouncementIds { get; set; } = [];
    public string? Nickname { get; set; }
    public string Description { get; set; } = "";
    public string[] Capabilities { get; set; } = [];
    public bool CombatRestricted { get; set; }
    public bool TradingRestricted { get; set; }
    public int Version { get; set; } = 1;
    public long LastCollectionAttempt { get; set; }
    public bool CollectionPending { get; set; }
    public long Owned { get; set; }
    public long Reserved { get; set; }
    public int BalanceVersion { get; set; } = 1;
}
