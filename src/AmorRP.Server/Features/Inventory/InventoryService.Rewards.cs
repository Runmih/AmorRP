using AmorRP.Contracts.Common;
using AmorRP.Contracts.Inventory;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Inventory;

public sealed partial class InventoryService
{
    public async Task<IResult> RewardCountsAsync(HttpContext h, Guid seasonId, Guid characterId, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, member) = await communities.RequireAsync(seasonId, actor, ct);
        SeasonAccess.Action(season, member, ItemReward.Permission);
        await communities.TargetAsync(seasonId, characterId, true, ct);
        var counts = await db.Holdings.Where(x => x.CommunityId == seasonId && x.CharacterId == characterId
                && x.DefinitionId != null && x.Quantity > 0)
            .GroupBy(x => x.DefinitionId!.Value)
            .Select(group => new { Id = group.Key, Total = group.Sum(x => (long)x.Quantity) })
            .ToDictionaryAsync(x => x.Id, x => x.Total, ct);
        return Results.Json(counts);
    }

    public async Task<IResult> RewardAsync(HttpContext h, Guid seasonId, ItemReward body, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + seasonId], ct);
        var (season, member) = await communities.RequireAsync(seasonId, actor, ct);
        SeasonAccess.Action(season, member, ItemReward.Permission);
        var replay = await commands.ReplayAsync(h, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        Quantity(body.Quantity, creation: true);
        await communities.TargetAsync(seasonId, body.CharacterId, true, ct);
        var definition = await db.Definitions.SingleOrDefaultAsync(item => item.CommunityId == seasonId
            && item.Id == body.DefinitionId && !item.Retired, ct);
        ApiFault.Require(definition != null, 404, "not_found", "Choose an active item from this season.");
        ApiFault.Require(definition!.Revision == body.ExpectedRevision, 409, "definition_changed", "Review the updated item.");
        var revision = await db.DefinitionRevisions.SingleAsync(item => item.CommunityId == seasonId
            && item.DefinitionId == definition.Id && item.Revision == definition.Revision, ct);
        var holding = await delivery.AddAsync(seasonId, body.CharacterId, definition, revision, body.Quantity, ct);
        season.InventoryVersion++;
        var op = commands.New(h, scope, body, actor, seasonId, "inventory.reward");
        op.SubjectCharacterId = body.CharacterId;
        op.Summary = $"Granted {body.Quantity} × {revision.Name}.";
        var result = await commands.SaveAsync(h, op, new CommandResult<Holding>(op.Id, View(holding)), ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
