namespace AmorRP.Contracts.Inventory;

public sealed record EffectDamage(int Count, int Sides, int Turns);

public sealed record StatusEffectReference(Guid Id, int Revision);

public sealed record StatusDispel(string Kind, Guid? EffectId = null);

public sealed record StatusProximity(string Mode, Guid? GroupId, Guid? ClassId, int Radius, int MaximumStacks,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool OnUse = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StatusEffectReference? SelfEffect = null)
{
    public const int MaximumRadius = 30;
    public const int StackLimit = 10;
    public const int DefaultDuration = 300;
}

public sealed record StatusEffect(Guid Id, int Revision, string Name, int DurationSeconds,
    string Modifier, int Amount, string? Ability, MoodleEffect? Moodle,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StatusDispel? Dispel = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Resource = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool RestoreFull = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool AllowOverflow = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StatusProximity? Proximity = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StatusEffectReference[]? OnKill = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] EffectDamage? Damage = null)
{
    public const string Resurrection = "resurrection";
    public const string Stun = "stun";
    public const string ArmorHp = "armor-hp";
    public const string KillTrigger = "on-kill";
    public const int MaximumKillEffects = 16;
    public bool CanTriggerOnKill() => Modifier is not (KillTrigger or "upgrade" or Resurrection or "dot");
    public bool CanTriggerOnHit() => Proximity == null && Modifier is not (KillTrigger or "upgrade" or Resurrection or "recover");
    public StatusEffectReference Reference() => new(Id, Revision);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanApplyWhileCarried => (DurationSeconds > 0 || Proximity != null)
        && Modifier is "ac" or "attack" or "check" or "stat" or "hunting-risk";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanApplyAsAuraSelf => Proximity == null && DurationSeconds > 0 && (CanApplyWhileCarried || Modifier == "display");
}
