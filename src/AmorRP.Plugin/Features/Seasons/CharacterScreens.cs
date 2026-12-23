using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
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
            ImGui.TextColored(InventoryGold, characterDescriptionProfile?.Nickname ?? actor.Character.DisplayName);
            if (Moodles?.ApplicationVerified != true)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
                Wrapped("Moodles setup · Settings → Allow applying moodles from everyone. This also allows requests from other players.");
                ImGui.PopStyleColor();
            }
            ImGui.Spacing();
        }
        DrawCharacterLoadout();
        ImGui.Spacing();
        DrawCharacterResources();
        ImGui.Spacing();
        DrawCharacterClasses();
        ImGui.Spacing();
        DrawCharacterDescription();
        DrawDiscordPlayer();
    }

    private void DrawCharacterSummary()
    {
        var balance = CoinBalance().FirstOrDefault() ?? "—";
        var balanceWidth = ImGui.CalcTextSize(balance).X + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X;
        ImGui.TextColored(InventoryGold, "Character");
        ImGui.SameLine();
        if (ImGui.GetContentRegionAvail().X >= balanceWidth)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - balanceWidth);
        else ImGui.NewLine();
        UiIcons.Draw(FontAwesomeIcon.Coins);
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(balance);
        ImGui.PopStyleColor();
        ImGui.Separator();
        if (combatSheet is { } sheet)
        {
            DrawHealthBar(sheet);
            DrawAbilityPointsBar(sheet.AbilityPoints, sheet.MaxAbilityPoints);
            DrawArmorBar(sheet.Protection);
        }
        else DrawRefreshState(combatRefresh, "Character");

        if (BeginFormColumns("CharacterGearAndCombat", 23, 1.5f, 1))
        {
            ImGui.TableNextColumn();
            DrawSectionHeading("Equipped Gear");
            if (combatSheet is { } gear) DrawEquippedGear(gear, showDropHint: false);
            ImGui.TableNextColumn();
            DrawCombatRatings(combatSheet);
            ImGui.EndTable();
        }
        else
        {
            DrawSectionHeading("Equipped Gear");
            if (combatSheet is { } gear) DrawEquippedGear(gear, showDropHint: false);
            DrawCombatRatings(combatSheet);
        }
        DrawSectionHeading("Potions");
        if (combatSheet?.Potions is { Length: > 0 } slots) DrawReadyPotionSlots(slots, editLoadout: true);
        else if (combatSheet != null) ImGui.TextDisabled("Your classes grant no potion slots.");
    }

    private static void DrawCombatRatings(CombatSheet? sheet)
    {
        DrawSectionHeading("Combat");
        if (!ImGui.BeginTable("CombatRatings", 2, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.NoPadOuterX)) return;
        ImGui.TableSetupColumn("Rating", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);
        var active = (sheet?.ActiveEffects ?? []).Where(effect => effect.ExpiresAt > DateTimeOffset.UtcNow).ToArray();
        DrawCombatRating("AC", sheet?.ArmorClass.ToString() ?? "—", "Armor class", active.Where(effect => effect.Kind == "ac").ToArray());
        var attack = sheet?.Attack;
        DrawCombatRating("Accuracy", attack == null ? "—" : Signed(attack.Accuracy), attack == null ? null
            : $"{attack.Weapon} · d20 {Signed(attack.Accuracy)} against the target’s AC.\n{attack.Ability} {Signed(attack.AbilityModifier)}, proficiency {Signed(attack.Proficiency)}, effects {Signed(attack.StatusModifier)}.",
            active.Where(effect => effect.Kind == "attack").ToArray());
        DrawCombatRating("Damage", attack == null ? "—" : AttackDamageLabel(attack), attack == null ? null
            : $"{attack.Weapon} · Damage on a hit. Minimum 0.\nCritical hits double any damage dice.");
        DrawCombatRating("Movement", sheet == null ? "—" : sheet.Movement.ToString(), "Movement per turn. Class modifiers apply to the season's base value.");
        ImGui.EndTable();
    }

    private static void DrawCombatRating(string label, string value, string? tooltip, ActiveCombatEffect[]? active = null)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(label);
        var hovered = ImGui.IsItemHovered();
        ImGui.TableNextColumn();
        ImGui.TextColored(InventoryGold, value);
        hovered |= ImGui.IsItemHovered();
        if (!hovered) return;
        if (active is { Length: > 0 }) DrawCombatEffectTooltip(active, label, tooltip);
        else if (tooltip != null) ImGui.SetTooltip(tooltip);
    }

    private void DrawCharacterLoadout()
    {
        var frame = ImGui.GetFrameHeightWithSpacing();
        var statsHeight = frame * 11.5f;
        var wide = ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 64;
        if (!ImGui.BeginTable("CharacterStatsAndResources", wide ? 2 : 1, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Equipment", ImGuiTableColumnFlags.WidthStretch, .4f);
        if (wide) ImGui.TableSetupColumn("Inventory", ImGuiTableColumnFlags.WidthStretch, .6f);
        ImGui.TableNextColumn();
        var summaryHeight = frame * (ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 25 ? 17.5f : 23f);
        if (combatSheet?.Protection != null) summaryHeight += frame;
        if (combatSheet?.Potions is { Length: > 5 }) summaryHeight += ImGui.GetFrameHeight() * 1.65f + ImGui.GetStyle().ItemSpacing.Y;
        BeginCharacterPanel("CharacterEquipment", summaryHeight);
        DrawCharacterSummary();
        EndCharacterPanel();
        if (CanEditLoadout && ReadLoadoutDrop(GearDrag) is { } gear) EquipInventoryItem(gear, potion: false);
        BeginCharacterPanel("CharacterStats", statsHeight);
        DrawCharacterStats();
        DrawCharacterEquipment();
        EndCharacterPanel();
        ImGui.TableNextColumn();
        DrawCharacterInventory(wide ? summaryHeight + ImGui.GetStyle().ItemSpacing.Y + statsHeight : frame * 15);
        ImGui.EndTable();
    }

    public Action<bool>? SetCoinHudVisible { get; set; }

    public string[] CoinBalance() => community is { } current && session != null && myBillsRefresh.HasLoaded
        ? [InventoryCompanionQuery.FormatNetBalance(current.MyBalance.Available, myBills.TotalOutstanding) + " " + current.Currency.Name]
        : [];

    public void DrawCoinHud(string[] balance)
    {
        if (InterfaceSettings.CoinHud.ShowHeader) ImGui.TextUnformatted("Coins");
        if (balance.Length == 0) return;
        UiIcons.Draw(FontAwesomeIcon.Coins);
        ImGui.SameLine();
        ImGui.TextColored(InventoryGold, balance[0]);
    }

    private void DrawCharacterResources()
    {
        var now = DateTimeOffset.UtcNow;
        (string Kind, string Label, FontAwesomeIcon Icon, bool Enabled)[] options =
        [
            ("potion_points", "Alchemy", FontAwesomeIcon.Flask, CanCraftPotions),
            ("cooking_points", "Cooking", FontAwesomeIcon.KitchenSet, CanCraftCooking),
            (CombatRules.BlacksmithingQuota, "Blacksmithing", FontAwesomeIcon.Hammer, CanBlacksmith),
            ("gathering_points", "Gathering & Hunting", FontAwesomeIcon.Leaf, CanGather),
            ("letters", "Writing", FontAwesomeIcon.FeatherAlt, true)
        ];
        var resources = (from option in options
                         where option.Enabled
                         join quota in quotas?.Items ?? [] on option.Kind equals quota.Kind
                         where quota.ResetAt > now && ResourceMaximum(quota) > 0
                         select (option.Label, option.Icon, Quota: quota)).ToArray();
        if (resources.Length == 0)
        {
            DrawRefreshState(inventoryRefresh, "Resources");
            return;
        }

        DrawSectionHeading("Crafting and writing");
        var height = ImGui.GetFrameHeightWithSpacing() * 2.9f;
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, PluginTheme.SelectedButton);
        if (ImGui.BeginTable("CharacterResources", 3, ImGuiTableFlags.SizingStretchSame))
        {
            foreach (var resource in resources)
            {
                ImGui.TableNextColumn();
                BeginCharacterPanel(resource.Quota.Kind, height);
                DrawResourceBar(resource.Quota, resource.Label, resource.Icon);
                EndCharacterPanel();
            }
            ImGui.EndTable();
        }
        ImGui.PopStyleColor();
        ImGui.TextDisabled($"Next reset: {resources.Min(resource => resource.Quota.ResetAt).LocalDateTime:g}");
    }

    private static void DrawResourceBar(Quota quota, string label, FontAwesomeIcon icon)
    {
        UiIcons.Draw(icon);
        ImGui.SameLine();
        Wrapped(label);
        DrawPointMeter(quota, -1, 0, $"{quota.Remaining:N0} / {quota.Limit:N0}");
    }

    private Quota? CurrentResource(string kind, DateTimeOffset now) =>
        quotas?.Items.FirstOrDefault(quota => quota.Kind == kind && quota.ResetAt > now && ResourceMaximum(quota) > 0);

    private static long ResourceMaximum(Quota quota) => (long)quota.Limit + quota.Bonus;

    private static void DrawPointMeter(Quota quota, float width, float height, string label)
    {
        var fraction = quota.Limit > 0 ? Math.Clamp((float)quota.Remaining / quota.Limit, 0, 1) : quota.Remaining > 0 ? 1 : 0;
        ImGui.ProgressBar(fraction, new(width, height), label);
    }
}
