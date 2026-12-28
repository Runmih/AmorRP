using System.Numerics;
using AmorRP.Contracts.Roleplay;
using AmorRP.Plugin.Services.Ui;
using AmorRP.Plugin.Features.Shell;
using System.Runtime.InteropServices;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const string GearDrag = "AmorRP_Gear";
    private const string PotionDrag = "AmorRP_Potion";
    private readonly record struct LoadoutDrag(Guid SeasonId, Guid HoldingId);
    private string loadoutError = "";
    public Action<bool>? SetPotionHudVisible { get; set; }

    private bool CanEditLoadout => combatSheet != null && !WriteBlocked && !SeasonGameplayUnavailable;

    private void DrawLoadoutSource(Holding item, bool potion)
    {
        if (!CanEditLoadout || item.Available == 0 || community == null || (potion && combatSheet?.Potions is not { Length: > 0 })) return;
        DrawInventoryDragSource(item, potion ? PotionDrag : GearDrag);
        if (ImGui.BeginPopupContextItem("LoadoutItem"))
        {
            if (ImGui.MenuItem("Equip")) EquipInventoryItem(item, potion);
            ImGui.EndPopup();
        }
    }

    private void DrawInventoryDragSource(Holding item, string type)
    {
        if (community == null || !ImGui.BeginDragDropSource()) return;
        var payload = new LoadoutDrag(community.Id, item.Id);
        ImGui.SetDragDropPayload(type, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref payload, 1)));
        ImGui.TextUnformatted(item.Name);
        ImGui.EndDragDropSource();
    }

    private void DrawUnequipMenu(string slot, bool equipped)
    {
        if (!CanEditLoadout || !equipped || !ImGui.BeginPopupContextItem("EquippedActions")) return;
        if (ImGui.MenuItem("Unequip")) Equip(slot, null);
        ImGui.EndPopup();
    }

    private void EquipInventoryItem(Holding item, bool potion)
    {
        if (combatSheet is not { } sheet) return;
        if (!potion)
        {
            if (item.TypeId == "shield" && sheet.Weapon?.Gear.TwoHanded == true)
            {
                LoadoutError("The equipped two-handed weapon occupies your off-hand.");
                return;
            }
            Equip(item.TypeId == "shield" ? "offhand" : item.TypeId, item);
            return;
        }

        var slots = sheet.Potions ?? [];
        if (slots.Length == 0 || slots.Any(stack => stack?.Id == item.Id)) return;
        for (var index = 0; index < slots.Length; index++)
        {
            if (slots[index] != null) continue;
            Equip(CombatEquip.PotionSlot(index), item);
            return;
        }
        LoadoutError("All potion slots are occupied. Drop the stack on a slot to replace it.");
    }

    private void LoadoutError(string reason)
    {
        loadoutError = reason;
        feedback.AddHistory("Loadout", reason, DateTimeOffset.UtcNow, isError: true);
    }

    private void Equip(string slot, Holding? item)
    {
        if (combatSheet is not { } sheet || !CanEditLoadout) return;
        loadoutError = "";
        Mutate("PUT", CombatPath + "/equipment", new CombatEquip(sheet.Version, slot, item?.Id),
            activity: item == null ? "Unequip " + slot : "Equip " + item.Name);
    }

    private unsafe Holding? ReadLoadoutDrop(string type)
    {
        if (!ImGui.BeginDragDropTarget()) return null;
        Holding? item = null;
        var payload = ImGui.AcceptDragDropPayload(type);
        if (!payload.IsNull && payload.IsDelivery() && payload.DataSize == sizeof(LoadoutDrag))
        {
            var data = *(LoadoutDrag*)payload.Data;
            if (data.SeasonId == community?.Id)
                item = characterInventory.Items.FirstOrDefault(x => x.Id == data.HoldingId && x.Available > 0);
        }
        ImGui.EndDragDropTarget();
        return item;
    }

    public CombatSheet[] PotionHudRows() =>
        session is { } actor && actor.AccessExpiresAt > DateTimeOffset.UtcNow && serviceCompatible
        && community?.SeasonState == "active" && combatSheet is { Potions: { } potions } sheet && potions.Any(x => x != null)
            ? [sheet] : [];

    private static float PotionIconSize(float size) =>
        ImGui.GetFrameHeight() * 1.65f * LauncherDock.ClampPercent(size, 60, 160, 100) / 100;

    internal static Vector2 MeasurePotionHud(CombatSheet[] rows, HudLayout layout)
    {
        var count = rows.FirstOrDefault()?.Potions?.Count(item => item != null) ?? 0;
        var slot = PotionIconSize(layout.Width);
        var spacing = ImGui.GetStyle().ItemSpacing;
        var columns = PotionColumns(count);
        var width = count == 0 ? ImGui.CalcTextSize("No potions equipped").X : slot * columns + spacing.X * (columns - 1);
        var height = count > columns ? 2 * slot + spacing.Y : count == 0 ? ImGui.GetTextLineHeight() : slot;
        if (layout.ShowHeader)
        {
            width = Math.Max(width, ImGui.CalcTextSize("Potions").X);
            height += ImGui.GetTextLineHeightWithSpacing();
        }
        return new((float)Math.Ceiling(width), (float)Math.Ceiling(height));
    }

    private static int PotionColumns(int count) => Math.Min(5, count);

    public void DrawPotionHud(CombatSheet[] rows)
    {
        var hud = InterfaceSettings.PotionHud;
        if (hud.ShowHeader) ImGui.TextColored(InventoryGold, "Potions");
        if (rows.Length == 0 || rows[0].Potions is not { Length: > 0 } slots)
        { ImGui.TextDisabled("No potions equipped"); return; }
        DrawReadyPotionSlots(slots, hudIconSize: PotionIconSize(hud.Width));
    }

    private void DrawReadyPotionSlots(Holding?[] slots, bool editLoadout = false, float? hudIconSize = null, PlaySessionView? room = null)
    {
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var visible = hudIconSize.HasValue ? slots.Count(item => item != null) : slots.Length;
        if (visible == 0) return;
        var columns = PotionColumns(visible);
        var widthPerSlot = (ImGui.GetContentRegionAvail().X - spacing * (columns - 1)) / columns;
        var cell = Math.Clamp(widthPerSlot, 1, hudIconSize ?? ImGui.GetFrameHeight() * 1.65f);
        var drawn = 0;
        for (var index = 0; index < slots.Length; index++)
        {
            var item = slots[index];
            if (hudIconSize.HasValue && item == null) continue;
            StartTradeCell(drawn++, columns);
            ImGui.PushID(index);
            var targetOk = ResolveRecipient(item?.UseTarget, out var recipient, out var targetLabel);
            if (room != null && item?.UseTarget != null)
            {
                recipient = sessionTarget?.Player;
                targetOk = recipient.HasValue || item.UseTarget == "either";
                targetLabel = recipient.HasValue ? room.Players.FirstOrDefault(p => p.Id == recipient)?.Name ?? "Player" :
                    targetOk ? "Self" : "Select a player on the board";
            }
            var canConsume = targetOk && item is { Available: > 0 } && !WriteBlocked && !SeasonGameplayUnavailable;
            ImGui.BeginDisabled(!editLoadout && !canConsume);
            float? glyphScale = hudIconSize.HasValue ? cell / (ImGui.GetFrameHeight() * 1.65f) : null;
            if (DrawItemSlot(item?.TypeId ?? "potion", item?.Available ?? 0, "###ReadyPotion", cell, glyphScale) && canConsume && item != null)
                Mutate("POST", $"api/v2/seasons/{(room == null ? community!.Id : playSessionSeason!.Value)}/inventory/{item.Id}/use",
                    new ConsumptionRequest(item.Version, false, "", index, recipient, room?.Encounter?.TurnId), activity: $"Consume {item.Name}");
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                var label = item == null ? $"Potion {index + 1} · Empty" : $"{item.Name} · {item.Available} doses";
                if (item?.UseTarget != null) label += "\nTarget · " + targetLabel;
                if (editLoadout && CanEditLoadout) label += item == null ? "\nDrop a potion here to equip it." : "\nRight-click to unequip or drop a potion to replace it.";
                using (UiTooltip.Begin()) Wrapped(label);
            }
            if (editLoadout && CanEditLoadout)
            {
                var slot = CombatEquip.PotionSlot(index);
                if (ReadLoadoutDrop(PotionDrag) is { } drop && drop.Id != item?.Id) Equip(slot, drop);
                DrawUnequipMenu(slot, item != null);
            }
            ImGui.PopID();
        }
    }
}
