namespace AmorRP.Contracts.Inventory;

// Only the stable modifier string crosses the wire. These enums are internal to the application.
public enum EffectKind
{
    Display, ArmorClass, Attack, Check, Stat, Dispel, Upgrade, Recover,
    HuntingRisk, ArmorHp, OnKill, Stun, Resurrection, Damage, DamageOverTime
}

public enum EffectUse
{
    TerrainAlways, TerrainTurnStart, TerrainTrap, Equipment, AuraBearer, Carried, WeaponHit, OnKill, Skill, Consumable,
    HuntingInjury, DispelTarget, Proximity
}

public static class EffectCompatibility
{
    private sealed record Rule(string Modifier, string Label,
        bool TerrainAlways, bool TerrainTurnStart, bool TerrainTrap, bool Equipment, bool AuraBearer,
        bool Carried, bool WeaponHit, bool OnKill, bool Skill, bool Consumable,
        bool HuntingInjury, bool DispelTarget, bool Proximity, bool DurationStacks);

    // Ignore unnamed numeric values only. Missing named cases must fail compilation (CS8509).
#pragma warning disable CS8524
    private static Rule Define(EffectKind kind) => kind switch
    {
        EffectKind.Display => new("display", "Moodle only",
            TerrainAlways: true, TerrainTurnStart: false, TerrainTrap: true, Equipment: true, AuraBearer: true,
            Carried: false, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: false, DurationStacks: true),
        EffectKind.ArmorClass => new("ac", "Armor class",
            TerrainAlways: true, TerrainTurnStart: true, TerrainTrap: true, Equipment: true, AuraBearer: true,
            Carried: true, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: true, DurationStacks: true),
        EffectKind.Attack => new("attack", "Attack rolls",
            TerrainAlways: true, TerrainTurnStart: true, TerrainTrap: true, Equipment: true, AuraBearer: true,
            Carried: true, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: true, DurationStacks: true),
        EffectKind.Check => new("check", "Ability checks",
            TerrainAlways: true, TerrainTurnStart: true, TerrainTrap: true, Equipment: true, AuraBearer: true,
            Carried: true, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: true, DurationStacks: true),
        EffectKind.Stat => new("stat", "Ability score",
            TerrainAlways: true, TerrainTurnStart: true, TerrainTrap: true, Equipment: true, AuraBearer: true,
            Carried: true, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: true, DurationStacks: true),
        EffectKind.Dispel => new("dispel", "Dispel",
            TerrainAlways: false, TerrainTurnStart: false, TerrainTrap: false, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: false, DispelTarget: false, Proximity: false, DurationStacks: false),
        EffectKind.Upgrade => new("upgrade", "Permanent upgrade",
            TerrainAlways: false, TerrainTurnStart: false, TerrainTrap: false, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: false, OnKill: false, Skill: false, Consumable: true,
            HuntingInjury: false, DispelTarget: false, Proximity: false, DurationStacks: false),
        EffectKind.Recover => new("recover", "Recovery",
            TerrainAlways: false, TerrainTurnStart: true, TerrainTrap: true, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: false, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: false, DispelTarget: false, Proximity: false, DurationStacks: false),
        EffectKind.HuntingRisk => new("hunting-risk", "Hunting Risk",
            TerrainAlways: false, TerrainTurnStart: false, TerrainTrap: false, Equipment: true, AuraBearer: true,
            Carried: true, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: true, DurationStacks: true),
        EffectKind.ArmorHp => new(StatusEffect.ArmorHp, "Armor HP",
            TerrainAlways: false, TerrainTurnStart: false, TerrainTrap: false, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: false, DurationStacks: false),
        EffectKind.OnKill => new(StatusEffect.KillTrigger, "On kill",
            TerrainAlways: false, TerrainTurnStart: false, TerrainTrap: false, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: false, OnKill: false, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: false, DurationStacks: false),
        EffectKind.Stun => new(StatusEffect.Stun, "Stun",
            TerrainAlways: false, TerrainTurnStart: true, TerrainTrap: true, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: true, DispelTarget: true, Proximity: false, DurationStacks: false),
        EffectKind.Resurrection => new(StatusEffect.Resurrection, "Resurrection",
            TerrainAlways: false, TerrainTurnStart: false, TerrainTrap: false, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: false, OnKill: false, Skill: true, Consumable: true,
            HuntingInjury: false, DispelTarget: false, Proximity: false, DurationStacks: false),
        EffectKind.Damage => new("damage", "Damage",
            TerrainAlways: false, TerrainTurnStart: true, TerrainTrap: true, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: true, OnKill: true, Skill: true, Consumable: true,
            HuntingInjury: false, DispelTarget: false, Proximity: false, DurationStacks: false),
        EffectKind.DamageOverTime => new("dot", "Damage over turns",
            TerrainAlways: false, TerrainTurnStart: true, TerrainTrap: true, Equipment: false, AuraBearer: false,
            Carried: false, WeaponHit: true, OnKill: false, Skill: true, Consumable: true,
            HuntingInjury: false, DispelTarget: true, Proximity: false, DurationStacks: true),
    };

    private static readonly Dictionary<string, Rule> Rules =
        Enum.GetValues<EffectKind>().Select(Define).ToDictionary(r => r.Modifier, StringComparer.Ordinal);

    public static IReadOnlyList<(string Modifier, string Label)> Choices { get; } =
        Array.AsReadOnly(Rules.Values.Select(r => (r.Modifier, r.Label)).ToArray());

    public static bool SupportsStacks(string kind) => Rules.TryGetValue(kind, out var rule) && rule.DurationStacks;

    public static bool IsKnown(string? modifier) => modifier != null && Rules.ContainsKey(modifier);

    public static bool Supports(this StatusEffect effect, EffectUse use)
    {
        if (effect.Modifier == null || !Rules.TryGetValue(effect.Modifier, out var rule)) return false;
        var direct = effect.Proximity == null;
        var timed = effect.DurationSeconds > 0;
        var terrainTrigger = direct && (effect.Modifier != "recover" || effect.Resource is "hp" or "ap");
        return use switch
        {
            EffectUse.TerrainAlways => rule.TerrainAlways && direct && timed,
            EffectUse.TerrainTurnStart => rule.TerrainTurnStart && terrainTrigger,
            EffectUse.TerrainTrap => rule.TerrainTrap && terrainTrigger,
            EffectUse.Equipment => rule.Equipment && direct && timed,
            EffectUse.AuraBearer => rule.AuraBearer && direct && timed,
            EffectUse.Carried => rule.Carried && (timed || !direct),
            EffectUse.WeaponHit => rule.WeaponHit && direct,
            EffectUse.OnKill => rule.OnKill,
            EffectUse.Skill => rule.Skill,
            EffectUse.Consumable => rule.Consumable,
            EffectUse.HuntingInjury => rule.HuntingInjury && timed,
            EffectUse.DispelTarget => rule.DispelTarget && (timed || effect.Modifier == "dot"),
            EffectUse.Proximity => rule.Proximity,
        };
    }
#pragma warning restore CS8524
}
