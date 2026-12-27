using AmorRP.Contracts.Inventory;

namespace AmorRP.Contracts.Combat;

public sealed record DeathPolicy(int BaseDc = 10, int Increment = 2, int WeaknessMinutes = 7200,
    int DeathMinutes = 1440, MoodleEffect? DeadEffect = null, MoodleEffect? WeaknessEffect = null,
    bool ShowDowned = true, bool ShowWeakness = true, bool ShowDead = true)
{
    public const int MaxMinutes = 525600;
    public MoodleEffect WeaknessMoodle() => WeaknessEffect ?? new("Weakness", "", 200001, 90, true);

    public MoodleEffect WeaknessMoodle(long penalty)
    {
        var effect = WeaknessMoodle();
        var suffix = $"Death save DC +{penalty}";
        return effect with { Description = string.IsNullOrWhiteSpace(effect.Description)
            ? suffix : $"{effect.Description.TrimEnd()}\n\n{suffix}" };
    }

    public MoodleEffect DeadMoodle() => DeadEffect ?? new("Dead", "You have fallen. Await revival or resurrection.", 200001, 90, true);
}

public sealed record DeathState(long Dc, int Successes, int Failures, DateTimeOffset? DeadUntil,
    DateTimeOffset? WeakUntil, long Penalty, Guid? BattleId = null, Guid? TurnId = null);

public sealed record DeathSave(int Version, Guid? SessionId = null, Guid? TurnId = null);
public sealed record DeathResult(int Die, long Dc, int Successes, int Failures, string Outcome, CombatSheet Sheet);
