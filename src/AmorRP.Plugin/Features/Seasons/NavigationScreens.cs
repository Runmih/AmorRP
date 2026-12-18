using AmorRP.Core.Combat;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    public Action<bool>? SetLauncherVisible { get; set; }
    private bool CanCraft(CraftingDiscipline discipline) => discipline switch
    {
        CraftingDiscipline.Cooking => CanCraftCooking,
        CraftingDiscipline.Blacksmithing => CanBlacksmith,
        _ => CanCraftPotions
    };
    private bool CanDefine(CraftingDiscipline discipline) => discipline switch
    {
        CraftingDiscipline.Cooking => CanDefineCooking,
        CraftingDiscipline.Blacksmithing => CanDefineBlacksmith,
        _ => CanDefinePotions
    };
    private bool CanBlacksmith => Owner || community?.MyCapabilities.Contains(CraftingTypes.BlacksmithPermission) == true;
    private bool CanDefineBlacksmith => Owner || community?.MyCapabilities.Contains(CraftingTypes.BlacksmithRecipePermission) == true;
    private string? craftingQuotaKind;

    internal void DrawCraftingPoints(float height)
    {
        if (community == null || session == null || quotas is not { } current || current.CommunityId != community.Id || current.CharacterId != session.Character.Id) return;
        (string Kind, string Label, bool Allowed)[] disciplines =
        [
            ("potion_points", "Alchemy", CanCraftPotions),
            ("cooking_points", "Cooking", CanCraftCooking),
            (CombatRules.BlacksmithingQuota, "Blacksmithing", CanBlacksmith),
            ("gathering_points", "Gathering", CanGather)
        ];
        var discipline = disciplines.FirstOrDefault(entry => entry.Allowed && entry.Kind == craftingQuotaKind);
        if (!discipline.Allowed) discipline = disciplines.FirstOrDefault(entry => entry.Allowed);
        if (!discipline.Allowed || current.Items.FirstOrDefault(quota => quota.Kind == discipline.Kind) is not { } points) return;
        var width = Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 19);
        if (width <= 0) return;
        var amount = $"{points.Remaining:N0} / {points.Limit:N0}";
        var label = $"{discipline.Label}  {amount}";
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, PluginTheme.SelectedButton);
        DrawPointMeter(points, width, height, ImGui.CalcTextSize(label).X + 12 < width ? label : amount);
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{discipline.Label} points · {amount}\nWeekly reset: {points.ResetAt.LocalDateTime:g} (local time)");
    }

    private void DrawCraftingTabs()
    {
        if (!CanCraftPotions && !CanCraftCooking && !CanBlacksmith && !CanGather)
        {
            Wrapped("Ask the season owner or an authorized moderator for Alchemy or Cooking access.");
            return;
        }
        DrawRefreshState(inventoryRefresh, "Crafting");
        if (!inventoryRefresh.HasLoaded && definitions.Length == 0) return;
        if (!ImGui.BeginTabBar("CraftingSubtabs")) return;
        DrawCraftingTab("Alchemy", CanCraftPotions, CraftingDiscipline.Alchemy, "potion_points");
        DrawCraftingTab("Cooking", CanCraftCooking, CraftingDiscipline.Cooking, "cooking_points");
        DrawCraftingTab("Blacksmithing", CanBlacksmith, CraftingDiscipline.Blacksmithing, CombatRules.BlacksmithingQuota);
        if (CanGather && ImGui.BeginTabItem("Gathering and Hunting"))
        {
            craftingQuotaKind = "gathering_points";
            DrawGathering();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawCraftingTab(string label, bool allowed, CraftingDiscipline discipline, string quota)
    {
        if (!allowed || !ImGui.BeginTabItem(label)) return;
        craftingQuotaKind = quota;
        SetCraftMode(discipline);
        DrawPotionCreation();
        ImGui.EndTabItem();
    }

    private void DrawRecipeCreationTabs()
    {
        if (!CanOpenRecipeCreation) return;
        DrawRefreshState(inventoryRefresh, "Recipe Creation");
        if (!inventoryRefresh.HasLoaded && definitions.Length == 0) return;
        if (!ImGui.BeginTabBar("RecipeCreationSubtabs")) return;
        if (CanDefinePotions && ImGui.BeginTabItem("Alchemy recipes")) { SetRecipeMode(CraftingDiscipline.Alchemy); DrawCatalogEditor(); ImGui.EndTabItem(); }
        if (CanDefineCooking && ImGui.BeginTabItem("Cooking recipes")) { SetRecipeMode(CraftingDiscipline.Cooking); DrawCatalogEditor(); ImGui.EndTabItem(); }
        if (CanDefineBlacksmith && ImGui.BeginTabItem("Blacksmithing recipes")) { SetRecipeMode(CraftingDiscipline.Blacksmithing); DrawCatalogEditor(); ImGui.EndTabItem(); }
        ImGui.EndTabBar();
    }
}
