using Dalamud.Interface;
using System.Numerics;
using System.Text;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Core.Combat;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private string definitionName = "", definitionDescription = "", definitionMessage = "";
    private int definitionCost = 1, definitionCategory, definitionType;
    private CraftingDiscipline recipeDiscipline;
    private CombatGear? recipeGear;
    private StatusEffectReference? recipeStatus;
    private string? useTarget;
    private StatusEffect? pinnedRecipeStatus;
    private AmorRP.Contracts.Inventory.TomeLesson? recipeLesson;
    private int recipeStackSize = 99;
    private string[] RecipeTypes => CraftingTypes.Types(recipeDiscipline);
    private string RecipeType => RecipeTypes[Math.Clamp(definitionType, 0, RecipeTypes.Length - 1)];
    private int RecipeNameLimit => serviceLimits?.DefinitionNameTextElements ?? 80;
    private string? RecipeNameError => PlainText.Error(definitionName, RecipeNameLimit)
        ?? (string.Equals(definitionName.Trim(), "Character Reset Potion", StringComparison.OrdinalIgnoreCase)
            ? "Character Reset Potion is a built-in shop product." : null);
    private void SetRecipeMode(CraftingDiscipline discipline)
    {
        if (recipeDiscipline == discipline) return;
        recipeDiscipline = discipline;
        NewRecipe();
    }
    private bool definitionEnabled = true, definitionPrivate, definitionGroupOnly;
    private Guid? definitionEditId, definitionGroup;
    private int? definitionEditRevision;
    private void SelectRecipe(Definition recipe)
    {
        definitionGroup = recipe.GroupId;
        definitionGroupOnly = recipe.GroupId.HasValue;
        definitionPrivate = recipe.Private;
        useTarget = recipe.Potion.Target;
        pinnedRecipeStatus = recipe.StatusEffect;
        recipeStatus = pinnedRecipeStatus?.Reference();
        recipeGear = recipe.Gear;
        recipeLesson = recipe.Lesson;
        recipeStackSize = recipe.MaxStackSize ?? 99;
        definitionType = Math.Max(0, Array.IndexOf(RecipeTypes, recipe.TypeId));
        definitionEditId = recipe.Id; definitionEditRevision = recipe.Revision; definitionName = recipe.Name;
        definitionDescription = recipe.Description; definitionMessage = recipe.Potion.UseMessage; definitionCost = recipe.Potion.CreationCost; definitionEnabled = recipe.Enabled;
        definitionCategory = Math.Max(0, Array.FindIndex(categories.Where(x => !x.Retired && x.AllowedTypeIds.Contains(RecipeType)).ToArray(), x => x.Id == recipe.CategoryId));
    }
    private void NewRecipe()
    { useTarget = null; definitionPrivate = definitionGroupOnly = false; recipeGear = null; recipeStackSize = 99; recipeLesson = null; recipeStatus = null; pinnedRecipeStatus = null; definitionGroup = null; definitionEditId = null; definitionEditRevision = null; definitionName = definitionDescription = definitionMessage = ""; definitionCost = 1; definitionEnabled = true; definitionCategory = definitionType = 0; }
    private string RecipeAccessLabel(Guid? groupId, bool privateRecipe = false) => privateRecipe ? "Private" : groupId is { } id
        ? communityGroups.FirstOrDefault(group => group.Id == id)?.Name ?? "Group"
        : "Global";

    private void DrawGearRecipeFields(string type)
    {
        if (type == "weapon")
        {
            var gear = recipeGear is { Form: "melee" } current ? current : new CombatGear("melee", "STR", 0, 1, 6);
            var abilities = CombatRules.Abilities.ToArray();
            var ability = Math.Max(0, Array.IndexOf(abilities, gear.Ability));
            var count = gear.DiceCount;
            var sides = gear.DiceSides;
            var twoHanded = gear.TwoHanded;
            var weaponTypes = CombatRules.WeaponTypes.ToArray();
            var weaponType = Array.IndexOf(weaponTypes, gear.WeaponType ?? CombatRules.OtherWeaponType);
            var range = gear.Range;
            if (ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 32
                ? BeginFormColumns("WeaponDice", 0, 1.55f, 1.1f, 1, 1.1f, .85f)
                : BeginFormColumns("CompactWeaponDice", 16, 1, 1))
            {
                ImGui.TableNextColumn();
                FieldLabel("Weapon type");
                ImGui.Combo("##WeaponType", ref weaponType, weaponTypes, weaponTypes.Length);
                ImGui.TableNextColumn();
                FieldLabel("Attack stat");
                ImGui.Combo("##WeaponAbility", ref ability, abilities, abilities.Length);
                ImGui.TableNextColumn();
                FieldLabel("Dice count");
                ImGui.InputInt("##WeaponDiceCount", ref count, 0, 0);
                ImGui.TableNextColumn();
                FieldLabel("Sides per die");
                ImGui.InputInt("##WeaponDiceSides", ref sides, 0, 0);
                ImGui.TableNextColumn();
                FieldLabel("Range");
                ImGui.InputInt("##WeaponRange", ref range, 0, 0);
                ImGui.EndTable();
            }
            ImGui.Checkbox("Two-handed", ref twoHanded);
            recipeGear = gear with { Ability = abilities[ability], DiceCount = Math.Clamp(count, 1, 20),
                DiceSides = Math.Clamp(sides, 1, 200), TwoHanded = twoHanded, WeaponType = weaponTypes[weaponType],
                Range = Math.Clamp(range, 1, 64) };
            var summary = RecipeGearSummary(recipeGear);
            if (AmorRP.Plugin.Services.Ui.UiPanels.FitsOnLine(ImGui.CalcTextSize(summary).X)) ImGui.SameLine();
            ImGui.TextDisabled(summary);
        }
        else if (type == CraftingTypes.TempArmor)
        {
            var value = recipeGear is { Form: CraftingTypes.TempArmor } layer ? layer.Value : 2;
            FieldLabel("Armor HP per piece");
            ImGui.InputInt("##TempArmorHp", ref value);
            recipeGear = new(CraftingTypes.TempArmor, null, Math.Clamp(value, 1, ArmorProtection.MaximumLayer));
        }
        else
        {
            var shield = type == "shield";
            var gear = recipeGear?.Form == type ? recipeGear : new CombatGear(type, null, shield ? 2 : 12);
            var value = gear.Value;
            FieldLabel(shield ? "AC bonus" : "Base AC");
            ImGui.InputInt("##ArmorValue", ref value);
            var mode = gear.DexterityCap switch { null => 0, -1 => 2, _ => 1 };
            var cap = gear.DexterityCap ?? 2;
            if (!shield)
            {
                FieldLabel("DEX modifier");
                ImGui.Combo("##DexMode", ref mode, ["Full", "Capped", "Ignore"], 3);
                if (mode == 1)
                {
                    FieldLabel("Maximum DEX bonus");
                    ImGui.InputInt("##DexCap", ref cap);
                }
            }
            recipeGear = gear with { Value = Math.Clamp(value, shield ? 0 : 10, 25),
                DexterityCap = mode == 0 ? null : mode == 2 ? -1 : Math.Clamp(cap, 0, 50) };
        }
        if (type != CraftingTypes.TempArmor) recipeGear = DrawGearLinks(recipeGear);
    }

    private void DrawRecipeForm()
    {
        var title = definitionEditId == null ? $"New {recipeDiscipline} recipe" : $"Edit {recipeDiscipline} recipe";
        BeginContentCard("RecipeEditor", title);
        ImGui.PushItemWidth(-1);
        var editing = definitions.FirstOrDefault(x => x.Id == definitionEditId);
        DrawRecipeIdentity(readOnly: null, existingDraft: definitionEditId.HasValue);
        var nameError = RecipeNameError;
        var choices = categories.Where(x => !x.Retired && x.AllowedTypeIds.Contains(RecipeType)).ToArray();
        if (choices.Length == 0) Wrapped("No active category accepts this item type. Ask the season owner to check the catalog.");
        definitionCategory = Math.Clamp(definitionCategory, 0, Math.Max(0, choices.Length - 1));
        if (choices.Length > 1) { FieldLabel("Category"); ImGui.Combo("##RecipeCategory", ref definitionCategory, choices.Select(x => x.Name).ToArray(), choices.Length); }
        var descriptionLimit = Math.Min(300, serviceLimits?.DefinitionDescriptionTextElements ?? 300);
        FieldLabel("Description"); WrappedInput("##RecipeDescription", ref definitionDescription, 524288, new(-1, ImGui.GetTextLineHeightWithSpacing() * (CraftingTypes.IsGear(RecipeType) ? 2 : 3)), maximumCharacters: descriptionLimit);
        var descriptionError = PlainText.Error(definitionDescription, descriptionLimit, multiline: true, required: false);
        DrawRecipeNote(descriptionError, $"{PlainText.Characters(definitionDescription)}/{descriptionLimit} characters · optional");
        var isGear = CraftingTypes.IsGear(RecipeType);
        string? messageError = null;
        ImGui.Spacing();
        if (isGear)
        {
            DrawSectionHeading(RecipeType == "weapon" ? "Weapon stats" : "Defense");
            DrawGearRecipeFields(RecipeType);
        }
        else
        {
            FieldLabel("Message posted when used");
            LimitedInput("##RecipeMessage", ref definitionMessage, ChatLimit, LiteralChatText.MaximumBytes + 1);
            messageError = RecipeType == CraftingTypes.Tome && string.IsNullOrWhiteSpace(definitionMessage)
                ? null : LiteralChatText.Error(definitionMessage, ChatLimit);
            DrawRecipeNote(messageError, $"{PlainText.Characters(definitionMessage)}/{ChatLimit} characters · {Encoding.UTF8.GetByteCount(definitionMessage)}/{LiteralChatText.MaximumBytes} bytes");
            if (RecipeType == CraftingTypes.Tome) DrawTomeLesson();
            else recipeStatus = DrawStatusSelector(recipeStatus, EffectUse.Consumable, pinnedRecipeStatus);
        }
        ImGui.Spacing();
        if (CraftingTypes.Alchemy.Contains(RecipeType))
            useTarget = DrawUseTarget(useTarget, StatusRevision(recipeStatus, pinnedRecipeStatus));
        else useTarget = null;
        DrawSectionHeading("Production");
        if (isGear && CraftingTypes.HasStackLimit(RecipeType)
            ? BeginFormColumns("GearProduction", 28, 1, 1, 1.15f)
            : BeginFormColumns("RecipeProduction", 20, 1, 1))
        {
            ImGui.TableNextColumn();
            if (isGear) FieldLabel("Points per unit");
            else ImGui.TextUnformatted(RecipeType == CraftingTypes.Tome ? "Writing points per tome" : $"{recipeDiscipline} points per unit");
            ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 9));
            ImGui.InputInt("##RecipeCost", ref definitionCost);
            if (CraftingTypes.HasStackLimit(RecipeType))
            {
                ImGui.TableNextColumn();
                ImGui.TextUnformatted("Max stack size");
                ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 9));
                if (ImGui.InputInt("##RecipeMaxStack", ref recipeStackSize)) recipeStackSize = Math.Clamp(recipeStackSize, 1, 9999);
            }
            if (isGear)
            {
                ImGui.TableNextColumn();
                ImGui.NewLine();
                ImGui.Checkbox("Allow crafting", ref definitionEnabled);
            }
            ImGui.EndTable();
        }
        var costValid = definitionCost > 0;
        if (!costValid) DrawRecipeNote("Enter a positive whole-point cost.");
        if (!isGear) ImGui.Checkbox("Allow members to create copies of this recipe", ref definitionEnabled);
        var stale = editing != null && editing.Revision != definitionEditRevision;
        if (stale) { Wrapped("This recipe changed on the server. Reload it before saving a new revision."); if (ImGui.Button("Reload saved recipe")) SelectRecipe(editing!); }
        if (editing?.Retired == true) Wrapped("This recipe is retired. Its existing copies still work. Select New recipe to define another.");
        ImGui.BeginDisabled(choices.Length == 0 || nameError != null || descriptionError != null || messageError != null || !costValid
            || definitionGroupOnly && !definitionGroup.HasValue || RecipeType == CraftingTypes.Tome && recipeLesson == null || stale || editing?.Retired == true);
        if (ActionButton(definitionEditId == null ? "Define recipe" : "Save recipe revision"))
        {
            var body = new DefinitionWrite(RecipeType, definitionName, choices[definitionCategory].Id, definitionDescription, definitionEnabled, new(definitionCost, isGear ? "" : definitionMessage, useTarget), definitionGroup,
                isGear || RecipeType == CraftingTypes.Tome ? null : recipeStatus, recipeGear,
                MaxStackSize: CraftingTypes.HasStackLimit(RecipeType) ? recipeStackSize : null,
                TomeSkillId: RecipeType == CraftingTypes.Tome ? LessonSkill(recipeLesson) : null, Private: definitionPrivate,
                TomeClassId: RecipeType == CraftingTypes.Tome ? recipeLesson?.ClassId : null,
                TomeRecipeId: RecipeType == CraftingTypes.Tome ? recipeLesson?.RecipeId : null);
            if (definitionEditId.HasValue) Mutate("PATCH", $"api/v2/seasons/{community!.Id}/item-definitions/{definitionEditId}", body, ETag("definition", definitionEditId.Value, definitionEditRevision ?? 0));
            else Mutate("POST", $"api/v2/seasons/{community!.Id}/item-definitions", body);
        }
        ImGui.EndDisabled();
        if (editing is { Retired: false } && ImGui.CollapsingHeader("Retire this recipe"))
        {
            Wrapped("Stops future production. Existing copies and their messages stay intact.");
            if (ActionButton("Retire selected recipe")) Mutate("POST", $"api/v2/seasons/{community!.Id}/item-definitions/{editing.Id}/retirement", null, ETag("definition", editing.Id, editing.Revision));
        }
        ImGui.PopItemWidth();
        EndContentCard();
    }
    private void DrawTomeLesson()
    {
        ReadSkillLibrary();
        FieldLabel("Teaches");
        Wrapped(recipeLesson?.Name ?? "Choose a lesson");
        var skills = skillEditor.Saved?.Skills ?? [];
        var classes = (classState?.Policy.Classes ?? []).Where(c => c.Visibility == "private").ToArray();
        var recipes = definitions.Where(d => d.Private && CraftingTypes.IsRecipe(d.TypeId) && !d.Retired && d.Id != definitionEditId).ToArray();
        if (CreatorSlot("+ Skill or spell", "abilities", skills.Select(s => s.Id)) is { } skillId)
            recipeLesson = new(skillId, skills.First(s => s.Id == skillId).Name);
        if (CreatorSlot("+ Private class", "classes", classes.Select(c => c.Id)) is { } classId)
            recipeLesson = new(Guid.Empty, classes.First(c => c.Id == classId).Name, ClassId: classId);
        foreach (var kind in Enum.GetValues<CraftingDiscipline>())
        {
            var options = recipes.Where(d => CraftingTypes.Types(kind).Contains(d.TypeId)).ToArray();
            if (options.Length > 0 && CreatorSlot("+ " + kind + " recipe", kind.ToString().ToLowerInvariant(), options.Select(o => o.Id)) is { } recipeId)
                recipeLesson = new(Guid.Empty, options.First(o => o.Id == recipeId).Name, RecipeId: recipeId);
        }
    }

    private static Guid? LessonSkill(TomeLesson? lesson) => lesson is { SkillId: var id } && id != Guid.Empty ? id : null;
}
