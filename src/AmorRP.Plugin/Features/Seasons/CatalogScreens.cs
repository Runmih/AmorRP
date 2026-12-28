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
            FieldLabel("Weapon type");
            ImGui.Combo("##WeaponType", ref weaponType, weaponTypes, weaponTypes.Length);
            if (BeginFormColumns("WeaponDice", 23, 1.45f, .75f, 1))
            {
                ImGui.TableNextColumn();
                FieldLabel("Attack & damage stat");
                ImGui.Combo("##WeaponAbility", ref ability, abilities, abilities.Length);
                ImGui.TableNextColumn();
                FieldLabel("Dice count");
                ImGui.InputInt("##WeaponDiceCount", ref count);
                ImGui.TableNextColumn();
                FieldLabel("Sides per die");
                ImGui.InputInt("##WeaponDiceSides", ref sides);
                ImGui.EndTable();
            }
            ImGui.Checkbox("Two-handed", ref twoHanded);
            var range = gear.Range;
            ImGui.InputInt("Attack range", ref range);
            recipeGear = gear with { Ability = abilities[ability], DiceCount = Math.Clamp(count, 1, 20),
                DiceSides = Math.Clamp(sides, 1, 200), TwoHanded = twoHanded, WeaponType = weaponTypes[weaponType],
                Range = Math.Clamp(range, 1, 64) };
            ImGui.TextDisabled(RecipeGearSummary(recipeGear));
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
            ImGui.InputInt(shield ? "AC bonus" : "Base AC", ref value);
            var mode = gear.DexterityCap switch { null => 0, -1 => 2, _ => 1 };
            var cap = gear.DexterityCap ?? 2;
            if (!shield)
            {
                ImGui.Combo("DEX modifier", ref mode, ["Full", "Capped", "Ignore"], 3);
                if (mode == 1) ImGui.InputInt("Maximum DEX bonus", ref cap);
            }
            recipeGear = gear with { Value = Math.Clamp(value, shield ? 0 : 10, 25),
                DexterityCap = mode == 0 ? null : mode == 2 ? -1 : Math.Clamp(cap, 0, 50) };
        }
        if (type != CraftingTypes.TempArmor) recipeGear = DrawGearLinks(recipeGear);
    }

    private CombatGear DrawGearLinks(CombatGear gear)
    {
        ReadSkillLibrary();
        ReadStatusEffects();
        var worn = GearChoices("While equipped", gear.EquippedEffects ?? [],
            statusEffects.Where(x => x.CanApplyAsAuraSelf).Select(x => (x.Reference(), x.Name)));
        var hit = gear.Form == "melee" ? GearChoices("On hit", gear.HitEffects ?? [],
            statusEffects.Where(x => x.CanTriggerOnHit()).Select(x => (x.Reference(), x.Name))) : null;
        var granted = GearChoices("Granted skills and spells", gear.GrantedSkills ?? [],
            (skillEditor.Saved?.Skills ?? []).Select(x => (x.Id, x.Name)));
        var req = gear.Requirements ?? new(new(), [], []);
        if (ImGui.CollapsingHeader("Requirements"))
        {
            var scores = new Dictionary<string, int>(req.Scores);
            foreach (var stat in CombatRules.Abilities)
            {
                var score = scores.GetValueOrDefault(stat);
                if (ImGui.InputInt($"Minimum {stat}", ref score))
                {
                    if (score <= 0) scores.Remove(stat);
                    else scores[stat] = Math.Min(score, CombatRules.MaximumScore);
                }
            }
            req = new(scores, GearChoices("Any listed class", req.Classes,
                (classState?.Policy.Classes ?? []).Select(x => (x.Id, x.Name))),
                GearChoices("Required proficiencies", req.Proficiencies, CombatRules.WeaponTypes.Select(x => (x, x))));
        }
        return gear with { EquippedEffects = worn, HitEffects = hit, GrantedSkills = granted, Requirements = req };
    }

    private static T[] GearChoices<T>(string title, T[] values, IEnumerable<(T Key, string Name)> options) where T : notnull
    {
        ImGui.PushID(title);
        var choices = options.ToDictionary(x => x.Key, x => x.Name);
        ImGui.TextUnformatted(title);
        foreach (var key in values)
        {
            if (ImGui.SmallButton($"Remove##{key}")) values = values.Where(x => !x.Equals(key)).ToArray();
            ImGui.SameLine();
            ImGui.TextUnformatted(choices.GetValueOrDefault(key) ?? "Saved selection");
        }
        if (ImGui.BeginCombo("##add", "+ Add"))
        {
            foreach (var (key, name) in choices.OrderBy(x => x.Value))
                if (!values.Contains(key) && ImGui.Selectable($"{name}##{key}")) values = [.. values, key];
            ImGui.EndCombo();
        }
        ImGui.PopID();
        return values;
    }

    private void DrawCatalogEditor()
    {
        if (!CanDefine(recipeDiscipline)) return;
        var narrow = !DrawRecipeEditorInColumns;
        if (!ImGui.BeginTable("RecipeLayout", narrow ? 1 : 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupColumn("Recipes", ImGuiTableColumnFlags.WidthStretch, .35f); if (!narrow) ImGui.TableSetupColumn("Editor", ImGuiTableColumnFlags.WidthStretch, .65f);
        ImGui.TableNextColumn(); ImGui.BeginChild("RecipeList", new(0, narrow ? ImGui.GetTextLineHeightWithSpacing() * 10 : 0), true);
        if (ImGui.Button("+ New recipe")) NewRecipe();
        var discipline = recipeDiscipline.ToString();
        var folders = BeginEditorFolderTree(discipline.ToLowerInvariant(), discipline);
        var recipes = definitions.Where(recipe => RecipeTypes.Contains(recipe.TypeId) && (Owner || recipe.TypeId == CraftingTypes.Tome && CanEdit("tomes.edit") || !recipe.Private
            && (recipe.GroupId == null || communityGroups.Any(group => group.Id == recipe.GroupId && group.IsMember)))).ToArray();
        if (ImGui.BeginTable("RecipeRows", 5, ListRows))
        {
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, 2);
            ImGui.TableSetupColumn("Cost", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Access", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed);
            ListActionsColumn();
            ImGui.TableHeadersRow();
            DrawEditorFolderRows(folders, recipes.OrderBy(recipe => recipe.Name, StringComparer.OrdinalIgnoreCase), recipe => recipe.Id, (recipe, branch) =>
            {
                ImGui.PushID(recipe.Id.ToString());
                if (SelectEditorTreeEntry(folders, branch, recipe.Id, recipe.Name.Replace("##", "# #") + "###Recipe",
                    definitionEditId == recipe.Id, canRename: !recipe.Retired))
                    SelectRecipe(recipe);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{recipe.Potion.CreationCost} pts");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(RecipeAccessLabel(recipe.GroupId, recipe.Private));
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(recipe.Retired ? "Retired" : recipe.Enabled ? "Enabled" : "Disabled");
                ImGui.TableNextColumn();
                if (!recipe.Retired && RowAction(FontAwesomeIcon.PowerOff, recipe.Enabled ? "Disable recipe" : "Enable recipe", active: recipe.Enabled))
                {
                    var body = new DefinitionWrite(recipe.TypeId, recipe.Name, recipe.CategoryId, recipe.Description,
                        !recipe.Enabled, recipe.Potion, recipe.GroupId, recipe.StatusEffect?.Reference(), recipe.Gear, MaxStackSize: recipe.MaxStackSize, TomeSkillId: LessonSkill(recipe.Lesson), Private: recipe.Private, TomeClassId: recipe.Lesson?.ClassId, TomeRecipeId: recipe.Lesson?.RecipeId);
                    Mutate("PATCH", $"api/v2/seasons/{community!.Id}/item-definitions/{recipe.Id}", body,
                        ETag("definition", recipe.Id, recipe.Revision));
                    if (definitionEditId == recipe.Id) definitionEnabled = body.Enabled;
                }
                ImGui.PopID();
            });
            ImGui.EndTable();
        }
        if (recipes.Length == 0) Wrapped("No recipes yet.");
        EndEditorFolderTree(folders);
        ImGui.EndChild(); ImGui.TableNextColumn();
        var title = definitionEditId == null ? $"New {recipeDiscipline} recipe" : $"Edit {recipeDiscipline} recipe";
        if (narrow) BeginContentCard("RecipeEditor", title);
        else BeginRecipeCard("RecipeEditor", title);
        ImGui.PushItemWidth(-1);
        var editing = definitions.FirstOrDefault(x => x.Id == definitionEditId);
        DrawRecipeIdentity(readOnly: null, existingDraft: definitionEditId.HasValue);
        var nameError = RecipeNameError;
        var choices = categories.Where(x => !x.Retired && x.AllowedTypeIds.Contains(RecipeType)).ToArray();
        if (choices.Length == 0) Wrapped("No active category accepts this item type. Ask the season owner to check the catalog.");
        definitionCategory = Math.Clamp(definitionCategory, 0, Math.Max(0, choices.Length - 1));
        if (choices.Length > 1) { FieldLabel("Category"); ImGui.Combo("##RecipeCategory", ref definitionCategory, choices.Select(x => x.Name).ToArray(), choices.Length); }
        var descriptionLimit = Math.Min(300, serviceLimits?.DefinitionDescriptionTextElements ?? 300);
        FieldLabel("Description"); WrappedInput("##RecipeDescription", ref definitionDescription, 524288, new(-1, ImGui.GetTextLineHeightWithSpacing() * 3), maximumCharacters: descriptionLimit);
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
            else recipeStatus = DrawStatusSelector(recipeStatus, pinnedRecipeStatus);
        }
        ImGui.Spacing();
        if (CraftingTypes.Alchemy.Contains(RecipeType))
            useTarget = DrawUseTarget(useTarget, StatusRevision(recipeStatus, pinnedRecipeStatus));
        else useTarget = null;
        DrawSectionHeading("Production");
        if (BeginFormColumns("RecipeProduction", 20, 1, 1))
        {
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(RecipeType == CraftingTypes.Tome ? "Writing points per tome" : $"{recipeDiscipline} points per unit");
            ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 9));
            ImGui.InputInt("##RecipeCost", ref definitionCost);
            if (CraftingTypes.HasStackLimit(RecipeType))
            {
                ImGui.TableNextColumn();
                ImGui.TextUnformatted("Max stack size");
                ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 9));
                if (ImGui.InputInt("##RecipeMaxStack", ref recipeStackSize)) recipeStackSize = Math.Clamp(recipeStackSize, 1, 9999);
            }
            ImGui.EndTable();
        }
        var costValid = definitionCost > 0;
        if (!costValid) DrawRecipeNote("Enter a positive whole-point cost.");
        ImGui.Checkbox("Allow members to create copies of this recipe", ref definitionEnabled);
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
        if (narrow) EndContentCard();
        else EndCharacterPanel();
        ImGui.EndTable();
    }
    private void DrawTomeLesson()
    {
        ReadSkillLibrary();
        FieldLabel("Teaches");
        if (!ImGui.BeginCombo("##TomeLesson", recipeLesson?.Name.Replace("##", "# #") ?? "Choose a lesson")) return;
        foreach (var skill in skillEditor.Saved?.Skills ?? [])
            if (ImGui.Selectable(SkillLabel(skill) + "###TomeLesson" + skill.Id, recipeLesson?.SkillId == skill.Id))
                recipeLesson = new(skill.Id, skill.Name);
        foreach (var entry in (classState?.Policy.Classes ?? []).Where(entry => entry.Visibility == "private"))
            if (ImGui.Selectable($"Class · {entry.Name}###LessonClass{entry.Id}", recipeLesson?.ClassId == entry.Id))
                recipeLesson = new(Guid.Empty, entry.Name, ClassId: entry.Id);
        foreach (var recipe in definitions.Where(entry => entry.Private && CraftingTypes.IsRecipe(entry.TypeId) && !entry.Retired && entry.Id != definitionEditId))
            if (ImGui.Selectable($"Recipe · {recipe.Name}###LessonRecipe{recipe.Id}", recipeLesson?.RecipeId == recipe.Id))
                recipeLesson = new(Guid.Empty, recipe.Name, RecipeId: recipe.Id);
        ImGui.EndCombo();
    }

    private static Guid? LessonSkill(TomeLesson? lesson) => lesson is { SkillId: var id } && id != Guid.Empty ? id : null;
}
