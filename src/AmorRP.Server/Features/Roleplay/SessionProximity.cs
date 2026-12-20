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
    private readonly Dictionary<Guid, StatusEffect[]> loadedRules = [];

    internal async Task<bool> EnabledAsync(Guid season, CancellationToken ct) =>
        (await RulesAsync(season, ct)).Length > 0;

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
        if (nearby.Count == 0) observations.Remove((season, actor));
        else observations.Set((season, actor), new Sample(activeRoom.Value, nearby, time.GetUtcNow() + ObservationLifetime), ObservationLifetime);
    }

    internal async Task<ActiveCombatEffect[]> EffectsAsync(Guid season, Guid actor, CancellationToken ct)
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
        if (neighbors.Count == 0) return [];
        var rules = await RulesAsync(season, ct);
        if (rules.Length == 0) return [];

        var ids = neighbors.Select(neighbor => neighbor.Id).Append(actor).ToArray();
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

        var effects = new List<ActiveCombatEffect>();
        foreach (var effect in rules)
        {
            var rule = effect.Proximity!;
            bool Eligible(Guid id) => members.TryGetValue(id, out var member)
                && (rule.GroupId is { } groupId ? byGroup[groupId].Contains(id) : member.ClassIds.Contains(rule.ClassId!.Value));
            if (rule.Mode == "pack" && !Eligible(actor)) continue;
            var nearby = neighbors.Where(neighbor => neighbor.Distance <= rule.Radius && Eligible(neighbor.Id))
                .OrderByDescending(neighbor => neighbor.ExpiresAt).Take(rule.MaximumStacks).ToArray();
            if (nearby.Length == 0) continue;
            var lastObservation = nearby[^1].ExpiresAt;
            var expiry = lastObservation < sample.ExpiresAt ? lastObservation : sample.ExpiresAt;
            effects.Add(new(effect.Name, effect.Modifier, effect.Amount * nearby.Length, effect.Ability, expiry, Proximity: true));
        }
        return effects.ToArray();
    }
}
