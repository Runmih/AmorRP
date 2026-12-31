using AmorRP.Contracts.Inventory;
using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Combat;

public sealed record CombatGear(string Form, string? Ability, int Value, int DiceCount = 0, int DiceSides = 0, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool TwoHanded = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? WeaponType = null,
    int Range = 1, int? DexterityCap = null, EquipmentRequirements? Requirements = null,
    StatusEffectReference[]? EquippedEffects = null, StatusEffectReference[]? HitEffects = null, Guid[]? GrantedSkills = null);
public sealed record EquipmentRequirements(Dictionary<string, int> Scores, Guid[] Classes, string[] Proficiencies);
public sealed record EquippedItem(Guid HoldingId, string Name, CombatGear Gear);
public sealed record CombatAttackProfile(string Weapon, string Ability, int AbilityModifier, int Proficiency, int StatusModifier,
    int BaseDamage, int DamageDiceCount, int DamageDiceSides, int Range = 1)
{
    public int Accuracy => AbilityModifier + Proficiency + StatusModifier;
    public int DamageBonus => BaseDamage + AbilityModifier;
}
public sealed record CombatSheet(int Version, int[] Scores, int AvailablePoints, int BonusPoints, int HitPoints, int MaxHitPoints,
    int ArmorClass, EquippedItem? Weapon, EquippedItem? Armor, bool CanAttack, int ResetPotions, int SkillLibraryVersion = 0, CombatSkill[]? Skills = null,
    EquippedItem? OffHand = null, Holding?[]? Potions = null, CombatAttackProfile? Attack = null, int Movement = CombatPolicy.DefaultBaseMovement,
    int AbilityPoints = CharacterVitals.DefaultAbilityPoints, int MaxAbilityPoints = CharacterVitals.DefaultAbilityPoints,
    int[]? PermanentScores = null, ActiveCombatEffect[]? ActiveEffects = null,
    EquippedItem? TempArmor = null, int TempArmorQuantity = 0, ArmorProtection? Protection = null, DeathState? Death = null);
public sealed record ArmorProtection(int ItemPoints, int ItemMaximum, int SpellPoints, int SpellMaximum)
{
    public const int MaximumLayer = 200;
    public int Points => ItemPoints + SpellPoints;
    public int Maximum => ItemMaximum + SpellMaximum;
}
public sealed record ArmorDamage(int Absorbed, bool Shattered = false);
public sealed record CombatPolicy(int Version, int StatPoints, MoodleEffect? DownedEffect,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? BaseMovement = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeathPolicy? Death = null)
{
    public const int DefaultBaseMovement = 6;
    public const int MaximumBaseMovement = 24;
}
public sealed record CharacterVitals(int HitPoints, int MaxHitPoints, int Movement,
    int AbilityPoints = CharacterVitals.DefaultAbilityPoints, int MaxAbilityPoints = CharacterVitals.DefaultAbilityPoints,
    ArmorProtection? Protection = null)
{
    public const int DefaultAbilityPoints = 10;
}
public sealed record ActiveCombatEffect(string Name, string Kind, int Amount, string? Ability, DateTimeOffset ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Proximity = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool WhileCarried = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RemainingStacks = null);
public sealed record CombatAllocation(int Version, int[] Points);
public sealed record CombatEquip(int Version, string Slot, Guid? HoldingId)
{
    public const int MaximumPotionSlots = 10;
    public static string PotionSlot(int index) => "potion" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
public sealed record CombatAttack(Guid TargetId, string Destination = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? SessionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? EnemyId = null, Guid? TurnId = null);
public sealed record CombatCheck(string Ability, string Destination = "", Guid? TurnId = null);
public sealed record CombatRoll(string Ability, int Die, int Modifier, int Proficiency, int Total, int StatusModifier = 0);
public sealed record CombatHit(string Attacker, string Target, string Weapon, CombatRoll Roll, int ArmorClass,
    bool Hit, bool Critical, int Damage, int RemainingHp, bool Downed, int RolledDamage = 0, int DamageDiceCount = 0, int DamageDiceSides = 0, bool StayedStanding = false,
    ArmorDamage? Armor = null, string? OnKill = null, int? HpLost = null);
public sealed record CombatHealthEdit(int HitPoints, bool RestoreFull = false);
public sealed record ResetPotionProduct(int Version, long Price, int PerCharacterLimit, int Purchased, int Owned, string? Name = "Character Reset Potion",
    string Description = ResetPotionProduct.DefaultDescription, bool Listed = true)
{
    public const string DefaultDescription = "Refunds allocated stat points and clears your chosen classes. Use it from Home → Character.";
}
public sealed record ResetPotionSettings(int Version, long Price, int PerCharacterLimit,
    string? Name = null, string? Description = null, bool? Listed = null);
public sealed record ResetPotionBuy(int Version);
