using AmorRP.Contracts.Inventory;
using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Combat;

public sealed record CombatSkill(Guid Id, string Name, string Description, string Kind, string Icon,
    string Target, string Resolution, string RollAbility, int SaveDc, SkillEffect[] Effects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int ApCost = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AlwaysActive = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Range = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Radius = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? Pattern = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool TriggerWeaponEffects = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DamageStatus = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int PatternSize = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AnchorAtTarget = false);

public sealed record SkillEffect(string Kind, int DiceCount = 0, int DiceSides = 0, string? Ability = null, StatusEffectReference? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? WeaponTypes = null);
public sealed record SkillLibrary(int Version, CombatSkill[] Skills);
public sealed record SkillUse(Guid SkillId, int LibraryVersion, Guid? TargetId, string Destination = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? SessionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? EnemyId = null,
    Guid? TurnId = null, int? Center = null, Guid[]? Preview = null, int Rotation = 0);
public sealed record SkillResult(string Skill, string Actor, string Target, string Effect, bool Applied, CombatRoll? Roll,
    int? Difficulty, int RolledEffect, int EffectModifier, int Amount, int RemainingHp, bool StayedStanding, string? AppliedStatus = null,
    string? StatusFailure = null, bool? StatusHasMoodle = null, string? EffectSummary = null, string? RollDetail = null);
