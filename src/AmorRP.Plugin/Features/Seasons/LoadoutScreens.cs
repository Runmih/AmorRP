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

    private bool CanEditLoadout => combatSheet != null && !WriteBlocked && !SeasonReadOnly;

    private void DrawLoadoutSource(Holding item, bool potion)
    {
        if (!CanEditLoadout || item.Available == 0 || community == null) return;
        if (ImGui.BeginDragDropSource())
        {
            var payload = new LoadoutDrag(community.Id, item.Id);
            ImGui.SetDragDropPayload(potion ? PotionDrag : GearDrag,
                MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref payload, 1)));
            ImGui.TextUnformatted(item.Name);
            ImGui.EndDragDropSource();
        }
        if (ImGui.BeginPopupContextItem("LoadoutItem"))
        {
            if (ImGui.MenuItem("Equip")) EquipInventoryItem(item, potion);
            ImGui.EndPopup();
        }
    }

    private void DrawEquippedPane(bool potions)
    {
        ImGui.BeginChild("EquippedLoadout", new(0, 0), true);
        DrawSectionHeading(potions ? "Equipped potions" : "Gear slots");
        if (loadoutError.Length > 0) Wrapped(loadoutError);
        if (combatSheet is { } sheet)
        {
            if (potions)
            {
                for (var index = 0; index < CombatEquip.PotionSlotCount; index++)
                {
                    var slot = CombatEquip.PotionSlot(index);
                    var item = ReadyPotion(sheet, index);
                    DrawEquippedSlot(slot, $"Potion {index + 1}", item?.Name, item == null ? null : $"{item.Available} doses");
                    if (CanEditLoadout && ReadLoadoutDrop(PotionDrag) is { } drop) Equip(slot, drop);
                }
                ImGui.TextDisabled("Drag a stack here to add it to the Potion HUD.");
            }
            else
            {
                DrawGearSlot("weapon", "Weapon", sheet.Weapon);
                DrawGearSlot("armor", "Armor", sheet.Armor);
                var occupied = sheet.Weapon?.Gear.TwoHanded == true;
                DrawGearSlot("offhand", "Off-hand", sheet.OffHand, occupied);
                ImGui.TextDisabled("Drop gear anywhere in this pane.");
            }
        }
        else DrawRefreshState(combatRefresh, "Loadout");
        ImGui.EndChild();

        if (CanEditLoadout && ReadLoadoutDrop(potions ? PotionDrag : GearDrag) is { } dropped)
            EquipInventoryItem(dropped, potions);
    }

    private void DrawGearSlot(string slot, string label, EquippedItem? item, bool occupied = false) =>
        DrawEquippedSlot(slot, label, item?.Name, item == null ? null : GearLabel(item.Gear), occupied);

    private void DrawEquippedSlot(string slot, string label, string? name, string? details, bool occupied = false)
    {
        ImGui.PushID(slot);
        var value = occupied ? "Occupied by two-handed weapon" : (name ?? "Empty");
        ImGui.Selectable($"{label}  ·  {value.Replace("##", "# #")}###Slot", name != null, ImGuiSelectableFlags.None,
            new(0, ImGui.GetFrameHeight()));
        if (CanEditLoadout && name != null && ImGui.BeginPopupContextItem("EquippedActions"))
        {
            if (ImGui.MenuItem("Unequip")) Equip(slot, null);
            ImGui.EndPopup();
        }
        if (details != null && ImGui.IsItemHovered()) ImGui.SetTooltip(details + "\nRight-click to unequip.");
        ImGui.PopID();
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

        if (sheet.Potions?.Any(potionStack => potionStack?.Id == item.Id) == true) return;
        for (var index = 0; index < CombatEquip.PotionSlotCount; index++)
        {
            if (ReadyPotion(sheet, index) != null) continue;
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
                item = companionHoldings.Items.FirstOrDefault(x => x.Id == data.HoldingId && x.Available > 0);
        }
        ImGui.EndDragDropTarget();
        return item;
    }

    private static Holding? ReadyPotion(CombatSheet sheet, int index) =>
        sheet.Potions is { } potions && index < potions.Length ? potions[index] : null;

    public CombatSheet[] PotionHudRows() =>
        session is { } actor && actor.AccessExpiresAt > DateTimeOffset.UtcNow && serviceCompatible
        && community?.SeasonState == "active" && combatSheet is { Potions: { } potions } sheet && potions.Any(x => x != null)
            ? [sheet] : [];

    public void DrawPotionHud(CombatSheet[] rows)
    {
        if (configuration.PotionHud.ShowHeader) DrawSectionHeading("Potions");
        if (rows.Length == 0) { ImGui.TextDisabled("No potions equipped"); return; }
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var widthPerSlot = (ImGui.GetContentRegionAvail().X - spacing * (CombatEquip.PotionSlotCount - 1)) / CombatEquip.PotionSlotCount;
        var cell = Math.Clamp(widthPerSlot, 1, ImGui.GetFrameHeight() * 1.65f);
        for (var index = 0; index < CombatEquip.PotionSlotCount; index++)
        {
            StartTradeCell(index, CombatEquip.PotionSlotCount);
            ImGui.PushID(index);
            var item = ReadyPotion(rows[0], index);
            ImGui.BeginDisabled(item == null || item.Available == 0 || WriteBlocked || SeasonReadOnly);
            if (DrawItemSlot(item?.TypeId ?? "potion", item?.Available ?? 0, "###ReadyPotion", cell) && item != null)
                Mutate("POST", $"api/v2/seasons/{community!.Id}/inventory/{item.Id}/use",
                    new ConsumptionRequest(item.Version, false, "", index), activity: $"Consume {item.Name}");
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(item == null ? $"Potion {index + 1} · Empty" : $"{item.Name} · {item.Available} doses");
            ImGui.PopID();
        }
    }
}
