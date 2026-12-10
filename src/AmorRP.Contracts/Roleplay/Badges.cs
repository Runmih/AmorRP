namespace AmorRP.Contracts.Roleplay;

public sealed record BadgeDesign(Guid Id, string Title, string Text, Guid CreatorId, string Creator, int Version = 1);
public sealed record BadgeCollection(BadgeDesign[] Items, Guid? Next);
public sealed record BadgeSettings(int Limit, int Version, bool CanEdit);
public sealed record BadgeLimitEdit(int Limit, int Version);
public sealed record BadgeCreate(string Title, string Text, byte[] Image)
{
    public const int MaximumImageBytes = 262144;
    public const int ArtworkEdge = 256;
    public const int MaximumArtworkBytes = 307200;
    public const int MaximumTitle = 80;
    public const int MaximumText = 300;
}
public sealed record BadgeGive(Guid DesignId, Guid RecipientId);
public sealed record BadgeEdit(string Title, string Text, int Version, byte[]? Image = null);
