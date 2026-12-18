using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace AmorRP.Plugin.Features.Shell;

internal sealed class SessionListWindow(Action draw, Func<bool> visible) : Window("Sessions###AmorRPSessionList", ImGuiWindowFlags.NoSavedSettings)
{
    private Vector2 position, size;
    public override bool DrawConditions() => visible();
    public override void Draw() => draw();

    public void ToggleNextTo(Vector2 parentPosition, Vector2 parentSize)
    {
        IsOpen = !IsOpen;
        if (!IsOpen) return;
        var viewport = ImGui.GetMainViewport();
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 8 * scale;
        size = Vector2.Min(new Vector2(320, 405) * scale, viewport.WorkSize);
        var right = parentPosition.X + parentSize.X + gap;
        var left = parentPosition.X - size.X - gap;
        var x = right + size.X <= viewport.WorkPos.X + viewport.WorkSize.X ? right : left;
        var available = Vector2.Max(Vector2.Zero, viewport.WorkSize - size);
        position = viewport.WorkPos + Vector2.Clamp(new Vector2(x, parentPosition.Y) - viewport.WorkPos, Vector2.Zero, available);
        BringToFront();
    }

    public override void PreDraw()
    {
        ImGui.SetNextWindowSize(size, ImGuiCond.Appearing);
        ImGui.SetNextWindowPos(position, ImGuiCond.Appearing);
    }
}
