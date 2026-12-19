namespace AmorRP.Contracts.Inventory;

public sealed record ItemReward(Guid CharacterId, Guid DefinitionId, int ExpectedRevision, int Quantity)
{
    public const string Permission = "gm.rewards";
}
