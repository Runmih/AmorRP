using AmorRP.Plugin.Services.Ui;
using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Core.Combat;
using AmorRP.Core.Items;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private void DrawEquippedGear(CombatSheet sheet, bool showDropHint = true)
    {
        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var scale = Math.Max(.01f, Math.Min(ImGui.GetFrameHeight() / 22f, width / 250f));
        var center = origin + new Vector2(width / 2, 0);
        Vector2 At(float x, float y) => center + new Vector2(x, y) * scale;

        var draw = ImGui.GetWindowDrawList();
        var silhouette = ImGui.GetColorU32(new Vector4(.18f, .20f, .24f, 1));
        var guide = ImGui.GetColorU32(new Vector4(.42f, .35f, .24f, .32f));
        draw.AddCircle(At(0, 108), 87 * scale, guide, 48, scale);
        draw.AddCircleFilled(At(0, 32), 16 * scale, silhouette);
        draw.AddLine(At(0, 44), At(0, 62), silhouette, 15 * scale);
        draw.AddQuadFilled(At(-31, 61), At(31, 61), At(20, 121), At(-20, 121), silhouette);
        foreach (var side in new[] { -1, 1 })
        {
            draw.AddLine(At(side * 25, 69), At(side * 51, 94), silhouette, 18 * scale);
            draw.AddLine(At(side * 51, 94), At(side * 74, 113), silhouette, 15 * scale);
            draw.AddLine(At(side * 11, 116), At(side * 20, 175), silhouette, 19 * scale);
            draw.AddLine(At(side * 20, 175), At(side * 23, 187), silhouette, 18 * scale);
        }

        var cell = 56 * scale;
        var showLabels = width >= ImGui.GetFontSize() * 11;
        DrawGearSlot(At(0, 83), cell, "armor", "Armor", ItemTypeIcon("armor"), sheet.Armor, showLabels);
        var unarmed = sheet.Weapon == null;
        DrawGearSlot(At(-83, 113), cell, "weapon", unarmed ? CombatRules.UnarmedName : "Weapon",
            unarmed ? FontAwesomeIcon.FistRaised : ItemTypeIcon("weapon"), sheet.Weapon, showLabels);
        var twoHanded = sheet.Weapon?.Gear.TwoHanded == true;
        DrawGearSlot(At(83, 113), cell, "offhand", "Off-hand", twoHanded ? FontAwesomeIcon.Lock : ItemTypeIcon("shield"),
            sheet.OffHand, showLabels, twoHanded);
        var reinforcement = sheet.Protection is { } protection && sheet.TempArmor != null
            ? $"{protection.ItemPoints} / {protection.ItemMaximum} Armor HP · {sheet.TempArmorQuantity} in stack" : null;
        DrawGearSlot(At(0, 161), cell, CraftingTypes.TempArmor, "Temp Armor", ItemTypeIcon(CraftingTypes.TempArmor),
            sheet.TempArmor, showLabels, details: reinforcement);

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(width, 218 * scale));
        if (showDropHint) ImGui.TextDisabled("Drop gear anywhere here.");
    }

    private void DrawGearSlot(Vector2 center, float size, string slot, string label, FontAwesomeIcon icon,
        EquippedItem? equipped, bool showLabel, bool locked = false, string? details = null)
    {
        var top = center - new Vector2(size / 2);
        ImGui.SetCursorScreenPos(top);
        ImGui.PushID(slot);
        var gold = ImGui.GetColorU32(InventoryGold);
        if (equipped != null) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.27f, .23f, .16f, 1));
        ImGui.PushStyleColor(ImGuiCol.Text, equipped != null ? gold : ImGui.GetColorU32(ImGuiCol.TextDisabled));
        ImGui.PushFont(UiBuilder.IconFont);
        ImGui.Button(icon.ToIconString() + "###Slot", new Vector2(size));
        ImGui.PopFont();
        ImGui.PopStyleColor(equipped != null ? 2 : 1);
        var bottom = ImGui.GetItemRectMax();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRect(top, bottom, equipped != null ? gold : ImGui.GetColorU32(ImGuiCol.Border), ImGui.GetStyle().FrameRounding);
        if (showLabel)
        {
            var labelWidth = ImGui.CalcTextSize(label).X;
            draw.AddText(new Vector2(center.X - labelWidth / 2, bottom.Y + ImGui.GetStyle().ItemSpacing.Y),
                ImGui.GetColorU32(ImGuiCol.TextDisabled), label);
        }
        if (ImGui.IsItemHovered())
        {
            using (UiTooltip.Begin())
            {
                ImGui.TextUnformatted(label);
                if (locked) ImGui.TextUnformatted("Occupied by your two-handed weapon.");
                else if (equipped != null)
                {
                    ImGui.TextUnformatted(equipped.Name);
                    ImGui.TextUnformatted(details ?? GearLabel(equipped.Gear));
                    if (CanEditLoadout) ImGui.TextDisabled("Right-click to unequip.");
                }
                else ImGui.TextDisabled(slot == "weapon" ? "Default Strength attack" : "Empty");
            }
        }
        DrawUnequipMenu(slot, equipped != null);
        ImGui.PopID();
    }
}
