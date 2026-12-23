using AmorRP.Contracts.Combat;
using System.Text.Json.Serialization;

namespace AmorRP.Contracts.Seasons;

public sealed record SeasonClass(Guid Id, string Name, string Description, string[] Grants,
    Guid[]? SkillIds = null, ClassCraftingBonuses? Crafting = null, string DownedBehavior = "normal",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int PotionSlots = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? WeaponProficiencies = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int MovementModifier = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Visibility = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? GroupId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int IconId = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ArtworkId = null)
{
    public const int MaximumSkills = 5;
    public const int MovementModifierLimit = 12;
}

public sealed record ClassCraftingBonuses(int Alchemy = 0, int Cooking = 0, int Gathering = 0, int Blacksmithing = 0);
public sealed record ClassPolicy(int Slots, long ResetPrice, SeasonClass[] Classes, int GroupRecipeLimit = 10);
public sealed record ClassSelection(ClassPolicy Policy, int PolicyVersion, Guid[] Selected, int SelectionVersion, bool FreeCorrection, CombatSkill[]? Abilities = null, Guid[]? AvailableClassIds = null);
public sealed record ClassPolicyEdit(int ExpectedVersion, ClassPolicy Policy);
public sealed record ClassSelectionEdit(int PolicyVersion, int SelectionVersion, Guid[] Selected, long ConfirmedPrice);
