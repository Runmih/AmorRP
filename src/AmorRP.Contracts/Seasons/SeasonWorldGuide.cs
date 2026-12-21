namespace AmorRP.Contracts.Seasons;

public sealed record SeasonLocation(Guid Id, string Name, string Description, string Address);
public sealed record SeasonChapter(Guid Id, string Title, string Body, DateTimeOffset? PublishedAt = null);

public sealed record SeasonWorldEdit(int Version, string Description, SeasonLocation[] Locations, SeasonChapter[] Chapters)
{
    public const int MaximumDescription = 2000;
    public const int MaximumLocations = 64;
    public const int MaximumChapters = 128;
    public const int MaximumTitle = 80;
    public const int MaximumLocationDescription = 600;
    public const int MaximumAddress = 160;
    public const int MaximumChapterBody = 2000;
}

public sealed record SeasonWorldGuide(SeasonWorldEdit Content, Guid? ImageAssetId, int ImageVersion)
{
    public const int MaximumImageBytes = 2 * 1024 * 1024;
}
