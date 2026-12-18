using System.Numerics;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AmorRP.Plugin.Features.Shell;

internal sealed class PanelHandle
{
    private bool pinned, dragging;
    private double visibleUntil;
    private Vector2 gripOffset;
    private (bool Docked, LauncherEdge Edge, bool AutoHide) placement;

    public bool IsExpanded(bool docked, LauncherEdge edge, bool autoHide)
    {
        var next = (docked, edge, autoHide);
        if (next != placement)
        {
            pinned = dragging = false;
            visibleUntil = 0;
            placement = next;
        }
        return !docked || !autoHide || pinned || dragging || ImGui.GetTime() < visibleUntil;
    }

    public void HoldOpen() => visibleUntil = ImGui.GetTime() + .35;

    public void Reveal(bool docked, LauncherEdge edge, bool autoHide)
    {
        IsExpanded(docked, edge, autoHide);
        HoldOpen();
    }

    public void Draw(LauncherDock dock, Func<PanelPlacement, LauncherDock> place, Action<PanelPlacement> move, Action save,
        Action toggleDock, Action? openSettings = null, Action? openLog = null, string? status = null)
    {
        ImGui.SetCursorScreenPos(dock.Position + dock.GripPosition);
        var clicked = ImGui.InvisibleButton("##LauncherDockHandle", dock.GripSize);
        var hovered = ImGui.IsItemHovered();
        if (hovered || ImGui.IsItemActive()) HoldOpen();
        if (hovered || dragging) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        var center = dock.Position + dock.GripPosition + dock.GripSize / 2;
        var pointer = ImGui.GetMousePos();
        if (ImGui.IsItemActivated()) gripOffset = center - pointer;
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            dragging = true;
        if (dragging)
        {
            var viewport = ImGui.GetMainViewport();
            var (next, preview) = LauncherDock.DropAt(pointer, pointer + gripOffset, viewport.WorkPos, viewport.WorkSize,
                32 * ImGuiHelpers.GlobalScale, placement.Edge, place);
            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                dragging = false;
                move(next);
                save();
            }
            else if (ImGui.IsItemActive())
            {
                var draw = ImGui.GetForegroundDrawList(viewport);
                var accent = PluginTheme.Accent;
                accent.W = next.Docked ? .24f : .11f;
                draw.AddRectFilled(preview.Position, preview.Position + preview.Size, ImGui.GetColorU32(accent), 5);
                accent.W = next.Docked ? 1 : .65f;
                draw.AddRect(preview.Position, preview.Position + preview.Size, ImGui.GetColorU32(accent), 5, ImDrawFlags.None, 2);
            }
            else dragging = false;
        }
        else if (clicked && placement.Docked && placement.AutoHide)
            pinned = !pinned;

        var horizontal = !placement.Docked || LauncherDock.IsHorizontal(placement.Edge);
        var half = dock.GripSize * (horizontal ? new Vector2(.36f, .12f) : new Vector2(.12f, .36f));
        var tint = PluginTheme.Accent;
        tint.W = hovered || dragging || pinned ? 1 : .62f;
        ImGui.GetWindowDrawList().AddRectFilled(center - half, center + half, ImGui.GetColorU32(tint), 2);
        if (ImGui.BeginPopupContextItem("##PanelOptions"))
        {
            HoldOpen();
            if (ImGui.MenuItem(placement.Docked ? "Undock" : "Dock")) { toggleDock(); save(); }
            if (openSettings != null && ImGui.MenuItem("Settings")) openSettings();
            if (openLog != null && ImGui.MenuItem("Activity Log")) openLog();
            ImGui.EndPopup();
        }
        else if (hovered && !dragging)
            ImGui.SetTooltip((placement.Docked && placement.AutoHide
                ? "Drag to any edge to dock, or away to float. Click to pin. Right-click for options."
                : "Drag to move or dock at a screen edge. Right-click for options.") + (status == null ? "" : "\n" + status));
    }

    public void Closed()
    {
        pinned = dragging = false;
        visibleUntil = 0;
    }
}
