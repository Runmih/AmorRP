namespace AmorRP.Contracts.Inventory;

public sealed record SupplyPackage(string TypeId, string Name, int Revision, int Cost, int BonusPoints);
public sealed record GatheringSettings(int Version, SupplyPackage[] Packages);
public sealed record GatheringSettingsEdit(int ExpectedVersion, int AlchemyCost, int AlchemyBonus, int CookingCost, int CookingBonus);
public sealed record GatherSupplies(string TypeId, int ExpectedRevision, int Quantity);
public sealed record UseSupplies(int ExpectedHoldingVersion,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? CraftingType = null);
public sealed record HuntingReward(Guid DefinitionId, int Weight,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int CurrencyAmount = 0);
public sealed record HuntingInjury(int HpLoss, StatusEffectReference[] Effects, int Weight);
public sealed record HuntingStage(string Name, int Cost, int InjuryChance, HuntingReward[] Rewards, HuntingInjury[] Injuries);
public sealed record HuntingPolicy(HuntingStage[] Stages)
{
    public const int MaximumStages = 2;
    public const int MaximumNameLength = 40;
    public const int MaximumRewards = 50;
    public const int MaximumInjuries = 10;
    public const int MaximumInjuryEffects = 5;
    public const int MaximumWeight = 10000;
}
public sealed record HuntingRoute(int StageCount, string Name, int Cost, decimal InjuryChance);
public sealed record HuntingSettings(int Version, HuntingPolicy? Policy, HuntingRoute[] Routes);
public sealed record HuntingSettingsEdit(int ExpectedVersion, HuntingPolicy Policy);
public sealed record HuntStart(int ExpectedVersion,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int StageCount = 0);
public sealed record HuntRewardReceived(Guid DefinitionId, string Name,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int CurrencyAmount = 0);
public sealed record HuntOutcome(HuntRewardReceived[] Rewards, Quota Quota, int HpLost, string[] Effects, int? InjuredAtStage,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Holding? Reward = null);
