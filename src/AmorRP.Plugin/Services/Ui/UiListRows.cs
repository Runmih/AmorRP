using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Services.Ui;

internal static class UiListRows
{
    public const ImGuiTableFlags ListRows = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH;
    public static float RowActionWidth => ImGui.GetFrameHeight();

    public static void ListActionsColumn(int count = 1) =>
        ImGui.TableSetupColumn("##Actions", ImGuiTableColumnFlags.WidthFixed,
            RowActionWidth * count + ImGui.GetStyle().ItemSpacing.X * (count - 1));

    public static bool SelectListRow(string label, bool selected, bool fullWidth = false)
    {
        if (selected) ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.Header));
        ImGui.AlignTextToFramePadding();
        return ImGui.Selectable(label, selected, fullWidth ? ImGuiSelectableFlags.SpanAllColumns : ImGuiSelectableFlags.None,
            new(0, ImGui.GetFrameHeight()));
    }

    public static bool RowAction(FontAwesomeIcon icon, string label, bool disabled, bool destructive,
        Vector4? activeColor, string? tooltip = null)
    {
        ImGui.BeginDisabled(disabled);
        var muted = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        muted.W *= .72f;
        ImGui.PushStyleColor(ImGuiCol.Text, activeColor ?? muted);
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
