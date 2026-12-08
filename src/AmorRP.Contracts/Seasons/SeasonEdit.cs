using System.Text.Json.Serialization;
namespace AmorRP.Contracts.Seasons;

public sealed record SeasonEdit([property: JsonRequired] string Name, [property: JsonRequired] string Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DiscordInviteUrl = null)
{
    public const int MaximumDescriptionCharacters = 300;
}
