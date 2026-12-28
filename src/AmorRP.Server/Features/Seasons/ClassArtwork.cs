using System.Text.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Seasons;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Media;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Seasons;

public sealed partial class SeasonClassService
{
    private const string ArtworkPurpose = "class_webp";

    public async Task<IResult> ArtworkAsync(HttpContext h, Guid id, Guid classId, Guid asset, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        var entry = Classes(season).FirstOrDefault(c => c.Id == classId && c.ArtworkId == asset);
        ApiFault.Require(entry != null && (SeasonAccess.HasAction(season, member, "classes.edit") ||
            CanSelect(entry, member, await ClassGroupsAsync(id, actor, ct))), 404, "not_found", "No class artwork.");
        var bytes = await db.MediaAssets.Where(x => x.CommunityId == id && x.Id == asset && x.Purpose == ArtworkPurpose)
            .Select(x => x.Png).SingleOrDefaultAsync(ct);
        ApiFault.Require(bytes != null, 404, "not_found", "No class artwork.");
        // Dalamud clients already support PNG on all platforms, including Wine.
        var preview = StaticImageUpload.Normalize(bytes!, 1080, 256, 512 * 1024);
        h.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.Bytes(preview.Png, "image/png");
    }

    public async Task<IResult> ChangeArtworkAsync(HttpContext h, Guid id, Guid classId, bool upload, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (initial, initialMember) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Action(initial, initialMember, "classes.edit");
        var image = upload ? await StaticImageUpload.ReadAsync(h, 8 * 1024 * 1024, 4096, 1080, 2 * 1024 * 1024, ct, webp: true) : null;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + id], ct);
        await db.Entry(initial).ReloadAsync(ct);
        await db.Entry(initialMember).ReloadAsync(ct);
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Action(season, member, "classes.edit");
        var body = MediaAssets.Fingerprint(image);
        var replay = await commands.ReplayAsync(h, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        CommandStore.Match(h, CommandStore.ETag("class-image", classId, season.ClassPolicyVersion));
        var entries = Classes(season);
        var index = Array.FindIndex(entries, e => e.Id == classId);
        ApiFault.Require(index >= 0, 404, "not_found", "Save the class before adding artwork.");
        var previous = entries[index].ArtworkId;
        entries[index] = entries[index] with { ArtworkId = MediaAssets.Add(db, id, image, ArtworkPurpose), IconId = 0 };
        season.ClassCatalog = JsonSerializer.Serialize(entries);
        season.ClassPolicyVersion++;
        var op = commands.New(h, scope, body, actor, id, upload ? "classes.image.replace" : "classes.image.remove");
        op.Summary = upload ? "Updated class artwork." : "Removed class artwork.";
        var result = await commands.SaveAsync(h, op, new CommandResult<ClassSelection>(op.Id, await ViewAsync(season, member, ct)), ct);
        await MediaAssets.RemoveAsync(db, id, previous, ArtworkPurpose, ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
