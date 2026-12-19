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
        if (!BeginFormColumns("RecipeIdentity", 27, 1, 1.1f, 1.95f)) return;
        ImGui.TableNextColumn();
        if (readOnly == null)
        {
            FieldLabel("Item type");
            ImGui.BeginDisabled(existingDraft);
            if (ImGui.Combo("##RecipeType", ref definitionType, RecipeTypes.Select(TypeName).ToArray(), RecipeTypes.Length))
            {
                definitionCategory = 0;
                recipeGear = null;
            }
            ImGui.EndDisabled();
        }
        else DrawRecipeValue("Item type", TypeName(readOnly.TypeId));

        ImGui.TableNextColumn();
        if (readOnly == null) DrawRecipeAccessField(existingDraft);
        else DrawRecipeValue("Recipe access", RecipeAccessLabel(readOnly.GroupId, readOnly.Private));

        ImGui.TableNextColumn();
        if (readOnly == null)
        {
            FieldLabel("Item name");
            LimitedInput("##RecipeName", ref definitionName, RecipeNameLimit);
            DrawRecipeNote(RecipeNameError, $"{PlainText.Characters(definitionName)}/{RecipeNameLimit} characters");
        }
        else DrawRecipeValue("Item name", readOnly.Name, highlighted: true);
        ImGui.EndTable();
    }

    private void DrawRecipeAccessField(bool existingDraft)
    {
        var groups = communityGroups.Where(group => group.IsMember).ToArray();
        var label = RecipeAccessLabel(definitionGroup, definitionPrivate);
        if (existingDraft && !Owner)
        {
            DrawRecipeValue("Recipe access", label);
            return;
        }
        FieldLabel("Recipe access");
        if (!ImGui.BeginCombo("##RecipeGroup", label)) return;
        if (ImGui.Selectable("Global", definitionGroup == null && !definitionPrivate))
        {
            definitionGroup = null;
            definitionPrivate = false;
        }
        if (Owner && ImGui.Selectable("Private · Tome unlock", definitionPrivate))
        {
            definitionGroup = null;
            definitionPrivate = true;
        }
        foreach (var group in groups)
            if (ImGui.Selectable(group.Name.Replace("##", "# #") + "###" + group.Id, definitionGroup == group.Id))
            {
                definitionGroup = group.Id;
                definitionPrivate = false;
            }
        ImGui.EndCombo();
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
        ? $"{gear.DiceCount}d{gear.DiceSides} + {gear.Ability} modifier"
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
