using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Features.Combat;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Moodles;

// A character's mechanical effects and Moodle icons come from the same source revisions.
// Turn counters are stored in the encounter and never become timed status grants.
public sealed class ActiveEffectResolver(AmorDbContext db, SessionProximity proximity)
{
    internal sealed record Resolved(Guid GrantId, StatusEffect Effect, DateTimeOffset? ExpiresAt,
        SessionProximity.Active? Nearby = null, int? Remaining = null)
    {
        public ActiveCombatEffect? Modifier()
        {
            if (Nearby != null) return Effect.Amount == 0 ? null : Nearby.Modifier();
            if (Effect.Modifier == "dot" || Effect.Amount == 0) return null;
            return new(Effect.Name, Effect.Modifier, Effect.Amount, Effect.Ability,
                ExpiresAt ?? DateTimeOffset.MaxValue, WhileCarried: ExpiresAt == null && Remaining == null, RemainingStacks: Remaining);
        }

        public MoodleGrant? Moodle()
        {
            if (Effect.Moodle is not { } icon) return null;
            if (Nearby != null && Effect.Proximity?.Mode == "pack")
                icon = MoodleService.WithPowerCount(icon, Nearby.Stacks);
            return new(GrantId, icon, ExpiresAt, Remaining ?? (Effect.Proximity?.Mode == "pack" ? Nearby?.Stacks : null) ?? 1);
        }
    }

    internal sealed record Result(List<Resolved> Effects, SessionUnit? Unit);

    internal async Task<Result> ReadAsync(Guid season, Guid actor, DateTimeOffset now, CancellationToken ct,
        PlaySessionRow? room = null, StatusEffectGrantRow[]? statuses = null)
    {
        var effects = new List<Resolved>();
        Guid Key(string kind, Guid source) => MoodleService.EffectId(season, actor, kind, source.ToString("N"));
        statuses ??= await StatusEffectService.ReadGrantsAsync(db, season, [actor], now, ct);
        foreach (var row in statuses)
            if (row.CommunityId == season && StatusEffectService.Decode(row.EffectJson) is { Proximity: null } effect)
            {
                var clock = GrantClock.Read(row);
                effects.Add(new(row.Id, clock?.Project(effect) ?? effect, clock is { Next: null } ? null : row.ExpiresAt, Remaining: clock?.Remaining));
            }

        foreach (var item in await CarriedItemEffects.ReadAsync(db, season, actor, ct))
            if (item.Effect.Proximity == null)
                effects.Add(new(Key("carried-item", item.DefinitionId), item.Effect, null));

        // The board preview always uses the room being viewed. Personal and combat reads
        // prefer the active battle, then the selected joined room outside initiative.
        room ??= await PlaySessionService.BattleFor(db, season, actor, ct)
            ?? await PlaySessionService.SelectedTerrainRoom(db, season, actor, ct);
        SessionUnit? unit = null;
        if (room != null)
        {
            unit = PlaySessionService.Turns(room)?.Order.FirstOrDefault(u => u.Player == actor);
            if (PlaySessionService.ReadFigurines(room).FirstOrDefault(f => f.OwnerId == actor) is { } pawn &&
                await db.Seasons.FindAsync([season], ct) is { } community &&
                PlaySessionService.Underfoot(room, community, pawn.Index) is { Mode: "automatic", Always: { Length: > 0 } links })
            {
                var ids = links.Select(l => l.Id).ToArray();
                var revisions = await db.StatusEffectRevisions.AsNoTracking()
                    .Where(r => r.CommunityId == season && ids.Contains(r.Id))
                    .Select(r => new { r.Id, r.Revision, r.EffectJson })
                    .ToDictionaryAsync(r => new StatusEffectReference(r.Id, r.Revision), r => r.EffectJson, ct);
                foreach (var link in links)
                    if (revisions.TryGetValue(link, out var json) && StatusEffectService.Decode(json) is { } effect)
                        effects.Add(new(Key("terrain", link.Id), effect, null));
            }
        }

        foreach (var nearby in await proximity.ReadAsync(season, actor, ct))
            effects.Add(new(Key(nearby.ForBearer ? "aura-bearer" : "proximity", nearby.SourceEffectId),
                nearby.Effect, nearby.WhileGranted ? null : nearby.ExpiresAt, nearby));
        return new(effects, unit);
    }

    internal static IEnumerable<(string Kind, Guid Source, SessionMoodle Icon)> TurnIcons(SessionUnit? unit)
    {
        if (unit is { Stun: > 0, StunIcon: { } stun })
            yield return ("turn-stun", unit.StunSource ?? unit.Pawn, new(stun, Turns: unit.Stun));
        foreach (var dot in unit?.TurnDamage ?? [])
            if (dot.Moodle is { } icon)
                yield return ("turn-damage", dot.Id, new(icon, Turns: dot.Damage?.Turns));
    }
}
