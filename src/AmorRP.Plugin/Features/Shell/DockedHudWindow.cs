using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace AmorRP.Plugin.Features.Shell;

internal readonly record struct HudLayout(bool Docked, LauncherEdge Edge, bool AutoHide, float Position,
    Vector2 FloatingPosition, float Width, float Opacity, float BackgroundOpacity, bool ShowHeader, bool HideWhenEmpty);

internal sealed class DockedHudWindow<T>(string title, string contentId, Func<HudLayout> layout,
    Action<PanelPlacement> move, Action save, Func<T[]> read, Action<T[]> draw, Func<bool> loaded,
    float baseWidth = 210, Func<T[], int>? frameRows = null, Func<T[]>? sampleRows = null,
    Func<T[], HudLayout, Vector2>? measure = null, bool alwaysUseSample = false)
    : Window(title,
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove
        | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoCollapse
        | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNavFocus)
{
    private readonly PanelHandle handle = new();
    private LauncherDock dock;
    private bool expanded;
    private Vector2 contentSize;
    private T[] rows = [];
    private HudLayout current;
    public bool Preview { get; set; }

    public override bool DrawConditions()
    {
        if (!loaded()) return false;
        current = layout();
        rows = read();
        if (Preview && (alwaysUseSample || rows.Length == 0) && sampleRows != null) rows = sampleRows();
        return Preview || rows.Length > 0 || !current.HideWhenEmpty;
    }

    public void Reveal()
    {
        var placement = layout();
        handle.Reveal(placement.Docked, placement.Edge, placement.AutoHide);
    }

    public override void PreDraw()
    {
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        var scale = ImGuiHelpers.GlobalScale;
        var size = LauncherDock.ClampPercent(current.Width, 60, 160, 100) / 100;
        expanded = handle.IsExpanded(current.Docked, current.Edge, current.AutoHide) || Preview;
        var lineCount = (frameRows == null ? Math.Min(8, rows.Length) : 0) + (current.ShowHeader ? 1 : 0);
        var contentHeight = Math.Max(ImGui.GetTextLineHeightWithSpacing(),
            lineCount * ImGui.GetTextLineHeightWithSpacing() + (frameRows?.Invoke(rows) ?? 0) * ImGui.GetFrameHeightWithSpacing());
        contentSize = measure?.Invoke(rows, current) ?? new Vector2(baseWidth * scale * size, contentHeight);
        dock = Place(new(current.Docked, current.Edge, current.Docked ? new(current.Position, 0) : current.FloatingPosition), expanded);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.SetNextWindowPos(dock.Position, ImGuiCond.Always);
        ImGui.SetNextWindowSize(dock.Size, ImGuiCond.Always);
    }

    public override void PostDraw() => ImGui.PopStyleVar(2);
    public override void OnClose() => handle.Closed();

    private LauncherDock Place(PanelPlacement placement, bool show)
    {
        var viewport = ImGui.GetMainViewport();
        var scale = ImGuiHelpers.GlobalScale;
        return LauncherDock.PlacePanel(placement.Edge, viewport.WorkPos, viewport.WorkSize, placement.Position.X,
            contentSize, scale, show, placement.Docked, placement.Position, 6 * scale);
    }

    public override void Draw()
    {
        var opacity = LauncherDock.ClampPercent(current.Opacity, 25, 100, 100) / 100;
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * opacity);
        try
        {
            if (expanded)
            {
                if (ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByPopup | ImGuiHoveredFlags.ChildWindows)) handle.HoldOpen();
                var background = ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg];
                background.W *= LauncherDock.ClampPercent(current.BackgroundOpacity, 0, 100, 100) / 100;
                ImGui.GetWindowDrawList().AddRectFilled(dock.Position, dock.Position + dock.Size,
                    ImGui.GetColorU32(background), ImGui.GetStyle().WindowRounding);
            }
            handle.Draw(dock, placement => Place(placement, true), move, save);
            if (!expanded) return;

            ImGui.SetCursorScreenPos(dock.Position + dock.ButtonsPosition);
            var available = dock.Size - dock.ButtonsPosition - new Vector2(6 * ImGuiHelpers.GlobalScale);
            if (current.Docked && current.Edge == LauncherEdge.Bottom) available.Y -= dock.GripSize.Y;
            if (current.Docked && current.Edge == LauncherEdge.Right) available.X -= dock.GripSize.X;
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            try
            {
                if (ImGui.BeginChild(contentId, Vector2.Max(Vector2.One, available), false))
                {
                    if (Preview) ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1);
                    ImGui.BeginDisabled(Preview);
                    draw(rows);
                    ImGui.EndDisabled();
                    if (Preview) ImGui.PopStyleVar();
                }
                ImGui.EndChild();
            }
            finally { ImGui.PopStyleColor(); }
        }
        finally { ImGui.PopStyleVar(); }
    }
}
