using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static void BeginRecipeCard(string id, string title)
    {
        BeginCharacterPanel(id, 0);
        DrawSectionHeading(title);
    }

    private void DrawRecipeIdentity(Definition? readOnly, bool existingDraft = false)
    {
        var gear = readOnly == null && recipeDiscipline == CraftingDiscipline.Blacksmithing;
        if (gear)
        {
            var wide = ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 32;
            if (!(wide ? BeginFormColumns("GearIdentity", 0, 1.55f, 1, 1.25f, 1.1f)
                : BeginFormColumns("CompactGearIdentity", 16, 1, 1))) return;
            ImGui.TableNextColumn();
            DrawRecipeName();
        }
        else if (!BeginFormColumns("RecipeIdentity", 27, 1, 1.1f, 1.95f)) return;
        ImGui.TableNextColumn();
        if (readOnly == null)
        {
            FieldLabel("Item type");
            ImGui.BeginDisabled(existingDraft);
            if (ImGui.Combo("##RecipeType", ref definitionType, RecipeTypes.Select(TypeName).ToArray(), RecipeTypes.Length))
            {
                definitionCategory = 0;
                recipeGear = null;
                if (RecipeType == CraftingTypes.TempArmor) recipeStackSize = 3;
            }
            ImGui.EndDisabled();
        }
        else DrawRecipeValue("Item type", TypeName(readOnly.TypeId));

        ImGui.TableNextColumn();
        if (readOnly == null) DrawRecipeAccessField(existingDraft, gear);
        else DrawRecipeValue("Recipe access", RecipeAccessLabel(readOnly.GroupId, readOnly.Private));

        if (!gear)
        {
            ImGui.TableNextColumn();
            if (readOnly == null) DrawRecipeName();
            else DrawRecipeValue("Item name", readOnly.Name, highlighted: true);
        }
        ImGui.EndTable();
    }

    private void DrawRecipeName()
    {
        FieldLabel("Item name");
        FocusTreeEntryName(definitionEditId);
        LimitedInput("##RecipeName", ref definitionName, RecipeNameLimit);
        DrawRecipeNote(RecipeNameError, $"{PlainText.Characters(definitionName)}/{RecipeNameLimit} characters");
    }

    private void DrawRecipeAccessField(bool existingDraft, bool separateGroup)
    {
        var groups = communityGroups.Where(group => group.IsMember).ToArray();
        var locked = existingDraft && !Owner;
        FieldLabel("Recipe access");
        var access = definitionPrivate ? 2 : definitionGroupOnly ? 1 : 0;
        ImGui.BeginDisabled(locked);
        if (ImGui.Combo("##RecipeGroup", ref access, ["Global", "Group only", "Private · Tome unlock"], Owner || definitionPrivate ? 3 : 2))
        {
            definitionGroup = null;
            definitionGroupOnly = access == 1;
            definitionPrivate = access == 2;
        }
        if (separateGroup) ImGui.TableNextColumn();
        FieldLabel("Group");
        ImGui.BeginDisabled(!definitionGroupOnly);
        var groupLabel = definitionGroup.HasValue ? RecipeAccessLabel(definitionGroup) : definitionGroupOnly ? "Choose a group" : "—";
        if (ImGui.BeginCombo("##RecipeAccessGroup", groupLabel))
        {
            foreach (var group in groups.OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase))
                if (ImGui.Selectable(group.Name.Replace("##", "# #") + "###" + group.Id, definitionGroup == group.Id))
                    definitionGroup = group.Id;
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private static void DrawRecipeNote(string? error, string hint = "")
    {
        if (error == null && hint.Length == 0) return;
        var color = error != null ? new Vector4(1, .55f, .45f, 1) : ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        Wrapped(error ?? hint);
        ImGui.PopStyleColor();
    }

    private static void DrawRecipeValue(string label, string value, bool highlighted = false)
    {
        ImGui.TextDisabled(label);
        if (highlighted) ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(value);
        if (highlighted) ImGui.PopStyleColor();
    }

    private static string RecipeGearSummary(CombatGear gear) => gear.Form == "melee"
        ? $"{gear.DiceCount}d{gear.DiceSides} + {gear.Ability} modifier · Range {gear.Range}"
        : GearLabel(gear);

    private void DrawCraftingRecipeCard(Definition recipe)
    {
        DrawRecipeIdentity(recipe);
        if (recipe.Description.Length > 0)
        {
            ImGui.Spacing();
            Wrapped(recipe.Description);
        }
        if (recipe.Gear is { } gear)
        {
            ImGui.Spacing();
            DrawSectionHeading(gear.Form == "melee" ? "Weapon stats" : "Defense");
            if (gear.Form == "melee" && BeginFormColumns("WeaponPreview", 23, 1.45f, 1.5f, 1))
            {
                ImGui.TableNextColumn();
                DrawRecipeValue("Attack & damage stat", gear.Ability ?? "—");
                ImGui.TableNextColumn();
                DrawRecipeValue("Damage", RecipeGearSummary(gear));
                ImGui.TableNextColumn();
                DrawRecipeValue("Grip", gear.TwoHanded ? "Two-handed" : "One-handed");
                ImGui.TableNextColumn();
                DrawRecipeValue("Weapon type", gear.WeaponType ?? AmorRP.Core.Combat.CombatRules.OtherWeaponType);
                ImGui.EndTable();
            }
            else if (gear.Form != "melee") Wrapped(RecipeGearSummary(gear));
            if (gear.Form == CraftingTypes.TempArmor && recipe.MaxStackSize is { } stack)
                DrawRecipeValue("Stack limit", stack.ToString());
        }
        else
        {
            if (recipe.Potion.UseMessage.Length > 0) DrawRecipeValue("Message posted when used", recipe.Potion.UseMessage);
            if (recipe.StatusEffect is { } effect) DrawRecipeValue("Status effect", effect.Name);
            if (recipe.Lesson is { } lesson) DrawRecipeValue("Teaches", lesson.Name);
            if (recipe.StatPoints > 0) DrawRecipeValue("Permanent stat points", recipe.StatPoints.ToString("N0"));
        }
    }
}
