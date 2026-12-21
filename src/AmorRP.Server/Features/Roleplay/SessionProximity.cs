using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Server.Features.Moodles;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace AmorRP.Server.Features.Roleplay;

public sealed class SessionProximity(AmorDbContext db, IMemoryCache observations, TimeProvider time)
{
    private static readonly TimeSpan ObservationLifetime = TimeSpan.FromSeconds(12);
    private sealed record Sample(Guid Room, IReadOnlyDictionary<Guid, float> Nearby, DateTimeOffset ExpiresAt);
    private sealed record Applied(Guid Bearer, StatusEffect Effect, DateTimeOffset ExpiresAt);
    internal sealed record Active(Guid SourceEffectId, StatusEffect Effect, int Stacks, DateTimeOffset ExpiresAt, bool ForBearer = false)
    {
        public ActiveCombatEffect Modifier() => new(Effect.Name, Effect.Modifier, Effect.Amount * Stacks,
            Effect.Ability, ExpiresAt, Proximity: true);
    }
    private readonly Dictionary<Guid, StatusEffect[]> loadedRules = [];

    internal Task<bool> EnabledAsync(Guid season, CancellationToken ct) =>
        db.StatusEffectRevisions.AnyAsync(row => row.CommunityId == season && row.EffectJson.Contains("\"Proximity\":"), ct);

    private async Task<StatusEffect[]> RulesAsync(Guid season, CancellationToken ct)
    {
        if (loadedRules.TryGetValue(season, out var rules)) return rules;
        var latest = await db.StatusEffectRevisions.AsNoTracking().Where(row => row.CommunityId == season)
            .GroupBy(row => row.Id).Select(group => group.OrderByDescending(row => row.Revision).First()).ToArrayAsync(ct);
        rules = latest.Where(row => !row.Retired && row.EffectJson.Contains("\"Proximity\":", StringComparison.Ordinal))
            .Select(row => StatusEffectService.Decode(row.EffectJson)!).Where(effect => effect.Proximity != null).ToArray();
        loadedRules[season] = rules;
        return rules;
    }

    internal void Observe(Guid season, Guid actor, Guid? activeRoom, PlaySessionPresence? report,
        IEnumerable<PlaySessionPlayerRow> players)
    {
        if (activeRoom == null || activeRoom != report?.SessionId || report.Nearby is not { Length: <= PlaySessionPresence.MaximumParticipants })
        {
            observations.Remove((season, actor));
            return;
        }

        var joined = players.Where(player => player.SessionId == activeRoom && player.JoinedAt.HasValue && player.Selected)
            .Select(player => player.CharacterId).ToHashSet();
        var nearby = report.Nearby.Where(entry => entry != null && entry.CharacterId != actor && joined.Contains(entry.CharacterId)
                && float.IsFinite(entry.Distance) && entry.Distance is >= 0 and <= StatusProximity.MaximumRadius)
            .GroupBy(entry => entry.CharacterId).ToDictionary(group => group.Key, group => group.Max(entry => entry.Distance));
        observations.Set((season, actor), new Sample(activeRoom.Value, nearby, time.GetUtcNow() + ObservationLifetime), ObservationLifetime);
    }

    internal async Task<ActiveCombatEffect[]> EffectsAsync(Guid season, Guid actor, CancellationToken ct) =>
        (await ReadAsync(season, actor, ct)).Where(effect => effect.Effect.Amount != 0).Select(effect => effect.Modifier()).ToArray();

