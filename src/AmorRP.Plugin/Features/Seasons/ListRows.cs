using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const ImGuiTableFlags ListRows = UiListRows.ListRows;
    private static float RowActionWidth => UiListRows.RowActionWidth;
    private static void ListActionsColumn(int count = 1) => UiListRows.ListActionsColumn(count);
    private static bool SelectListRow(string label, bool selected, bool fullWidth = false) =>
        UiListRows.SelectListRow(label, selected, fullWidth);

    private bool RowAction(FontAwesomeIcon icon, string label, bool destructive = false, bool active = false,
        bool mutation = true, string? tooltip = null) =>
        UiListRows.RowAction(icon, label, mutation && (WriteBlocked || SeasonReadOnly), destructive,
            active ? InventoryGold : null, tooltip);
}
