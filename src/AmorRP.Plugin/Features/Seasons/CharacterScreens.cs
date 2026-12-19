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
            ImGui.TextColored(InventoryGold, actor.Character.DisplayName);
            ImGui.Spacing();
        }
        DrawCharacterVitals();
        ImGui.Spacing();
        DrawCharacterLoadout();
        ImGui.Spacing();
        DrawCharacterResources();
        ImGui.Spacing();
        DrawCharacterClasses();
        ImGui.Spacing();
        DrawCharacterDescription();
        DrawDiscordPlayer();
    }

    private void DrawCharacterVitals()
    {
        var height = ImGui.GetFrameHeightWithSpacing() * 5.2f;
        if (!ImGui.BeginTable("CharacterVitals", 3, ImGuiTableFlags.SizingStretchSame)) return;
        ImGui.TableSetupColumn("Health", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Combat", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Currency", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterHealth", height);
        DrawSectionHeading("HP and AP");
        if (combatSheet is { } sheet)
        {
            DrawHealthBar(sheet);
            DrawAbilityPointsBar(sheet.AbilityPoints, sheet.MaxAbilityPoints);
        }
        else DrawRefreshState(combatRefresh, "Character");
        EndCharacterPanel();
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterArmorClass", height);
        DrawCombatRatings(combatSheet);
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
        var height = ImGui.GetFrameHeightWithSpacing() * 13.5f;
        var wide = ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 64;
        if (!ImGui.BeginTable("CharacterStatsAndResources", wide ? 3 : 1, ImGuiTableFlags.SizingStretchSame)) return;
        ImGui.TableSetupColumn("Equipment", ImGuiTableColumnFlags.WidthStretch);
        if (wide)
        {
            ImGui.TableSetupColumn("Stats", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Inventory", ImGuiTableColumnFlags.WidthStretch);
        }
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterEquipment", height);
        DrawSectionHeading("Equipped Gear");
        if (combatSheet is { } sheet)
        {
            DrawEquippedGear(sheet, showDropHint: false);
            DrawSectionHeading("Potions");
            if (sheet.Potions is { Length: > 0 } slots) DrawReadyPotionSlots(slots, editLoadout: true);
            else ImGui.TextDisabled("Your classes grant no potion slots.");
        }
        EndCharacterPanel();
        if (CanEditLoadout && ReadLoadoutDrop(GearDrag) is { } gear) EquipInventoryItem(gear, potion: false);
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterStats", height);
        DrawCharacterStats();
        DrawCharacterEquipment();
        EndCharacterPanel();
        ImGui.TableNextColumn();
        DrawCharacterInventory(height);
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
                if (SupplyTarget(resource.Quota.Kind) is { } type && ReadLoadoutDrop(SupplyDrag) is { } supply)
                    UseSupply(supply, type);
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
        DrawPointMeter(quota, -1, 0, $"{quota.Remaining:N0} / {ResourceMaximum(quota):N0}");
    }

    private Quota? CurrentResource(string kind, DateTimeOffset now) =>
        quotas?.Items.FirstOrDefault(quota => quota.Kind == kind && quota.ResetAt > now && ResourceMaximum(quota) > 0);

    private static long ResourceMaximum(Quota quota) => (long)quota.Limit + quota.Bonus;

    private static void DrawPointMeter(Quota quota, float width, float height, string label)
    {
        var maximum = ResourceMaximum(quota);
        var fraction = maximum > 0 ? Math.Clamp((float)quota.Remaining / maximum, 0, 1) : 0;
        ImGui.ProgressBar(fraction, new(width, height), label);
    }
}
