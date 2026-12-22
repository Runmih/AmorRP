using System.Text.Json.Serialization;
namespace AmorRP.Contracts.Seasons;

public sealed record SeasonCreate([property: JsonRequired] string Name, [property: JsonRequired] string Description, [property: JsonRequired] string CurrencyName, [property: JsonRequired] string CurrencySymbol, [property: JsonRequired] int WeeklyLetters,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Guid? CopyFromSeasonId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CopyInventory = false);
