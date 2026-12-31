using AmorRP.Contracts.Inventory;

namespace AmorRP.Plugin.Services.Game;

// Keep ownership until Moodles confirms removal. Only track IDs issued by Amor RP
// for the current character, never other plugins' effects.
internal sealed class MoodleSyncState
{
    private sealed record Attempt(MoodleGrant Grant, DateTimeOffset RefreshAt, string Outcome, bool Verified);
    private readonly Dictionary<Guid, Attempt> attempts = [];
    private readonly HashSet<Guid> pendingRemoval = [];

    private readonly HashSet<Guid> submitted = [];

    public bool HasTrackedEffects => attempts.Count != 0 || pendingRemoval.Count != 0;

    public void Reset()
    {
        attempts.Clear();
        pendingRemoval.Clear();
        submitted.Clear();
    }

    public List<Guid> Removals(MoodleGrants grants, HashSet<Guid> visible)
    {
        var active = grants.Active.Where(g => g.ExpiresAt == null || g.ExpiresAt > grants.ServerTime)
            .Select(g => g.Id).ToHashSet();
        pendingRemoval.UnionWith(grants.Remove);
        foreach (var id in attempts.Keys.Where(id => !active.Contains(id)).ToArray())
        {
            attempts.Remove(id);
            pendingRemoval.Add(id);
        }
        pendingRemoval.IntersectWith(visible);
        pendingRemoval.ExceptWith(active);
        submitted.IntersectWith(pendingRemoval);
        return [.. pendingRemoval];
    }

    public bool MarkSubmitted(List<Guid> ids)
    {
        var retry = submitted.Overlaps(ids);
        submitted.UnionWith(ids);
        return retry;
    }

    public bool ShouldApply(MoodleGrant grant, DateTimeOffset now, bool visible)
    {
        if (!attempts.TryGetValue(grant.Id, out var previous) || grant != previous.Grant) return true;
        if (!previous.Verified) return now >= previous.RefreshAt;
        return !visible || grant.ExpiresAt == null && now >= previous.RefreshAt;
    }

    public bool Record(MoodleGrant grant, DateTimeOffset now, TimeSpan remaining, string outcome, bool verified)
    {
        var previous = attempts.GetValueOrDefault(grant.Id);
        var seconds = verified && grant.ExpiresAt == null ? remaining.TotalSeconds / 2 : 5;
        attempts[grant.Id] = new(grant, now.AddSeconds(seconds), outcome, verified);
        return previous == null || previous.Outcome != outcome || previous.Grant.Effect != grant.Effect && !verified;
    }
}
