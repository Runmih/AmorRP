namespace AmorRP.Contracts.Inventory;

public sealed record SupplyPackage(string TypeId, string Name, int Revision, int Cost, int BonusPoints);
public sealed record GatheringSettings(int Version, SupplyPackage[] Packages);
public sealed record GatheringSettingsEdit(int ExpectedVersion, int AlchemyCost, int AlchemyBonus, int CookingCost, int CookingBonus);
public sealed record GatherSupplies(string TypeId, int ExpectedRevision, int Quantity);
public sealed record UseSupplies(int ExpectedHoldingVersion);
