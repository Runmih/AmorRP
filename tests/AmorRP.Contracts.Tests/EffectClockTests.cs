using AmorRP.Contracts.Inventory;
using Xunit;

namespace AmorRP.Contracts.Tests;

public sealed class EffectClockTests
{
    private readonly DateTimeOffset start = DateTimeOffset.UnixEpoch;
    private readonly StatusEffect buff = new(Guid.NewGuid(), 1, "Strength", 60, "stat", 2, "STR", null,
        Stacks: new(3, 5, 2, true, "extend"));

    [Fact]
    public void A_partial_interval_survives_combat_until_the_first_consumed_turn()
    {
        var timed = EffectClock.Apply(buff, null, start, false);
        var paused = timed.Advance(buff, start.AddSeconds(40), true, false).Clock!;
        Assert.Null(paused.Next);
        Assert.Equal(20, paused.Left.TotalSeconds);
        var later = start.AddHours(1);
        var resumed = paused.Advance(buff, later, false, false).Clock!;
        Assert.Equal(later.AddSeconds(20), resumed.Next);
        var tick = resumed.Advance(buff, later.AddSeconds(20), false, false);
        Assert.Equal(1, tick.Ticks);
        var turn = tick.Clock!.Advance(buff, later.AddSeconds(25), true, true);
        Assert.Equal(1, turn.Clock!.Remaining);
        Assert.Equal(60, turn.Clock.Left.TotalSeconds);
        Assert.Null(turn.Clock.Advance(buff, later.AddHours(2), true, true).Clock);
    }

    [Theory]
    [InlineData("refresh", 3, 2)]
    [InlineData("extend", 5, 2)]
    [InlineData("replace", 3, 1)]
    [InlineData("ignore", 2, 1)]
    public void Reapplication_controls_duration_and_power_independently(string mode, int duration, int power)
    {
        var effect = buff with { Stacks = buff.Stacks! with { Reapply = mode } };
        var initial = EffectClock.Apply(effect, null, start, true);
        var once = initial.Advance(effect, start, true, true).Clock!;
        var twice = EffectClock.Apply(effect, once, start, true);
        Assert.Equal(duration, twice.Remaining);
        Assert.Equal(2 * power, twice.Project(effect).Amount);
        Assert.True(EffectClock.Apply(effect, twice, start, true).Power <= 2);
    }

    [Fact]
    public void Time_only_stacks_catch_up_once_even_in_combat()
    {
        var timed = buff with { Stacks = buff.Stacks! with { UseTurns = false } };
        var clock = EffectClock.Apply(timed, null, start, true);
        var first = clock.Advance(timed, start.AddSeconds(121), true, true);
        Assert.Equal(2, first.Ticks);
        Assert.Equal(0, first.Clock!.Advance(timed, start.AddSeconds(121), true, true).Ticks);
        Assert.Null(first.Clock.Advance(timed, start.AddDays(1), false, false).Clock);
    }
}
