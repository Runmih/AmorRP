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
        if (!CanEditLoadout || item.Available == 0 || community == null || (potion && combatSheet?.Potions is not { Length: > 0 })) return;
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
        if (loadoutError.Length > 0) Wrapped(loadoutError);
        if (combatSheet is { } sheet)
        {
            if (potions) DrawPotionSlots(sheet);
            else DrawEquippedGear(sheet);
        }
        else DrawRefreshState(combatRefresh, "Loadout");
        ImGui.EndChild();

        if (CanEditLoadout && (!potions || combatSheet?.Potions is { Length: > 0 })
            && ReadLoadoutDrop(potions ? PotionDrag : GearDrag) is { } dropped)
            EquipInventoryItem(dropped, potions);
    }

    private void DrawPotionSlots(CombatSheet sheet)
    {
        var slots = sheet.Potions ?? [];
        if (slots.Length == 0)
        {
            Wrapped("Your classes grant no potion slots.");
            return;
        }
        for (var index = 0; index < slots.Length; index++)
        {
            var slot = CombatEquip.PotionSlot(index);
            var item = slots[index];
            ImGui.PushID(slot);
            var value = (item?.Name ?? "Empty").Replace("##", "# #");
            ImGui.Selectable($"Potion {index + 1}  ·  {value}###Slot", item != null, ImGuiSelectableFlags.None,
                new(0, ImGui.GetFrameHeight()));
            if (CanEditLoadout && ReadLoadoutDrop(PotionDrag) is { } drop) Equip(slot, drop);
            if (item != null && ImGui.IsItemHovered()) ImGui.SetTooltip($"{item.Available} doses\nRight-click to unequip.");
            DrawUnequipMenu(slot, item != null);
            ImGui.PopID();
        }
        ImGui.TextDisabled("Drag a stack here to add it to the Potion HUD.");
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
                item = companionHoldings.Items.FirstOrDefault(x => x.Id == data.HoldingId && x.Available > 0);
        }
        ImGui.EndDragDropTarget();
        return item;
    }

    public CombatSheet[] PotionHudRows() =>
        session is { } actor && actor.AccessExpiresAt > DateTimeOffset.UtcNow && serviceCompatible
        && community?.SeasonState == "active" && combatSheet is { Potions: { } potions } sheet && potions.Any(x => x != null)
            ? [sheet] : [];

    public void DrawPotionHud(CombatSheet[] rows)
    {
        if (configuration.PotionHud.ShowHeader) DrawSectionHeading("Potions");
        if (rows.Length == 0 || rows[0].Potions is not { Length: > 0 } slots)
        { ImGui.TextDisabled("No potions equipped"); return; }
        DrawReadyPotionSlots(slots);
    }

    private void DrawReadyPotionSlots(Holding?[] slots)
    {
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var widthPerSlot = (ImGui.GetContentRegionAvail().X - spacing * (slots.Length - 1)) / slots.Length;
        var cell = Math.Clamp(widthPerSlot, 1, ImGui.GetFrameHeight() * 1.65f);
        for (var index = 0; index < slots.Length; index++)
        {
            StartTradeCell(index, slots.Length);
            ImGui.PushID(index);
            var item = slots[index];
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
