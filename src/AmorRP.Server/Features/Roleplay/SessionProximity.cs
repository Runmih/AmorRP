using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Server.Features.Combat;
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
    private sealed record WorldSample(uint World, uint Territory, IReadOnlyDictionary<Guid, float> Nearby, DateTimeOffset ExpiresAt);
    private sealed record Neighbor(Guid Id, float Distance, DateTimeOffset ExpiresAt);
    private sealed record Applied(Guid Bearer, StatusEffect Effect, DateTimeOffset ExpiresAt);
    internal sealed record Active(Guid SourceEffectId, StatusEffect Effect, int Stacks, DateTimeOffset ExpiresAt,
        bool ForBearer = false, bool WhileGranted = false)
    {
        public ActiveCombatEffect Modifier() => new(Effect.Name, Effect.Modifier, Effect.Amount * Stacks,
            Effect.Ability, ExpiresAt, Proximity: true);
    }
    private readonly Dictionary<Guid, StatusEffect[]> loadedRules = [];

    internal Task<bool> EnabledAsync(Guid season, CancellationToken ct) =>
        db.StatusEffectRevisions.AnyAsync(row => row.CommunityId == season && row.EffectJson.Contains("\"Proximity\":"), ct);

    internal static bool WorldEnabled(CommunityRow season) => CombatService.Library(season).Skills.Any(spell => spell.AlwaysActive);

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

    internal async Task ObserveWorldAsync(Guid season, Guid actor, WorldProximityReport? report, CancellationToken ct)
    {
        var key = (season, actor, "world");
        if (report is not { CurrentWorldId: > 0, TerritoryId: > 0, Nearby.Length: <= PlaySessionPresence.MaximumParticipants })
        {
            observations.Remove(key);
            return;
        }

        var entries = report.Nearby.Where(entry => entry is { Name.Length: > 0 and <= 80, HomeWorldId.Length: > 0 and <= 10 }
                && float.IsFinite(entry.Distance) && entry.Distance is >= 0 and <= StatusProximity.MaximumRadius)
            .ToLookup(entry => (entry.Name, entry.HomeWorldId), entry => entry.Distance);
        var keys = entries.Select(entry => entry.Key).ToArray();
        var names = keys.Select(entry => entry.Name).Distinct().ToArray();
        var worlds = keys.Select(entry => entry.HomeWorldId).Distinct().ToArray();
        var characters = names.Length == 0 ? [] : await db.Characters.AsNoTracking().Where(row => row.Id != actor
            && names.Contains(row.DisplayName) && worlds.Contains(row.HomeWorldId))
            .Select(row => new { row.Id, row.DisplayName, row.HomeWorldId }).ToArrayAsync(ct);
        var nearby = characters.Where(row => entries.Contains((row.DisplayName, row.HomeWorldId)))
            .ToDictionary(row => row.Id, row => entries[(row.DisplayName, row.HomeWorldId)].Max());
        observations.Set(key, new WorldSample(report.CurrentWorldId, report.TerritoryId, nearby,
            time.GetUtcNow() + ObservationLifetime), ObservationLifetime);
    }

    internal async Task<ActiveCombatEffect[]> EffectsAsync(Guid season, Guid actor, CancellationToken ct) =>
        (await ReadAsync(season, actor, ct)).Where(effect => effect.Effect.Amount != 0).Select(effect => effect.Modifier()).ToArray();

    internal async Task<Active[]> ReadAsync(Guid season, Guid actor, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        observations.TryGetValue<WorldSample>((season, actor, "world"), out var world);
        observations.TryGetValue<Sample>((season, actor), out var session);
        if ((world == null || world.ExpiresAt <= now) && (session == null || session.ExpiresAt <= now)) return [];
        var community = await db.Seasons.FindAsync([season], ct);
        if (community is not { Deleted: false, SeasonState: "active" }) return [];
        var spells = CombatService.Library(community).Skills.Where(spell => spell.AlwaysActive).ToArray();
        var effects = new Dictionary<(Guid Source, bool ForBearer), Active>();
        if (world != null && world.ExpiresAt > now && spells.Length > 0)
            await AddWorldEffectsAsync(community, actor, world, spells, now, effects, ct);
        if (session != null && session.ExpiresAt > now)
            await AddSessionEffectsAsync(season, actor, session, spells, now, effects, ct);
        return effects.Values.ToArray();
    }

    private async Task AddWorldEffectsAsync(CommunityRow season, Guid actor, WorldSample sample, CombatSkill[] spells, DateTimeOffset now,
        Dictionary<(Guid Source, bool ForBearer), Active> effects, CancellationToken ct)
    {
        var neighbors = new List<Neighbor>();
        foreach (var (peer, distance) in sample.Nearby)
            if (observations.TryGetValue<WorldSample>((season.Id, peer, "world"), out var other) && other != null
                && other.World == sample.World && other.Territory == sample.Territory && other.ExpiresAt > now
                && other.Nearby.TryGetValue(actor, out var reverse))
                neighbors.Add(new(peer, Math.Max(distance, reverse), other.ExpiresAt));

        var ids = neighbors.Select(peer => peer.Id).Append(actor).ToArray();
        var members = await db.Memberships.AsNoTracking().Where(row => row.CommunityId == season.Id
            && ids.Contains(row.CharacterId) && row.Status == "active").ToDictionaryAsync(row => row.CharacterId, ct);
        if (!members.ContainsKey(actor)) return;
        var learned = await db.CombatSheets.AsNoTracking().Where(row => row.CommunityId == season.Id && ids.Contains(row.CharacterId))
            .ToDictionaryAsync(row => row.CharacterId, row => row.LearnedSkills, ct);
        var linked = await ResolveEffectsAsync(season.Id, spells.SelectMany(spell => spell.Effects).Select(effect => effect.Status).OfType<StatusEffectReference>(), ct);
        var classes = SeasonClassService.Classes(season);
        var applied = new List<Applied>();
        foreach (var member in members.Values)
        {
            var granted = CombatService.GrantedSkillIds(classes, member, learned.GetValueOrDefault(member.CharacterId) ?? []);
            foreach (var reference in spells.Where(spell => granted.Contains(spell.Id)).SelectMany(spell => spell.Effects)
                         .Select(effect => effect.Status).OfType<StatusEffectReference>().Distinct())
                if (linked.TryGetValue(reference, out var effect) && effect.Proximity != null)
                    applied.Add(new(member.CharacterId, effect, DateTimeOffset.MaxValue));
        }
        var rules = applied.Select(row => row.Effect).DistinctBy(effect => effect.Reference()).ToArray();
        await AddEffectsAsync(season.Id, actor, sample.ExpiresAt, neighbors, members, rules, [], applied, now, effects, true, ct);
    }

    private async Task AddSessionEffectsAsync(Guid season, Guid actor, Sample sample, CombatSkill[] spells, DateTimeOffset now,
        Dictionary<(Guid Source, bool ForBearer), Active> effects, CancellationToken ct)
    {
        var neighbors = new List<Neighbor>();
        foreach (var (peer, distance) in sample.Nearby)
        {
            if (observations.TryGetValue<Sample>((season, peer), out var reciprocal) && reciprocal is { } other
                && other.Room == sample.Room && other.ExpiresAt > now && other.Nearby.TryGetValue(actor, out var reverse))
                neighbors.Add(new(peer, Math.Max(distance, reverse), other.ExpiresAt));
        }
        var ids = neighbors.Select(neighbor => neighbor.Id).Append(actor).ToArray();
        var spellEffects = spells.SelectMany(spell => spell.Effects).Select(effect => effect.Status?.Id).ToHashSet();
        var automatic = (await RulesAsync(season, ct)).Where(effect => !effect.Proximity!.OnUse && !spellEffects.Contains(effect.Id)).ToArray();
        var grants = (await StatusEffectService.ReadGrantsAsync(db, season, ids, now, ct))
            .Select(row => new Applied(row.CharacterId, StatusEffectService.Decode(row.EffectJson)!, row.ExpiresAt));
        var carried = await CarriedItemEffects.ReadAsync(db, season, ids, ct);
        var applied = grants.Concat(ids.SelectMany(id => carried[id].Select(row => new Applied(id, row.Effect, DateTimeOffset.MaxValue))))
            .Where(row => row.Effect.Proximity != null).ToArray();
        var rules = automatic.Concat(applied.Select(row => row.Effect)).DistinctBy(effect => effect.Reference()).ToArray();
        if (rules.Length == 0 || neighbors.Count == 0 && rules.All(effect => effect.Proximity!.SelfEffect == null)) return;
        var members = await (from player in db.PlaySessionPlayers.AsNoTracking()
                             join membership in db.Memberships.AsNoTracking()
                                 on new { CommunityId = player.SeasonId, player.CharacterId }
                                 equals new { membership.CommunityId, membership.CharacterId }
                             where player.SeasonId == season && player.SessionId == sample.Room && player.JoinedAt.HasValue
                                 && player.Selected && ids.Contains(player.CharacterId) && membership.Status == "active"
                             select membership).ToDictionaryAsync(member => member.CharacterId, ct);
        if (!members.ContainsKey(actor)) return;
        await AddEffectsAsync(season, actor, sample.ExpiresAt, neighbors, members, rules,
            automatic.Select(effect => effect.Reference()).ToHashSet(), applied, now, effects, false, ct);
    }

    private async Task AddEffectsAsync(Guid season, Guid actor, DateTimeOffset expiresAt, List<Neighbor> neighbors,
        Dictionary<Guid, MembershipRow> members, StatusEffect[] rules, HashSet<StatusEffectReference> automatic, IEnumerable<Applied> applied,
        DateTimeOffset now, Dictionary<(Guid Source, bool ForBearer), Active> effects, bool whileGranted, CancellationToken ct)
    {
        if (rules.Length == 0) return;
        var ids = members.Keys.ToArray();
        var groupIds = rules.Select(effect => effect.Proximity!.GroupId).OfType<Guid>().Distinct().ToArray();
        var groups = groupIds.Length == 0 ? [] : await (from member in db.GroupMemberships.AsNoTracking()
                           join rpGroup in db.Groups.AsNoTracking() on member.GroupId equals rpGroup.Id
                           where member.CommunityId == season && rpGroup.CommunityId == season && !rpGroup.Deleted
                               && groupIds.Contains(rpGroup.Id) && ids.Contains(member.CharacterId)
                           select new { member.GroupId, member.CharacterId }).ToArrayAsync(ct);
        var byGroup = groups.ToLookup(row => row.GroupId, row => row.CharacterId);

        var selfEffects = await ResolveEffectsAsync(season, rules.Select(effect => effect.Proximity!.SelfEffect).OfType<StatusEffectReference>(), ct);
        var activeByBearer = applied.ToLookup(row => (row.Effect.Reference(), row.Bearer), row => row.ExpiresAt);
        foreach (var effect in rules)
        {
            var rule = effect.Proximity!;
            var reference = effect.Reference();
            var passive = automatic.Contains(reference);
            bool Eligible(Guid id) => members.TryGetValue(id, out var member)
                && (rule.GroupId is { } groupId ? byGroup[groupId].Contains(id) : member.ClassIds.Contains(rule.ClassId!.Value));
            if (rule.Mode == "pack" && !Eligible(actor)) continue;
            DateTimeOffset End(Guid bearer) => passive ? DateTimeOffset.MaxValue
                : activeByBearer[(reference, bearer)].DefaultIfEmpty(DateTimeOffset.MinValue).Max();
            if (rule.SelfEffect is { } self && Eligible(actor)
                && selfEffects.TryGetValue(self, out var personal) && End(actor) > now)
                effects.TryAdd((effect.Id, true), new(effect.Id, personal, 1, Earlier(End(actor), expiresAt), ForBearer: true, WhileGranted: whileGranted));
            var nearby = neighbors.Where(neighbor => neighbor.Distance <= rule.Radius && Eligible(neighbor.Id))
                .Select(neighbor =>
                {
                    var activeUntil = End(rule.Mode == "pack" ? actor : neighbor.Id);
                    return Earlier(activeUntil, neighbor.ExpiresAt);
                }).Where(expiry => expiry > now).OrderDescending().Take(rule.MaximumStacks).ToArray();
            if (nearby.Length == 0) continue;
            // An active older revision remains usable without stacking with the same effect's automatic revision.
            effects.TryAdd((effect.Id, false), new(effect.Id, effect, nearby.Length, Earlier(nearby[^1], expiresAt), WhileGranted: whileGranted));
        }
    }

    private async Task<Dictionary<StatusEffectReference, StatusEffect>> ResolveEffectsAsync(Guid season, IEnumerable<StatusEffectReference> effects, CancellationToken ct)
    {
        var references = effects.ToHashSet();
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
