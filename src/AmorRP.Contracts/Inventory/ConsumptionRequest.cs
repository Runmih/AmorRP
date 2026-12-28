using System.Text.Json.Serialization;
namespace AmorRP.Contracts.Inventory;

public sealed record ConsumptionRequest(int ExpectedHoldingVersion, bool ChatConsent, string Destination,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? PotionSlot = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Guid? RecipientId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TurnId = null);
