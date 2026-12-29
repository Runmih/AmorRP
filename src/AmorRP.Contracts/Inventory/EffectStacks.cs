namespace AmorRP.Contracts.Inventory;

public sealed record EffectStacks(int Initial, int Maximum, int PowerLimit, bool UseTurns, string Reapply)
{
    public bool ValidFor(StatusEffect effect) => EffectCompatibility.SupportsStacks(effect.Modifier) && effect.Proximity == null
        && effect.DurationSeconds is >= 15 and <= 86400 && Initial >= 1 && Initial <= Maximum && Maximum <= 50
        && PowerLimit is >= 1 and <= 10 && Reapply is "refresh" or "extend" or "replace" or "ignore"
        && (effect.Modifier != "dot" || effect.Damage?.Turns == Initial);
}

// Next is absent while initiative owns the clock. Preserve a partial interval until a turn consumes it.
public sealed record EffectClock(int Remaining, int Power, DateTimeOffset? Next, TimeSpan Left)
{
    public static EffectClock Apply(StatusEffect effect, EffectClock? current, DateTimeOffset now, bool fighting)
    {
        var rule = effect.Stacks!;
        if (current != null && rule.Reapply == "ignore") return current;
        var interval = TimeSpan.FromSeconds(effect.DurationSeconds);
        var power = current == null || rule.Reapply == "replace" ? 1 : Math.Min(rule.PowerLimit, current.Power + 1);
        if (current != null && rule.Reapply == "extend")
            return current with { Remaining = Math.Min(rule.Maximum, current.Remaining + rule.Initial), Power = power };
        return new(rule.Initial, power, fighting && rule.UseTurns ? null : now + interval, interval);
    }

    public (EffectClock? Clock, int Ticks) Advance(StatusEffect effect, DateTimeOffset now, bool fighting, bool turn)
    {
        var interval = TimeSpan.FromSeconds(effect.DurationSeconds);
        var paused = fighting && effect.Stacks!.UseTurns;
        var next = Next ?? now + Left;
        var ticks = Next <= now ? (int)Math.Min(Remaining, 1 + (now - next).Ticks / interval.Ticks) : 0;
        next += interval * ticks;
        if (turn && paused && ticks < Remaining)
        {
            ticks++;
            next = now + interval;
        }
        if (ticks == Remaining) return (null, ticks);
        return (new(Remaining - ticks, Power, paused ? null : next, paused ? next - now : interval), ticks);
    }

    public DateTimeOffset Expiry(StatusEffect effect) =>
        Next?.AddSeconds((Remaining - 1) * effect.DurationSeconds) ?? DateTimeOffset.MaxValue;

    public StatusEffect Project(StatusEffect effect)
    {
        var icon = effect.Moodle;
        if (icon != null)
        {
            var count = $"Remaining: {Remaining}" + (effect.Stacks!.PowerLimit > 1 ? $" · Power: {Power}" : "");
            icon = icon with { Description = (icon.Description.TrimEnd() + "\n\n" + count).TrimStart() };
        }
        return effect with { Amount = effect.Amount * Power, Moodle = icon };
    }
}
