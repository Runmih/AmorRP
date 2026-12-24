using AmorRP.Contracts.Seasons;
using Microsoft.Extensions.Caching.Memory;

namespace AmorRP.Server.Features.Authentication;

// Temporary text belongs to one uninterrupted login. No location or message history.
public sealed class PlayerPresence(IMemoryCache cache, TimeProvider time)
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(45);
    private readonly object gate = new();
    private sealed record Connection(DateTimeOffset Seen, Guid? Season = null, RpAvailability? Details = null);

    private Connection? Read(Guid session) =>
        cache.Get<Connection>((typeof(Connection), session)) is { } row && time.GetUtcNow() - row.Seen < Grace ? row : null;

    public void Touch(Guid session, Guid? season = null, RpAvailability? update = null)
    {
        lock (gate)
        {
            var now = time.GetUtcNow();
            var row = update == null ? (Read(session) ?? new Connection(now)) with { Seen = now }
                : new Connection(now, season, update.Available ? update : null);
            cache.Set((typeof(Connection), session), row, Grace);
        }
    }

    public bool Online(Guid session, Guid season, out RpAvailability? details)
    {
        var row = Read(session);
        details = row?.Season == season ? row.Details : null;
        return row != null;
    }
}
