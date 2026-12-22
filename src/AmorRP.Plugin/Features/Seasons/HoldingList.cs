using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static FontAwesomeIcon ItemTypeIcon(string type) => type switch
    {
        "potion" or "poison" or "explosive" or "drug" or "medicine" => FontAwesomeIcon.Flask,
        "meal" => FontAwesomeIcon.PlateWheat,
        "drink" => FontAwesomeIcon.MugHot,
        "dessert" => FontAwesomeIcon.Cookie,
        "weapon" => FontAwesomeIcon.Khanda,
        "armor" => FontAwesomeIcon.Tshirt,
        "shield" => FontAwesomeIcon.ShieldAlt,
        CraftingTypes.TempArmor => FontAwesomeIcon.LayerGroup,
        "book" or "tome" => FontAwesomeIcon.Book,
        "letter" => FontAwesomeIcon.Envelope,
        CraftingTypes.RewardSupply or CraftingTypes.OtherItem => FontAwesomeIcon.Box,
        _ => FontAwesomeIcon.StickyNote
    };

    private static void DrawItemTypeIcon(string type) => UiIcons.Draw(ItemTypeIcon(type));
    private static void DrawHoldingRows(string id, Holding[] items, Guid? selected, Action<Holding> select)
    {
        if (!ImGui.BeginTable(id, 4, ListRows | ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("Available", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Available").X);
        ImGui.TableSetupColumn("Reserved", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Reserved").X);
        ImGui.TableHeadersRow();
        foreach (var item in items)
        {
            ImGui.PushID(item.Id.ToString()); ImGui.TableNextRow(); ImGui.TableNextColumn();
            if (SelectListRow(item.Name + "###Holding", selected == item.Id, fullWidth: true)) select(item);
            ImGui.TableNextColumn(); DrawItemTypeIcon(item.TypeId); ImGui.SameLine(); ImGui.TextUnformatted(TypeName(item.TypeId));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(item.Available.ToString());
            ImGui.TableNextColumn(); ImGui.TextUnformatted(item.Reserved.ToString()); ImGui.PopID();
        }
        ImGui.EndTable();
    }
}
