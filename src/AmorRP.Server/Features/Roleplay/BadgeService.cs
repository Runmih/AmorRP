using System.Text.Json;
using System.Security.Cryptography;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Media;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Roleplay;

public sealed class BadgeService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, SeasonService seasonService, CommandStore commands)
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v2/seasons/{seasonId}/badges/designs", (HttpContext h, Guid seasonId, BadgeService service, CancellationToken ct) => service.Designs(h, seasonId, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/badges/designs", (HttpContext h, Guid seasonId, BadgeService service, CancellationToken ct) => service.Create(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/badges/designs/{designId}", (HttpContext h, Guid seasonId, Guid designId, BadgeService service, CancellationToken ct) => service.Edit(h, seasonId, designId, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/badges/collections/{characterId}", (HttpContext h, Guid seasonId, Guid characterId, Guid? after, BadgeService service, CancellationToken ct) => service.Collection(h, seasonId, characterId, after, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/badges/designs/{designId}/image", (HttpContext h, Guid seasonId, Guid designId, BadgeService service, CancellationToken ct) => service.Image(h, seasonId, designId, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/badges/awards", (HttpContext h, Guid seasonId, BadgeGive body, BadgeService service, CancellationToken ct) => service.Give(h, seasonId, body, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/badges/settings", (HttpContext h, Guid seasonId, BadgeService service, CancellationToken ct) => service.ReadSettings(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/badges/settings", (HttpContext h, Guid seasonId, BadgeLimitEdit body, BadgeService service, CancellationToken ct) => service.SaveSettings(h, seasonId, body, ct));
    }

    private IQueryable<BadgeDesign> Views(IQueryable<BadgeDesignRow> designs) =>
        from design in designs
        join creator in db.Characters on design.CreatorId equals creator.Id
        orderby design.Id
        select new BadgeDesign(design.Id, design.Title, design.Text, design.CreatorId, creator.DisplayName, design.Version);

    private async Task<IResult> Designs(HttpContext h, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        await seasons.RequireAsync(id, actor, ct);
        return Results.Json(await Views(db.BadgeDesigns.Where(row => row.CreatorId == actor)).ToArrayAsync(ct));
    }

    private async Task<IResult> Collection(HttpContext h, Guid id, Guid target, Guid? after, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, _) = await seasons.RequireAsync(id, actor, ct);
        await seasons.TargetAsync(id, target, true, ct);
        if (season.SeasonState != "active") return Results.Json(new BadgeCollection([], null));
        var awards = db.BadgeAwards.Where(row => row.SeasonId == id && row.RecipientId == target);
        if (after is { } anchor) awards = awards.Where(row => row.DesignId.CompareTo(anchor) > 0);
        var designs = from award in awards join design in db.BadgeDesigns on award.DesignId equals design.Id select design;
        const int pageSize = 24;
        var items = await Views(designs).Take(pageSize + 1).ToArrayAsync(ct);
        return Results.Json(items.Length <= pageSize
            ? new BadgeCollection(items, null)
            : new BadgeCollection(items[..pageSize], items[pageSize - 1].Id));
    }

    private async Task<IResult> Image(HttpContext h, Guid id, Guid design, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, _) = await seasons.RequireAsync(id, actor, ct);
        var image = await db.BadgeDesigns.Where(row => row.Id == design && (row.CreatorId == actor
                || season.SeasonState == "active" && db.BadgeAwards.Any(award => award.SeasonId == id && award.DesignId == design)))
            .Select(row => row.Image).SingleOrDefaultAsync(ct);
        ApiFault.Require(image != null, 404, "not_found", "Badge image not found.");
        h.Response.Headers["X-Content-Type-Options"] = "nosniff";
        h.Response.Headers.CacheControl = "private, no-store";
        return Results.Bytes(image!, "image/png");
    }

    private async Task<bool> CanEdit(CommunityRow season, MembershipRow member, CancellationToken ct) =>
        season.SeasonState == "active" && (SeasonAccess.HasAction(season, member, "season.moderate")
            || await seasonService.IsAdministratorAsync(member.CharacterId, ct));

    private async Task<IResult> ReadSettings(HttpContext h, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        var row = await db.BadgeSettings.SingleAsync(ct);
        return Results.Json(new BadgeSettings(row.Limit, row.Version, await CanEdit(season, member, ct)));
    }

    private async Task<IResult> SaveSettings(HttpContext h, Guid id, BadgeLimitEdit edit, CancellationToken ct) =>
        await Change(h, id, edit, "badge.settings", async (season, member, op) =>
        {
            ApiFault.Require(await CanEdit(season, member, ct), 403, "capability_required", "Only a moderator can change the global badge design limit.");
            ApiFault.Require(edit.Limit is >= 0 and <= 100, 422, "invalid_badge_limit", "Choose a design limit from 0 to 100.");
            var row = await db.BadgeSettings.SingleAsync(ct);
            ApiFault.Require(row.Version == edit.Version, 409, "badge_settings_changed", "Refresh the badge settings before saving.");
            row.Limit = edit.Limit;
            row.Version++;
            op.Summary = "Changed the global badge design limit.";
            return new BadgeSettings(row.Limit, row.Version, true);
        }, ct);

    private async Task<IResult> Create(HttpContext h, Guid id, CancellationToken ct)
    {
        var body = await ReadDesignBody<BadgeCreate>(h, ct);
        ValidateDesign(body.Title, body.Text);
        ApiFault.Require(body.Image is { Length: > 0 and <= BadgeCreate.MaximumImageBytes },
            422, "invalid_badge_design", "Choose a static badge image up to 256 KiB.");
        var request = new { body.Title, body.Text, ImageHash = Convert.ToHexString(SHA256.HashData(body.Image)) };
        return await Change(h, id, request, "badge.create", async (_, member, op) =>
        {
            var limit = (await db.BadgeSettings.SingleAsync(ct)).Limit;
            var count = await db.BadgeDesigns.CountAsync(row => row.CreatorId == member.CharacterId, ct);
            ApiFault.Require(count < limit, 409, "badge_limit", "You have reached the lifetime badge design limit.");
            var image = StaticImageUpload.Normalize(body.Image, 1024, BadgeCreate.ArtworkEdge, BadgeCreate.MaximumArtworkBytes);
            var design = new BadgeDesignRow { Id = op.Id, CreatorId = member.CharacterId, Title = body.Title.Trim(), Text = body.Text.Trim(), Image = image.Png };
            db.BadgeDesigns.Add(design);
            op.Summary = "Created badge design " + design.Title + ".";
            return design.Id;
        }, ct);
    }

    private async Task<IResult> Edit(HttpContext h, Guid id, Guid designId, CancellationToken ct)
    {
        var body = await ReadDesignBody<BadgeEdit>(h, ct);
        ValidateDesign(body.Title, body.Text);
        ApiFault.Require(body.Image == null || body.Image is { Length: > 0 and <= BadgeCreate.MaximumImageBytes },
            422, "invalid_badge_design", "Choose a static badge image up to 256 KiB.");
        var request = new { DesignId = designId, body.Title, body.Text, body.Version,
            ImageHash = body.Image == null ? null : Convert.ToHexString(SHA256.HashData(body.Image)) };
        return await Change(h, id, request, "badge.edit", async (_, member, op) =>
        {
            var design = await db.BadgeDesigns.SingleOrDefaultAsync(row => row.Id == designId && row.CreatorId == member.CharacterId, ct);
            ApiFault.Require(design != null, 404, "not_found", "Choose one of your own badge designs.");
            ApiFault.Require(design!.Version == body.Version, 409, "badge_design_changed", "This badge design changed elsewhere. Review the latest version before editing again.");
            design.Title = body.Title.Trim();
            design.Text = body.Text.Trim();
            if (body.Image != null)
                design.Image = StaticImageUpload.Normalize(body.Image, 1024, BadgeCreate.ArtworkEdge, BadgeCreate.MaximumArtworkBytes).Png;
            design.Version++;
            var creator = await db.Characters.Where(row => row.Id == design.CreatorId).Select(row => row.DisplayName).SingleAsync(ct);
            op.Summary = "Updated badge design " + design.Title + ".";
            return new BadgeDesign(design.Id, design.Title, design.Text, design.CreatorId, creator, design.Version);
        }, ct);
    }

    private async Task<T> ReadDesignBody<T>(HttpContext h, CancellationToken ct) where T : class
    {
        await sessions.GetAsync(h, ct);
        const int requestLimit = BadgeCreate.MaximumImageBytes * 4 / 3 + 8192;
        if (h.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
            feature.MaxRequestBodySize = requestLimit;
        ApiFault.Require(!h.Request.ContentLength.HasValue || h.Request.ContentLength <= requestLimit,
            413, "image_too_large", "Badge image exceeds its upload limit.");
        ApiFault.Require(h.Request.HasJsonContentType(), 415, "unsupported_media_type", "Send a badge design as JSON.");
        try
        {
            return await h.Request.ReadFromJsonAsync<T>(ct) ?? throw new ApiFault(422, "invalid_badge_design", "Enter a valid badge design.");
        }
        catch (JsonException) { throw new ApiFault(422, "invalid_badge_design", "Enter a valid badge design."); }
    }

    private static void ValidateDesign(string? title, string? text) =>
        ApiFault.Require(title is { Length: <= BadgeCreate.MaximumTitle } && PlainText.Error(title, BadgeCreate.MaximumTitle) == null
            && text is { Length: <= BadgeCreate.MaximumText } && PlainText.Error(text, BadgeCreate.MaximumText, multiline: true, required: false) == null,
            422, "invalid_badge_design", "Enter a badge title and an optional description within their length limits.");

    private async Task<IResult> Give(HttpContext h, Guid id, BadgeGive body, CancellationToken ct) =>
        await Change(h, id, body, "badge.give", async (_, member, op) =>
        {
            ApiFault.Require(await db.BadgeDesigns.AnyAsync(row => row.Id == body.DesignId && row.CreatorId == member.CharacterId, ct),
                404, "not_found", "Choose one of your own badge designs.");
            await seasons.TargetAsync(id, body.RecipientId, true, ct);
            if (!await db.BadgeAwards.AnyAsync(row => row.SeasonId == id && row.DesignId == body.DesignId && row.RecipientId == body.RecipientId, ct))
                db.BadgeAwards.Add(new BadgeAwardRow { SeasonId = id, DesignId = body.DesignId, RecipientId = body.RecipientId });
            op.SubjectCharacterId = body.RecipientId;
            op.Summary = "Gave a seasonal badge.";
            return body.DesignId;
        }, ct);

    private async Task<IResult> Change<T>(HttpContext h, Guid id, object body, string kind,
        Func<CommunityRow, MembershipRow, OperationRow, Task<T>> apply, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + id, "badge-settings"], ct);
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        var replay = await commands.ReplayAsync(h, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        ApiFault.Require(season.SeasonState == "active", 409, "season_read_only", "Choose the active season.");
        var op = commands.New(h, scope, body, actor, id, kind);
        var result = await commands.SaveAsync(h, op, new CommandResult<T>(op.Id, await apply(season, member, op)), ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
