namespace AmorRP.Contracts.Seasons;

public sealed record MemberDescriptionEdit(string Description, string? Nickname = null)
{
    public const int MaximumNickname = 32;
    public const int MaximumCharacters = 300;
}
