using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Seasons;
using SkiaSharp;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task World_guide_publishes_locations_and_story_with_independent_artwork()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "820");
        var season = await Create(owner);
        using var moderator = factory.CreateClient();
        var moderatorId = (await Login(moderator, "821")).Character.Id;
        await Enroll(moderator, season);
        using var reader = factory.CreateClient();
        await Login(reader, "822");
        await GrantHome(owner, season, moderatorId, "season.moderate");

        var path = $"/api/v2/seasons/{season.Id}/world";
        var imagePath = path + "/image";
        var initial = (await reader.GetFromJsonAsync<SeasonWorldGuide>(path, ct))!;
        Assert.Equal(0, initial.Content.Version);
        Assert.Equal(1, initial.ImageVersion);
        Assert.Empty(initial.Content.Locations);
        Assert.Null(initial.ImageAssetId);

        var location = new SeasonLocation(Guid.NewGuid(), "The harbour", "A sheltered harbour", "Pier 4");
        var chapter = new SeasonChapter(Guid.NewGuid(), "First arrival", "The expedition reaches the shore.", DateTimeOffset.UnixEpoch);
        var draft = new SeasonWorldEdit(initial.Content.Version, "An island kingdom", [location], [chapter]);
        using (var denied = Request(HttpMethod.Put, path, draft))
        using (var response = await reader.SendAsync(denied, ct))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var saved = await Command<SeasonWorldGuide>(moderator, HttpMethod.Put, path, draft);
        Assert.Equal(1, saved.Content.Version);
        Assert.Equal(location, Assert.Single(saved.Content.Locations));
        Assert.Equal(clock.GetUtcNow(), Assert.Single(saved.Content.Chapters).PublishedAt);
        using (var stale = Request(HttpMethod.Put, path, draft))
        using (var response = await moderator.SendAsync(stale, ct))
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var image = LogoBytes(1200, 600);
        var imageTag = $"\"world-image:{season.Id:N}:{initial.ImageVersion}\"";
        using (var denied = await UploadCommunityImage(reader, imagePath, image, imageTag))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var uploaded = await UploadCommunityImage(moderator, imagePath, image, imageTag);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var withImage = (await uploaded.Content.ReadFromJsonAsync<CommandResult<SeasonWorldGuide>>(ct))!.Result;
        Assert.NotNull(withImage.ImageAssetId);
        Assert.Equal(2, withImage.ImageVersion);
        Assert.Equal(saved.Content.Version, withImage.Content.Version);
        using var artwork = SKBitmap.Decode(await reader.GetByteArrayAsync(imagePath, ct));
        Assert.Equal(1024, artwork.Width);
        Assert.Equal(512, artwork.Height);

        var revised = await Command<SeasonWorldGuide>(moderator, HttpMethod.Put, path,
            saved.Content with { Chapters = [chapter with { Title = "The first arrival" }] });
        Assert.Equal(withImage.ImageAssetId, revised.ImageAssetId);
        Assert.Equal(saved.Content.Chapters[0].PublishedAt, revised.Content.Chapters[0].PublishedAt);
        var deleted = await Command<SeasonWorldGuide>(owner, HttpMethod.Delete, imagePath, etag: uploaded.Headers.ETag!.ToString());
        Assert.Null(deleted.ImageAssetId);
        var visible = (await reader.GetFromJsonAsync<SeasonWorldGuide>(path, ct))!;
        Assert.Equal("The first arrival", Assert.Single(visible.Content.Chapters).Title);
        Assert.Equal(location, Assert.Single(visible.Content.Locations));
        using var missing = await reader.GetAsync(imagePath, ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