    internal async Task<Active[]> ReadAsync(Guid season, Guid actor, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (!observations.TryGetValue<Sample>((season, actor), out var sample) || sample == null || sample.ExpiresAt <= now) return [];
        var neighbors = new List<(Guid Id, float Distance, DateTimeOffset ExpiresAt)>();
        foreach (var (peer, distance) in sample.Nearby)
        {
            if (observations.TryGetValue<Sample>((season, peer), out var reciprocal) && reciprocal is { } other
                && other.Room == sample.Room && other.ExpiresAt > now && other.Nearby.TryGetValue(actor, out var reverse))
                neighbors.Add((peer, Math.Max(distance, reverse), other.ExpiresAt));
        }
        var ids = neighbors.Select(neighbor => neighbor.Id).Append(actor).ToArray();
        var automatic = (await RulesAsync(season, ct)).Where(effect => !effect.Proximity!.OnUse).ToArray();
        var grants = (await StatusEffectService.ReadGrantsAsync(db, season, ids, now, ct))
            .Select(row => new Applied(row.CharacterId, StatusEffectService.Decode(row.EffectJson)!, row.ExpiresAt));
        var carried = await CarriedItemEffects.ReadAsync(db, season, ids, ct);
        var applied = grants.Concat(ids.SelectMany(id => carried[id].Select(row => new Applied(id, row.Effect, DateTimeOffset.MaxValue))))
            .Where(row => row.Effect.Proximity != null).ToArray();
        var rules = automatic.Concat(applied.Select(row => row.Effect)).DistinctBy(effect => effect.Reference()).ToArray();
        if (rules.Length == 0 || neighbors.Count == 0 && rules.All(effect => effect.Proximity!.SelfEffect == null)) return [];
        var members = await (from player in db.PlaySessionPlayers.AsNoTracking()
                             join membership in db.Memberships.AsNoTracking()
                                 on new { CommunityId = player.SeasonId, player.CharacterId }
                                 equals new { membership.CommunityId, membership.CharacterId }
                             where player.SeasonId == season && player.SessionId == sample.Room && player.JoinedAt.HasValue
                                 && player.Selected && ids.Contains(player.CharacterId) && membership.Status == "active"
                             select membership).ToDictionaryAsync(member => member.CharacterId, ct);
        if (!members.ContainsKey(actor)) return [];
        var groupIds = rules.Select(effect => effect.Proximity!.GroupId).OfType<Guid>().Distinct().ToArray();
        var groups = groupIds.Length == 0 ? [] : await (from member in db.GroupMemberships.AsNoTracking()
                           join rpGroup in db.Groups.AsNoTracking() on member.GroupId equals rpGroup.Id
                           where member.CommunityId == season && rpGroup.CommunityId == season && !rpGroup.Deleted
                               && groupIds.Contains(rpGroup.Id) && ids.Contains(member.CharacterId)
                           select new { member.GroupId, member.CharacterId }).ToArrayAsync(ct);
        var byGroup = groups.ToLookup(row => row.GroupId, row => row.CharacterId);

        var effects = new Dictionary<(Guid Source, bool ForBearer), Active>();
        var selfEffects = await SelfEffectsAsync(season, rules, ct);
        var passiveIds = automatic.Select(effect => effect.Reference()).ToHashSet();
        var activeByBearer = applied.ToLookup(row => (row.Effect.Reference(), row.Bearer), row => row.ExpiresAt);
        foreach (var effect in rules)
        {
            var rule = effect.Proximity!;
            var reference = effect.Reference();
            var passive = passiveIds.Contains(reference);
            bool Eligible(Guid id) => members.TryGetValue(id, out var member)
                && (rule.GroupId is { } groupId ? byGroup[groupId].Contains(id) : member.ClassIds.Contains(rule.ClassId!.Value));
            if (rule.Mode == "pack" && !Eligible(actor)) continue;
            DateTimeOffset End(Guid bearer) => passive ? DateTimeOffset.MaxValue
                : activeByBearer[(reference, bearer)].DefaultIfEmpty(DateTimeOffset.MinValue).Max();
            if (rule.SelfEffect is { } self && Eligible(actor)
                && selfEffects.TryGetValue(self, out var personal) && End(actor) > now)
                effects.TryAdd((effect.Id, true), new(effect.Id, personal, 1, Earlier(End(actor), sample.ExpiresAt), ForBearer: true));
            var nearby = neighbors.Where(neighbor => neighbor.Distance <= rule.Radius && Eligible(neighbor.Id))
                .Select(neighbor =>
                {
                    var activeUntil = End(rule.Mode == "pack" ? actor : neighbor.Id);
                    return Earlier(activeUntil, neighbor.ExpiresAt);
                }).Where(expiry => expiry > now).OrderDescending().Take(rule.MaximumStacks).ToArray();
            if (nearby.Length == 0) continue;
            // An active older revision remains usable without stacking with the same effect's automatic revision.
            effects.TryAdd((effect.Id, false), new(effect.Id, effect, nearby.Length, Earlier(nearby[^1], sample.ExpiresAt)));
        }
        return effects.Values.ToArray();
    }

    private async Task<Dictionary<StatusEffectReference, StatusEffect>> SelfEffectsAsync(Guid season, StatusEffect[] rules, CancellationToken ct)
    {
        var references = rules.Select(effect => effect.Proximity!.SelfEffect).OfType<StatusEffectReference>().ToHashSet();
        if (references.Count == 0) return [];
        var ids = references.Select(reference => reference.Id).Distinct().ToArray();
        var revisions = references.Select(reference => reference.Revision).Distinct().ToArray();
        var rows = await db.StatusEffectRevisions.AsNoTracking()
            .Where(row => row.CommunityId == season && ids.Contains(row.Id) && revisions.Contains(row.Revision))
            .Select(row => new { row.Id, row.Revision, row.EffectJson }).ToArrayAsync(ct);
        return rows.Where(row => references.Contains(new(row.Id, row.Revision)))
            .ToDictionary(row => new StatusEffectReference(row.Id, row.Revision), row => StatusEffectService.Decode(row.EffectJson)!);
    }

    private static DateTimeOffset Earlier(DateTimeOffset first, DateTimeOffset second) => first < second ? first : second;
}
