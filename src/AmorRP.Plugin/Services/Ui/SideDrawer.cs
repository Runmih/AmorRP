using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Services.Ui;

internal sealed class SideDrawer
{
    private PanelSlide slide;
    public bool Open { get => slide.Open; set => slide.Open = value; }
    public void Reset() => slide = default;

    public void Draw(string id, Action drawBody, Action drawDrawer)
    {
        var start = ImGui.GetCursorScreenPos();
        var available = ImGui.GetContentRegionAvail();
        var font = ImGui.GetFontSize();
        var height = Math.Max(ImGui.GetFrameHeight() * 5, available.Y);
        var width = Math.Min(font * 13, available.X * .45f);
        var reveal = width * slide.Advance(.20f);
        var beside = available.X - width >= font * 42;
        var bodyWidth = Math.Max(1, available.X - (beside ? reveal : 0));
        ImGui.PushID(id);
        if (ImGui.BeginChild("DrawerBody", new(bodyWidth, height))) drawBody();
        ImGui.EndChild();
        if (reveal >= 1)
        {
            var drawerHeight = Math.Min(height, ImGui.GetFrameHeightWithSpacing() * 19);
            if (beside)
            {
                ImGui.SameLine(0, 0);
                if (UiPanels.BeginSurface("DrawerPanel", new(reveal, drawerHeight), UiPanels.NoScroll))
                    DrawContents(width, Open, drawDrawer);
                UiPanels.EndSurface();
            }
            else
            {
                var position = start + new Vector2(bodyWidth - reveal, 0);
                DrawFloating(id + "Overlay", position, new(reveal, drawerHeight), width, Open, drawDrawer);
            }
        }
        ImGui.PopID();
    }

    public static unsafe void DrawFloating(string id, Vector2 position, Vector2 size, float contentWidth, bool interactive, Action draw)
    {
        var viewport = ImGui.GetMainViewport();
        size = Vector2.Min(viewport.WorkSize, Vector2.Max(size, Vector2.One));
        var end = viewport.WorkPos + viewport.WorkSize;
        position = Vector2.Clamp(position, viewport.WorkPos, end - size);
        var ownerFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        ImGui.SetNextWindowPos(position, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(ImGui.GetFontSize() * .65f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, PluginTheme.PanelBackground);
        ImGui.PushStyleColor(ImGuiCol.Border, PluginTheme.PanelBorder);
        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | UiPanels.NoScroll;
        if (!interactive) flags |= ImGuiWindowFlags.NoInputs;
        if (ImGui.Begin("###" + id, flags))
        {
            if (ownerFocused) ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            DrawContents(contentWidth, interactive, draw);
        }
        ImGui.End();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
    }

    private static void DrawContents(float width, bool interactive, Action draw)
    {
        ImGui.BeginDisabled(!interactive);
        var innerWidth = Math.Max(1, width - ImGui.GetStyle().WindowPadding.X * 2);
        if (ImGui.BeginChild("DrawerContents", new(innerWidth, 0))) draw();
        ImGui.EndChild();
        ImGui.EndDisabled();
    }
}
