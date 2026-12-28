using AmorRP.Contracts.Combat;

namespace AmorRP.Contracts.Roleplay;

public sealed record SessionUnit(Guid Pawn, Guid? Player, int Initiative, int Movement, int Stun = 0, Guid? StunSource = null, Inventory.StatusEffect[]? TurnDamage = null, Inventory.MoodleEffect? StunIcon = null);

public sealed record SessionEncounter(Guid TurnId, SessionUnit[] Order, int Index = 0, int Round = 1,
    int Moved = 0, bool Acted = false, string Skipped = "", bool PotionUsed = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public SessionUnit Current => Order[Index];

    public SessionEncounter Advance(ISet<Guid> standing, PlaySessionFigurine[] figures, Action<Guid>? start = null)
    {
        var units = Order.ToArray();
        var skipped = new List<string>();
        var round = Round;
        var index = Index;
        // At least one standing unit is required. Every skipped turn consumes one stun.
        if (!units.Any(unit => standing.Contains(unit.Pawn))) throw new InvalidOperationException("No standing units.");
        while (true)
        {
            index = (index + 1) % units.Length;
            if (index == 0) round++;
            var unit = units[index];
            if (!standing.Contains(unit.Pawn)) continue;
            start?.Invoke(unit.Pawn);
            if (unit.Stun <= 0) return new(Guid.NewGuid(), units, index, round, Skipped: string.Join(", ", skipped.Distinct()));
            skipped.Add(figures.First(f => f.Id == unit.Pawn).Label);
            units[index] = unit with { Stun = unit.Stun - 1 };
        }
    }
}

public static class SessionGrid
{
    public static int Distance(int a, int b, int columns) =>
        Math.Max(Math.Abs(a % columns - b % columns), Math.Abs(a / columns - b / columns));

    public static int Origin(CombatSkill skill, int caster, int aim) =>
        skill.Pattern == null || skill.AnchorAtTarget ? aim : caster;

    public static PlaySessionFigurine[] AimedTargets(PlaySessionFigurine[] pawns, int columns, int caster, int aim,
        CombatSkill skill, bool enemyCaster = false) =>
        Targets(pawns, columns, Origin(skill, caster, aim), skill, AttackPattern.Facing(caster, aim, columns), enemyCaster);

    public static PlaySessionFigurine[] Targets(PlaySessionFigurine[] pawns, int columns, int center, CombatSkill skill, int rotation = 0, bool enemyCaster = false)
    {
        var damage = skill.DamageStatus || skill.TriggerWeaponEffects || skill.Effects.Any(effect => effect.Kind is "damage" or "weapon");
        return pawns.Where(p => (damage != enemyCaster ? p.Enemy is { HitPoints: > 0 } : p.OwnerId.HasValue)
            && (skill.Pattern is { } pattern ? AttackPattern.Covers(pattern, center, p.Index, columns, rotation, skill.PatternSize) : Distance(center, p.Index, columns) <= skill.Radius)).OrderBy(p => p.Index).ToArray();
    }
}
