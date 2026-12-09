using AmorRP.Plugin.Features.Inventory;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private void DrawCharacterPage()
    {
        DrawCharacterVitals();
        ImGui.Spacing();
        DrawCharacterLoadout();
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Crafting and writing")) DrawCharacterResources();
        DrawCharacterClasses();
        ImGui.Spacing();
        DrawCharacterDescription();
        ImGui.Spacing();
        DrawMyBills();
        DrawDiscordPlayer();
    }

    private void DrawCharacterVitals()
    {
        if (!ImGui.BeginTable("CharacterVitals", 2, ImGuiTableFlags.SizingStretchSame)) return;
        ImGui.TableNextColumn();
        DrawSectionHeading("Health");
        if (combatSheet is { } sheet) DrawHealthBar(sheet);
        else DrawRefreshState(combatRefresh, "Character");
        ImGui.TableNextColumn();
        DrawSectionHeading("Currency");
        UiIcons.Draw(FontAwesomeIcon.Coins);
        ImGui.SameLine();
        var balance = CoinBalance();
        if (balance.Length > 0) ImGui.TextColored(InventoryGold, balance[0]);
        else ImGui.TextDisabled("Loading balance…");
        ImGui.EndTable();
    }

    private void DrawCharacterLoadout()
    {
        var narrow = ImGui.GetContentRegionAvail().X < ImGui.GetFontSize() * 42;
        if (!ImGui.BeginTable("CharacterStatsAndResources", narrow ? 1 : 2, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Equipment", ImGuiTableColumnFlags.WidthStretch, .46f);
        if (!narrow) ImGui.TableSetupColumn("Stats", ImGuiTableColumnFlags.WidthStretch, .54f);
        ImGui.TableNextColumn();
        if (combatSheet is { } sheet)
        {
            DrawSectionHeading("Equipped Gear");
            DrawEquippedGear(sheet, showDropHint: false);
            DrawSectionHeading("Potions");
            if (sheet.Potions is { Length: > 0 } slots) DrawReadyPotionSlots(slots);
            else ImGui.TextDisabled("Your classes grant no potion slots.");
        }
        ImGui.TableNextColumn();
        DrawCharacterStats();
        DrawCharacterEquipment();
        ImGui.EndTable();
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
