using AmorRP.Contracts.Inventory;
using AmorRP.Plugin.Services.Game;
using Xunit;

namespace AmorRP.Plugin.Tests;

public sealed class MoodleSyncStateTests
{
    private readonly MoodleSyncState sync = new();
    private readonly DateTimeOffset now = DateTimeOffset.UnixEpoch;
    private readonly MoodleGrant wet = new(Guid.NewGuid(), new("Wet", "", 200001, 60, false), null);

    [Fact]
    public void Leaving_a_tile_retries_unconfirmed_removal_without_touching_unrelated_icons()
    {
        var unrelated = Guid.NewGuid();
        sync.Record(wet, now, TimeSpan.FromSeconds(60), "Applied", true);
        var left = new MoodleGrants([], [], now);
        Assert.Equal(wet.Id, Assert.Single(sync.Removals(left, [wet.Id, unrelated])));
        Assert.True(sync.HasTrackedEffects);
        Assert.False(sync.MarkSubmitted([wet.Id]));
        var retry = sync.Removals(left, [unrelated, wet.Id]);
        Assert.Equal(wet.Id, Assert.Single(retry));
        Assert.True(sync.MarkSubmitted(retry));
        Assert.Empty(sync.Removals(left, [unrelated]));
        Assert.False(sync.HasTrackedEffects);
        Assert.Empty(sync.Removals(left, [unrelated]));
    }

    [Fact]
    public void Reentry_cancels_removal_and_character_change_clears_ownership()
    {
        var left = new MoodleGrants([], [wet.Id], now);
        Assert.Single(sync.Removals(left, [wet.Id]));
        Assert.Empty(sync.Removals(new([wet], [], now), [wet.Id]));
        Assert.True(sync.ShouldApply(wet, now, true));
        sync.Record(wet, now, TimeSpan.FromSeconds(60), "Applied", true);
        sync.Reset();
        Assert.Empty(sync.Removals(new([], [], now), [wet.Id]));
        Assert.False(sync.HasTrackedEffects);
    }

    [Fact]
    public void Application_recovers_from_failed_ipc_or_early_loss_and_renews_continuous_effects()
    {
        sync.Record(wet, now, TimeSpan.FromSeconds(60), "Unavailable", false);
        Assert.False(sync.ShouldApply(wet, now.AddSeconds(1), false));
        Assert.True(sync.ShouldApply(wet, now.AddSeconds(5), false));
        sync.Record(wet, now, TimeSpan.FromSeconds(60), "Applied", true);
        Assert.True(sync.ShouldApply(wet, now.AddSeconds(6), false));
        Assert.False(sync.ShouldApply(wet, now.AddSeconds(6), true));
        Assert.True(sync.ShouldApply(wet, now.AddSeconds(30), true));
        var timed = wet with { ExpiresAt = now.AddSeconds(60) };
        Assert.True(sync.ShouldApply(timed, now, true));
        sync.Record(timed, now, TimeSpan.FromSeconds(60), "Applied", true);
        Assert.False(sync.ShouldApply(timed, now.AddSeconds(30), true));
        Assert.True(sync.ShouldApply(timed with { Stacks = 3 }, now, true));
    }

    [Fact]
    public void Reconnecting_after_expiry_removes_only_the_expired_grant_and_keeps_renewed_grants()
    {
        var timed = wet with { ExpiresAt = now.AddMinutes(1) };
        sync.Record(timed, now, TimeSpan.FromMinutes(1), "Applied", true);
        var reconnect = now.AddMinutes(2);
        var visible = new HashSet<Guid> { timed.Id, Guid.NewGuid() };
        Assert.Equal(timed.Id, Assert.Single(sync.Removals(new([timed], [], reconnect), visible)));
        var renewed = timed with { ExpiresAt = reconnect.AddMinutes(1) };
        Assert.Empty(sync.Removals(new([renewed], [timed.Id], reconnect), visible));
        Assert.True(sync.ShouldApply(renewed, reconnect, true));
    }
}
