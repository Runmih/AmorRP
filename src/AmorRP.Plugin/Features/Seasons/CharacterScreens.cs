using System.Numerics;
using AmorRP.Plugin.Features.Inventory;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private void DrawCharacterPage()
    {
        if (session is { } actor)
        {
            ImGui.TextColored(InventoryGold, actor.Character.DisplayName);
            ImGui.Spacing();
        }
        DrawCharacterVitals();
        ImGui.Spacing();
        DrawCharacterLoadout();
        DrawCharacterInventoryDetails();
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Crafting and writing")) DrawCharacterResources();
        var profile = classState is { Selected.Length: 0 } ? "Choose a class" : "Profile and classes";
        if (ImGui.CollapsingHeader(profile + "###CharacterProfile"))
        {
            DrawCharacterClasses();
            ImGui.Spacing();
            DrawCharacterDescription();
        }
        DrawDiscordPlayer();
    }

    private static void BeginCharacterPanel(string id, float height)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(ImGui.GetFontSize() * .65f));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, ImGui.GetFontSize() * .4f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(.091f, .098f, .115f, 1));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(.40f, .33f, .23f, .72f));
        ImGui.BeginChild(id, new(0, height), true);
    }

    private static void EndCharacterPanel()
    {
        ImGui.EndChild();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(2);
    }

    private void DrawCharacterVitals()
    {
        var height = ImGui.GetFrameHeightWithSpacing() * 3.2f;
        if (!ImGui.BeginTable("CharacterVitals", 3, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Health", ImGuiTableColumnFlags.WidthStretch, .45f);
        ImGui.TableSetupColumn("Armor class", ImGuiTableColumnFlags.WidthStretch, .20f);
        ImGui.TableSetupColumn("Currency", ImGuiTableColumnFlags.WidthStretch, .35f);
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterHealth", height);
        DrawSectionHeading("Health");
        if (combatSheet is { } sheet) DrawHealthBar(sheet);
        else DrawRefreshState(combatRefresh, "Character");
        EndCharacterPanel();
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterArmorClass", height);
        DrawSectionHeading("Armor class");
        ImGui.TextColored(InventoryGold, combatSheet?.ArmorClass.ToString() ?? "—");
        EndCharacterPanel();
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterCurrency", height);
        DrawSectionHeading("Currency");
        UiIcons.Draw(FontAwesomeIcon.Coins);
        ImGui.SameLine();
        var balance = CoinBalance();
        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(balance.FirstOrDefault() ?? "—");
        ImGui.PopStyleColor();
        EndCharacterPanel();
        ImGui.EndTable();
    }

    private void DrawCharacterLoadout()
    {
        var width = ImGui.GetContentRegionAvail().X / ImGui.GetFontSize();
        var columns = width >= 60 ? 3 : width >= 38 ? 2 : 1;
        var height = ImGui.GetFrameHeightWithSpacing() * 13.5f;
        if (!ImGui.BeginTable("CharacterStatsAndResources", columns, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Equipment", ImGuiTableColumnFlags.WidthStretch, .34f);
        if (columns >= 2) ImGui.TableSetupColumn("Stats", ImGuiTableColumnFlags.WidthStretch, .30f);
        if (columns == 3) ImGui.TableSetupColumn("Inventory", ImGuiTableColumnFlags.WidthStretch, .36f);
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterEquipment", height);
        DrawSectionHeading("Equipped Gear");
        if (combatSheet is { } sheet)
        {
            DrawEquippedGear(sheet, showDropHint: false);
            DrawSectionHeading("Potions");
            if (sheet.Potions is { Length: > 0 } slots) DrawReadyPotionSlots(slots);
            else ImGui.TextDisabled("Your classes grant no potion slots.");
        }
        EndCharacterPanel();
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterStats", height);
        DrawCharacterStats();
        DrawCharacterEquipment();
        EndCharacterPanel();
        if (columns == 3)
        {
            ImGui.TableNextColumn();
            DrawCharacterInventory(height);
        }
        ImGui.EndTable();
        if (columns < 3) DrawCharacterInventory(ImGui.GetFrameHeightWithSpacing() * 12);
    }

    public Action<bool>? SetCoinHudVisible { get; set; }

    public string[] CoinBalance() => community is { } current && session != null && myBillsRefresh.HasLoaded
        ? [InventoryCompanionQuery.FormatNetBalance(current.MyBalance.Available, myBills.TotalOutstanding) + " " + current.Currency.Name]
        : [];

    public void DrawCoinHud(string[] balance)
    {
        if (configuration.CoinHud.ShowHeader) ImGui.TextUnformatted("Coins");
        if (balance.Length == 0) return;
        UiIcons.Draw(FontAwesomeIcon.Coins);
        ImGui.SameLine();
        ImGui.TextColored(InventoryGold, balance[0]);
    }

    private void DrawCharacterResources()
    {
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, PluginTheme.SelectedButton);
        var alchemyReset = CanCraftPotions ? DrawResourceBar("potion_points", "Alchemy points", FontAwesomeIcon.Flask) : null;
        var cookingReset = CanCraftCooking ? DrawResourceBar("cooking_points", "Cooking points", FontAwesomeIcon.KitchenSet) : null;
        var blacksmithReset = CanBlacksmith ? DrawResourceBar(AmorRP.Core.Combat.CombatRules.BlacksmithingQuota, "Blacksmithing points", FontAwesomeIcon.Hammer) : null;
        var gatheringReset = CanGather ? DrawResourceBar("gathering_points", "Gathering and Hunting points", FontAwesomeIcon.Leaf) : null;
        var writingReset = DrawResourceBar("letters", "Writing allowance", FontAwesomeIcon.FeatherAlt);
        ImGui.PopStyleColor();
        if ((alchemyReset ?? cookingReset ?? blacksmithReset ?? gatheringReset ?? writingReset) is { } reset)
            ImGui.TextDisabled($"Next reset: {reset.LocalDateTime:g}");
    }

    private DateTimeOffset? DrawResourceBar(string kind, string label, FontAwesomeIcon icon)
    {
        var quota = quotas?.Items.FirstOrDefault(item => item.Kind == kind);
        if (quota == null) return null;
        UiIcons.Draw(icon);
        ImGui.SameLine();
        ImGui.TextUnformatted(label);
        var fraction = quota.Limit > 0 ? Math.Clamp((float)quota.Remaining / quota.Limit, 0, 1) : quota.Remaining > 0 ? 1 : 0;
        ImGui.ProgressBar(fraction, new(-1, 0), $"{quota.Remaining:N0} / {quota.Limit:N0}");
        return quota.ResetAt;
    }
}
