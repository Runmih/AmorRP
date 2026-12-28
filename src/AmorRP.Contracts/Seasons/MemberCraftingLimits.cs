namespace AmorRP.Contracts.Seasons;

public sealed record MemberCraftingLimits(int? Alchemy = null, int? Cooking = null, int? Gathering = null, int? Blacksmithing = null,
    int? Writing = null, ResourcePoints? Base = null, ResourcePoints? Permanent = null);

public sealed record ResourcePoints(int Alchemy, int Cooking, int Gathering, int Blacksmithing, int Writing);
