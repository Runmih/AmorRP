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
            var name = characterDescriptionProfile?.Nickname ?? actor.Character.DisplayName;
            ImGui.TextColored(InventoryGold, name);
            if (classState is { } state && state.Selected.Length > 0)
            {
                UiPanels.ContinueLine(ImGui.GetFontSize() * 12);
                ImGui.TextDisabled(string.Join(" · ", state.Policy.Classes.Where(c => state.Selected.Contains(c.Id)).Select(c => c.Name)));
            }
            var balance = CoinBalance().FirstOrDefault() ?? "—";
            var width = ImGui.CalcTextSize(balance).X + ImGui.GetFrameHeightWithSpacing();
            UiPanels.ContinueLine(width);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - width));
            UiIcons.Draw(FontAwesomeIcon.Coins);
            ImGui.SameLine();
            ImGui.TextColored(InventoryGold, balance);
            ImGui.Spacing();
        }
        DrawCharacterLoadout();
        var pair = ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 48;
        if (ImGui.BeginTable("ProfileAndConnections", pair ? 2 : 1))
        {
            ImGui.TableNextColumn();
            var minimum = ImGui.GetFrameHeightWithSpacing() * 5;
            var rowHeight = pair ? Math.Max(minimum, Math.Max(profileHeight, connectionsHeight)) : minimum;
            UiPanels.MeasuredSurface("Profile", ref profileHeight, rowHeight, DrawCharacterDescription);
            ImGui.TableNextColumn();
            UiPanels.MeasuredSurface("Connections", ref connectionsHeight, rowHeight, DrawDiscordPlayer);
            ImGui.EndTable();
        }
    }

    private void DrawCharacterSummary()
    {
        if (combatSheet is { } sheet)
        {
            DrawHealthBar(sheet);
            if (sheet.Death?.DeadUntil is { } until) Wrapped($"Revival · {DeathTime(until)}");
            else if (sheet.Death is { WeakUntil: { } expires } state)
                Wrapped($"Weakness · Death DC +{state.Penalty} until {expires.LocalDateTime:g}");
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
            : AttackHint(attack),
            active.Where(effect => effect.Kind == "attack").ToArray());
        DrawCombatRating("Damage", attack == null ? "—" : AttackDamageLabel(attack), attack == null ? null
            : $"{attack.Weapon} · Damage on a hit. Minimum 0.\nCritical hits double any damage dice.");
        DrawCombatRating("Movement", sheet == null ? "—" : sheet.Movement.ToString(), "Movement per turn. Class modifiers apply to the season's base value.");
        ImGui.EndTable();
    }

    private static string AttackHint(CombatAttackProfile attack) =>
        $"{attack.Weapon} · d20 {Signed(attack.Accuracy)} against the target’s AC.\n" +
        RollBonuses(attack.Ability, attack.AbilityModifier, attack.Proficiency, attack.StatusModifier);

    private static string RollBonuses(string ability, int modifier, int proficiency, int effects) =>
        $"{ability} {Signed(modifier)}, proficiency {Signed(proficiency)}, effects {Signed(effects)}.";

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
        if (combatSheet?.Death != null) summaryHeight += frame * 2;
        if (combatSheet?.Protection != null) summaryHeight += frame;
        if (combatSheet?.Potions is { Length: > 5 }) summaryHeight += ImGui.GetFrameHeight() * 1.65f + ImGui.GetStyle().ItemSpacing.Y;
        BeginCharacterPanel("CharacterEquipment", summaryHeight);
        DrawCharacterSummary();
        EndCharacterPanel();
        if (CanEditLoadout && ReadLoadoutDrop(GearDrag) is { } gear) EquipInventoryItem(gear, potion: false);
        ImGui.TableNextColumn();
        DrawCharacterInventory(wide ? summaryHeight : frame * 15);
        ImGui.TableNextColumn();
        BeginCharacterPanel("CharacterStats", statsHeight);
        DrawCharacterStats();
        DrawCharacterEquipment();
        EndCharacterPanel();
        ImGui.TableNextColumn();
        UiPanels.MeasuredSurface("ResourcesAndClasses", ref resourcesHeight, statsHeight, DrawResourcesAndClasses);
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

    private float profileHeight, connectionsHeight, resourcesHeight;

    private void DrawResourcesAndClasses()
    {
        DrawCharacterResources();
        ImGui.Spacing();
        DrawCharacterClasses();
    }

    private void DrawCharacterResources()
    {
        var now = DateTimeOffset.UtcNow;
        (string Kind, string Label, bool Enabled)[] options =
        [
            ("potion_points", "Alchemy", CanCraftPotions),
            ("cooking_points", "Cooking", CanCraftCooking),
            (CombatRules.BlacksmithingQuota, "Blacksmithing", CanBlacksmith),
            ("gathering_points", "Adventuring", CanGather),
            ("letters", "Writing", true)
        ];
        var resources = (from option in options
                         where option.Enabled
                         join quota in quotas?.Items ?? [] on option.Kind equals quota.Kind
                         where quota.ResetAt > now && ResourceMaximum(quota) > 0
                         select (option.Label, Quota: quota)).ToArray();
        if (resources.Length == 0)
        {
            DrawRefreshState(inventoryRefresh, "Resources");
            return;
        }

        var reset = resources.Min(resource => resource.Quota.ResetAt).LocalDateTime;
        ImGui.TextColored(InventoryGold, "Crafting and writing");
        var resetLabel = $"Resets {reset:dddd}";
        var size = ImGui.CalcTextSize(resetLabel).X;
        UiPanels.ContinueLine(size);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - size));
        ImGui.TextDisabled(resetLabel);
        if (ImGui.IsItemHovered()) UiTooltip.Show($"Next reset · {reset:g} (local time)");
        ImGui.Separator();
        var meterWidth = resources.Max(r => Math.Max(ImGui.CalcTextSize(r.Label).X,
            ImGui.CalcTextSize($"{r.Quota.Remaining:N0} / {r.Quota.Limit:N0}").X + 2 * ImGui.GetStyle().FramePadding.X));
        var columns = Math.Clamp((int)(ImGui.GetContentRegionAvail().X / (meterWidth + 2 * ImGui.GetStyle().CellPadding.X + 2)), 1, Math.Min(5, resources.Length));
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, PluginTheme.SelectedButton);
        if (ImGui.BeginTable("CharacterResources", columns, ImGuiTableFlags.SizingStretchSame))
        {
            foreach (var resource in resources)
            {
                ImGui.TableNextColumn();
                ImGui.PushID(resource.Quota.Kind);
                ImGui.TextUnformatted(resource.Label);
                DrawPointMeter(resource.Quota, -1, 0, $"{resource.Quota.Remaining:N0} / {resource.Quota.Limit:N0}");
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        ImGui.PopStyleColor();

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
