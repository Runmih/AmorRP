using System.Text.Json;
using System.Text.Json.Nodes;
using AmorRP.Contracts.Inventory;
using AmorRP.Server.Features.Moodles;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Combat;

// Only the grant snapshot has a clock. Saved revisions and client input cannot supply runtime state.
internal static class GrantClock
{
    internal const string Marker = "\"StackClock\":";
    internal static EffectClock? Read(StatusEffectGrantRow row) =>
        row.EffectJson.Contains(Marker, StringComparison.Ordinal)
            ? JsonNode.Parse(row.EffectJson)!["StackClock"]!.Deserialize<EffectClock>() : null;

    internal static void Write(StatusEffectGrantRow row, StatusEffect effect, EffectClock? clock, DateTimeOffset now)
    {
        var json = JsonSerializer.SerializeToNode(effect)!;
        if (clock != null) json["StackClock"] = JsonSerializer.SerializeToNode(clock);
        row.EffectJson = json.ToJsonString();
        row.ExpiresAt = clock?.Expiry(effect) ?? now;
    }
}

public sealed partial class CombatService
{
    internal async Task AdvanceGrant(StatusEffectGrantRow row, bool fighting, bool turn, DateTimeOffset now, CancellationToken ct)
    {
        if (GrantClock.Read(row) is not { } clock) return;
        var effect = StatusEffectService.Decode(row.EffectJson)!;
        var (next, ticks) = clock.Advance(effect, now, fighting, turn);
        if (clock == next) return;
        GrantClock.Write(row, effect, next, now);
        if (effect.Modifier == "dot")
            for (var i = 0; i < ticks; i++)
                await EffectDamageAsync(row.CommunityId, row.CharacterId, effect, ct, clock.Power);
    }

    internal async Task PlayerClocks(Guid season, Guid actor, bool fighting, bool turn, DateTimeOffset now, CancellationToken ct)
    {
        await db.StatusGrants.Where(r => r.CommunityId == season && r.CharacterId == actor &&
            r.EffectJson.Contains(GrantClock.Marker)).LoadAsync(ct);
        foreach (var row in db.StatusGrants.Local.Where(r => r.CommunityId == season && r.CharacterId == actor).ToArray())
            await AdvanceGrant(row, fighting, turn, now, ct);
    }

    internal static void EnemyClocks(PlaySessionRow room, Guid? turn, DateTimeOffset now)
    {
        foreach (var pawn in PlaySessionService.ReadFigurines(room).Where(p => p.Enemy != null &&
            (turn == null || p.Id == turn) && p.Effects?.Any(e => e.Clock != null) == true))
        {
            var enemy = new SessionEnemy(room, pawn, now);
            enemy.AdvanceClocks(turn.HasValue);
            enemy.Save();
        }
    }

    // Run under the same season lock as commands. Reconcile missed transitions after restarts too.
    public async Task TickEffects(CancellationToken ct)
    {
        var ids = await db.Seasons.Where(s => s.SeasonState == "active" && !s.Deleted &&
            (db.StatusGrants.Any(g => g.CommunityId == s.Id && g.EffectJson.Contains(GrantClock.Marker)) ||
             db.PlaySessions.Any(r => r.SeasonId == s.Id && r.Figurines.Contains("\"Clock\":"))))
            .Select(s => s.Id).ToArrayAsync(ct);
        foreach (var id in ids)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await CommandStore.LockAsync(db, ["season:" + id], ct);
            if (!await db.Seasons.AnyAsync(s => s.Id == id && s.SeasonState == "active" && !s.Deleted, ct)) continue;
            var now = time.GetUtcNow();
            var rooms = await db.PlaySessions.Where(r => r.SeasonId == id &&
                (r.Encounter != null || r.Figurines.Contains("\"Clock\":"))).ToArrayAsync(ct);
            var players = rooms.SelectMany(r => PlaySessionService.Turns(r)?.Order ?? [])
                .Select(u => u.Player).OfType<Guid>().ToHashSet();
            foreach (var row in await db.StatusGrants.Where(g => g.CommunityId == id &&
                g.EffectJson.Contains(GrantClock.Marker)).ToArrayAsync(ct))
                await AdvanceGrant(row, players.Contains(row.CharacterId), false, now, ct);
            foreach (var room in rooms.Where(r => r.Figurines.Contains("\"Clock\":", StringComparison.Ordinal)))
                EnemyClocks(room, null, now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }
}
