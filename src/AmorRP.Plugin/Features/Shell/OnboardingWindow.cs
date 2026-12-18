using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace AmorRP.Plugin.Features.Shell;

internal sealed class OnboardingWindow(Action draw, Func<bool> allowed) : Window("Onboarding preview###AmorRPOnboarding")
{
    public override bool DrawConditions() => allowed();

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        var scale = ImGuiHelpers.GlobalScale;
        var offset = 20 * scale;
        ImGui.SetNextWindowSize(Vector2.Min(new Vector2(440, 245) * scale, viewport.WorkSize * .85f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(viewport.WorkPos + new Vector2(viewport.WorkSize.X - offset, offset),
            ImGuiCond.FirstUseEver, new Vector2(1, 0));
    }

    public override void Draw() => draw();
}
