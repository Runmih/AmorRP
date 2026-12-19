namespace AmorRP.Contracts.Inventory;

public sealed record SupplyPackage(string TypeId, string Name, int Revision, int Cost, int BonusPoints);
public sealed record GatheringSettings(int Version, SupplyPackage[] Packages);
public sealed record GatheringSettingsEdit(int ExpectedVersion, int AlchemyCost, int AlchemyBonus, int CookingCost, int CookingBonus);
public sealed record GatherSupplies(string TypeId, int ExpectedRevision, int Quantity);
public sealed record UseSupplies(int ExpectedHoldingVersion,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? CraftingType = null);
public sealed record HuntingReward(Guid DefinitionId, int Quantity, int Weight);
public sealed record HuntingPolicy(int Risk, int Cost, int FailureDamage, StatusEffectReference[] FailureEffects, HuntingReward[] Rewards);
public sealed record HuntingSettings(int Version, HuntingPolicy? Policy, int? EffectiveRisk, int? Cost);
public sealed record HuntingSettingsEdit(int ExpectedVersion, HuntingPolicy Policy);
public sealed record HuntStart(int ExpectedVersion);
public sealed record HuntOutcome(bool Success, Holding? Reward, Quota Quota, int HpLost, string[] Effects);
