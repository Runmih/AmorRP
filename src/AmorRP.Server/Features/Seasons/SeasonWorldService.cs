using System.Text.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Media;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;

namespace AmorRP.Server.Features.Seasons;

public sealed class SeasonWorldService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, CommandStore commands, TimeProvider time)
{
    private const string ImagePurpose = "world_image";

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v2/seasons/{seasonId}/world", (HttpContext h, Guid seasonId, SeasonWorldService s, CancellationToken ct) => s.ReadAsync(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/world", (HttpContext h, Guid seasonId, SeasonWorldEdit body, SeasonWorldService s, CancellationToken ct) => s.SaveAsync(h, seasonId, body, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/world/image", (HttpContext h, Guid seasonId, SeasonWorldService s, CancellationToken ct) => s.ImageAsync(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/world/image", (HttpContext h, Guid seasonId, SeasonWorldService s, CancellationToken ct) => s.ChangeImageAsync(h, seasonId, true, ct));
        app.MapDelete("/api/v2/seasons/{seasonId}/world/image", (HttpContext h, Guid seasonId, SeasonWorldService s, CancellationToken ct) => s.ChangeImageAsync(h, seasonId, false, ct));
    }

    private static SeasonWorldGuide View(CommunityRow season) => new(
        season.WorldGuideJson == null ? new(0, "", [], []) : JsonSerializer.Deserialize<SeasonWorldEdit>(season.WorldGuideJson)!,
        season.WorldImageAssetId, season.WorldImageVersion);

    private async Task<IResult> ReadAsync(HttpContext http, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(http, ct)).CharacterId;
        var (season, _) = await seasons.RequireAsync(id, actor, ct);
        return Results.Json(View(season));
    }

    private async Task<IResult> SaveAsync(HttpContext http, Guid id, SeasonWorldEdit body, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(http, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + id], ct);
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Action(season, member, "season.moderate");
        var replay = await commands.ReplayAsync(http, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        RequireEditable(season);
        var guide = View(season);
        ApiFault.Require(body.Version == guide.Content.Version, 409, "world_guide_changed", "Reload the World guide before saving.");
        ApiFault.Require(Valid(body), 422, "invalid_world_guide", "Check the location names, story titles, and text limits.");
        var previous = guide.Content.Chapters.ToDictionary(chapter => chapter.Id, chapter => chapter.PublishedAt);
        var now = time.GetUtcNow();
        var updated = body with
        {
            Version = guide.Content.Version + 1,
            Description = body.Description.Trim(),
            Locations = body.Locations.Select(location => location with
            {
                Name = location.Name.Trim(), Description = location.Description.Trim(), Address = location.Address.Trim()
            }).ToArray(),
            Chapters = body.Chapters.Select(chapter => chapter with
            {
                Title = chapter.Title.Trim(), Body = chapter.Body.Trim(), PublishedAt = previous.GetValueOrDefault(chapter.Id) ?? now
            }).ToArray()
        };
        season.WorldGuideJson = JsonSerializer.Serialize(updated);
        var op = commands.New(http, scope, body, actor, id, "season.world.save");
        op.Summary = "Updated the World guide.";
        var result = await commands.SaveAsync(http, op, new CommandResult<SeasonWorldGuide>(op.Id, guide with { Content = updated }), ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static bool Valid(SeasonWorldEdit body)
    {
        if (PlainText.Error(body.Description, SeasonWorldEdit.MaximumDescription, multiline: true, required: false) != null
            || body.Locations is not { Length: <= SeasonWorldEdit.MaximumLocations }
            || body.Chapters is not { Length: <= SeasonWorldEdit.MaximumChapters }) return false;
        var ids = new HashSet<Guid>();
        var locationsValid = body.Locations.All(row => row != null && row.Id != Guid.Empty && ids.Add(row.Id)
            && PlainText.Error(row.Name, SeasonWorldEdit.MaximumTitle) == null
            && PlainText.Error(row.Description, SeasonWorldEdit.MaximumLocationDescription, multiline: true, required: false) == null
            && PlainText.Error(row.Address, SeasonWorldEdit.MaximumAddress, required: false) == null);
        ids.Clear();
        return locationsValid && body.Chapters.All(row => row != null && row.Id != Guid.Empty && ids.Add(row.Id)
            && PlainText.Error(row.Title, SeasonWorldEdit.MaximumTitle) == null
            && PlainText.Error(row.Body, SeasonWorldEdit.MaximumChapterBody, multiline: true) == null);
    }

    private async Task<IResult> ImageAsync(HttpContext http, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(http, ct)).CharacterId;
        var (season, _) = await seasons.RequireAsync(id, actor, ct);
        ApiFault.Require(season.WorldImageAssetId != null, 404, "not_found", "No season artwork.");
        http.Response.Headers.ETag = ImageETag(season);
        return await MediaAssets.ReadAsync(http, db, id, season.WorldImageAssetId!.Value, ImagePurpose, "Refresh to load the latest season artwork.", ct);
    }

    private async Task<IResult> ChangeImageAsync(HttpContext http, Guid id, bool upload, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(http, ct)).CharacterId;
        var (initial, initialMember) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Action(initial, initialMember, "season.moderate");
        var image = upload
            ? await StaticImageUpload.ReadAsync(http, SeasonWorldGuide.MaximumImageBytes, 2048, 1024, SeasonWorldGuide.MaximumImageBytes, ct)
            : null;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + id], ct);
        await db.Entry(initial).ReloadAsync(ct);
        await db.Entry(initialMember).ReloadAsync(ct);
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Action(season, member, "season.moderate");
        var body = MediaAssets.Fingerprint(image);
        var replay = await commands.ReplayAsync(http, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        RequireEditable(season);
        CommandStore.Match(http, ImageETag(season));
        var previous = season.WorldImageAssetId;
        season.WorldImageAssetId = MediaAssets.Add(db, id, image, ImagePurpose);
        season.WorldImageVersion++;
        var op = commands.New(http, scope, body, actor, id, upload ? "season.world.image.replace" : "season.world.image.remove");
        op.Summary = upload ? "Updated season artwork." : "Removed season artwork.";
        http.Response.Headers.ETag = ImageETag(season);
        var result = await commands.SaveAsync(http, op, new CommandResult<SeasonWorldGuide>(op.Id, View(season)), ct);
        await MediaAssets.RemoveAsync(db, id, previous, ImagePurpose, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static string ImageETag(CommunityRow season) => CommandStore.ETag("world-image", season.Id, season.WorldImageVersion);
    private static void RequireEditable(CommunityRow season) =>
        ApiFault.Require(season.SeasonState != "archived", 409, "season_archived", "Archived seasons are read-only.");
}
