using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const ImGuiTableFlags ListRows = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH;
    private static float RowActionWidth => ImGui.GetFrameHeight();

    private static void ListActionsColumn(int count = 1) =>
        ImGui.TableSetupColumn("##Actions", ImGuiTableColumnFlags.WidthFixed,
            RowActionWidth * count + ImGui.GetStyle().ItemSpacing.X * (count - 1));

    private static bool SelectListRow(string label, bool selected, bool fullWidth = false)
    {
        if (selected) ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.Header));
        ImGui.AlignTextToFramePadding();
        return ImGui.Selectable(label, selected, fullWidth ? ImGuiSelectableFlags.SpanAllColumns : ImGuiSelectableFlags.None,
            new(0, ImGui.GetFrameHeight()));
    }

    private bool RowAction(FontAwesomeIcon icon, string label, bool destructive = false, bool active = false, bool mutation = true, string? tooltip = null)
    {
        ImGui.BeginDisabled(mutation && (WriteBlocked || SeasonReadOnly));
        var muted = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        muted.W *= .72f;
        ImGui.PushStyleColor(ImGuiCol.Text, active ? InventoryGold : muted);
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
        if (destructive) ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.52f, .19f, .20f, .85f));
        ImGui.PushFont(UiBuilder.IconFont);
        var clicked = ImGui.Button(icon.ToIconString() + "###" + label, new Vector2(RowActionWidth));
        ImGui.PopFont();
        ImGui.PopStyleColor(destructive ? 3 : 2);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(tooltip ?? label);
        ImGui.EndDisabled();
        return clicked;
    }
}
