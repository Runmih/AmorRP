namespace AmorRP.Contracts.Inventory;

public sealed record PotionData(int CreationCost, string UseMessage,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Target = null);
