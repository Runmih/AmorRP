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
        CraftingDiscipline.Tomes => session != null,
        CraftingDiscipline.Blacksmithing => CanBlacksmith,
        _ => CanCraftPotions
    };
    private bool CanDefine(CraftingDiscipline discipline) => discipline switch
    {
        CraftingDiscipline.Cooking => CanDefineCooking,
        CraftingDiscipline.Tomes => Owner,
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
            ("gathering_points", "Gathering", CanGather),
            ("letters", "Writing", session != null)
        ];
        var discipline = disciplines.FirstOrDefault(entry => entry.Allowed && entry.Kind == craftingQuotaKind);
        if (!discipline.Allowed) discipline = disciplines.FirstOrDefault(entry => entry.Allowed);
        if (!discipline.Allowed || CurrentResource(discipline.Kind, DateTimeOffset.UtcNow) is not { } points) return;
        var width = Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 19);
        if (width <= 0) return;
        var amount = $"{points.Remaining:N0} / {ResourceMaximum(points):N0}";
        var label = $"{discipline.Label}  {amount}";
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, PluginTheme.SelectedButton);
        DrawPointMeter(points, width, height, ImGui.CalcTextSize(label).X + 12 < width ? label : amount);
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{discipline.Label} points · {amount}\nWeekly reset: {points.ResetAt.LocalDateTime:g} (local time)");
    }

    private void DrawCraftingTabs()
    {
        DrawRefreshState(inventoryRefresh, "Crafting");
        if (!inventoryRefresh.HasLoaded && definitions.Length == 0) return;
        if (!ImGui.BeginTabBar("CraftingSubtabs")) return;
        DrawCraftingTab("Alchemy", CanCraftPotions, CraftingDiscipline.Alchemy, "potion_points");
        DrawCraftingTab("Cooking", CanCraftCooking, CraftingDiscipline.Cooking, "cooking_points");
        DrawCraftingTab("Blacksmithing", CanBlacksmith, CraftingDiscipline.Blacksmithing, CombatRules.BlacksmithingQuota);
        if (CanGather && ImGui.BeginTabItem("Gathering and Hunting"))
        {
            craftingQuotaKind = "gathering_points";
            BeginCraftingBody("GatheringBody");
            DrawGathering();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }
        DrawCraftingTab("Tomes", CanCraft(CraftingDiscipline.Tomes), CraftingDiscipline.Tomes, "letters");
        ImGui.EndTabBar();
    }

    private void DrawCraftingTab(string label, bool allowed, CraftingDiscipline discipline, string quota)
    {
        if (!allowed || !ImGui.BeginTabItem(label)) return;
        craftingQuotaKind = quota;
        SetCraftMode(discipline);
        BeginCraftingBody("CraftingBody" + discipline, DrawCraftingInColumns);
        DrawPotionCreation();
        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    private static bool DrawCraftingInColumns => ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 38;
    private static bool DrawRecipeEditorInColumns => ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 59;

    private static void BeginCraftingBody(string id, bool columns = false)
    {
        var flags = columns ? ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None;
        ImGui.BeginChild(id, System.Numerics.Vector2.Zero, false, flags);
    }

    private void DrawRecipeEditorTab(string label, bool allowed, CraftingDiscipline discipline)
    {
        if (!allowed || !ImGui.BeginTabItem(label)) return;
        SetRecipeMode(discipline);
        BeginCraftingBody("RecipeEditorBody" + discipline, DrawRecipeEditorInColumns);
        DrawCatalogEditor();
        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    private void DrawRecipeCreationTabs()
    {
        if (!CanOpenRecipeCreation) return;
        DrawRefreshState(inventoryRefresh, "Recipe Creation");
        if (!inventoryRefresh.HasLoaded && definitions.Length == 0) return;
        if (!ImGui.BeginTabBar("RecipeCreationSubtabs")) return;
        DrawRecipeEditorTab("Alchemy recipes", CanDefinePotions, CraftingDiscipline.Alchemy);
        DrawRecipeEditorTab("Cooking recipes", CanDefineCooking, CraftingDiscipline.Cooking);
        DrawRecipeEditorTab("Blacksmithing recipes", CanDefineBlacksmith, CraftingDiscipline.Blacksmithing);
        DrawRecipeEditorTab("Tomes", CanDefine(CraftingDiscipline.Tomes), CraftingDiscipline.Tomes);
        ImGui.EndTabBar();
    }
}
