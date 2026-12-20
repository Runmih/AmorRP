using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;

namespace AmorRP.Plugin.Features.Shell;

internal static class MenuWindowButtons
{
    // Dalamud sorts by subtracting priorities and gives its options button int.MinValue.
    // Negative priorities keep that comparison in range and the options button left of ours.
    public static TitleBarButton? Add(Window window, Action openSettings, Action openLog, Action refresh, bool isLog = false)
    {
        window.TitleBarButtons.Add(Button(FontAwesomeIcon.Cog, "Settings", -4, openSettings));
        window.TitleBarButtons.Add(Button(FontAwesomeIcon.SyncAlt, "Refresh", -2, refresh));
        if (isLog) return null;
        var log = Button(FontAwesomeIcon.History, "Activity Log", -1, openLog);
        window.TitleBarButtons.Add(log);
        return log;
    }

    public static TitleBarButton Discord(Action join, Func<string> tooltip)
    {
        var button = Button(FontAwesomeIcon.Gamepad, "Join Discord", -3, join);
        button.ShowTooltip = () => ImGui.SetTooltip(tooltip());
        return button;
    }

    public static unsafe void DrawDiscordIcon(IEnumerable<Window> windows, TitleBarButton button, IDalamudTextureWrap icon, Vector4 tint)
    {
        // Dalamud owns the button and its hit box. Its title bar accepts glyphs only, so
        // draw the Discord texture over that same slot in each window's draw list.
        var style = ImGui.GetStyle();
        var frame = ImGui.GetFrameCount();
        foreach (var menu in windows)
        {
            if (!menu.IsOpen || menu.IsClickthrough || !menu.TitleBarButtons.Contains(button)) continue;
            var window = ImGuiP.FindWindowByName(menu.WindowName);
            if (window.IsNull || window.LastFrameActive != frame || window.Flags.HasFlag(ImGuiWindowFlags.NoTitleBar)) continue;
            var title = window.TitleBarRect();
            var buttonSize = title.Max.Y - title.Min.Y - 2 * style.FramePadding.Y;
            if (buttonSize <= 0) continue;
            var nativeButtons = menu.ShowCloseButton ? 1 : 0;
            if (!window.Flags.HasFlag(ImGuiWindowFlags.NoCollapse) && style.WindowMenuButtonPosition == ImGuiDir.Right)
                nativeButtons++;
            var ahead = menu.TitleBarButtons.Count(other => other.Priority > button.Priority);
            var padding = (nativeButtons + ahead) * (buttonSize + style.ItemInnerSpacing.X);
            if (nativeButtons == 0) padding += style.FramePadding.X;
            var slotMin = new Vector2(title.Max.X - padding - buttonSize, title.Min.Y + style.FramePadding.Y);
            var slotMax = slotMin + new Vector2(buttonSize);
            var inset = new Vector2(buttonSize * .08f);
            var draw = window.DrawList;
            draw.PushClipRect(Vector2.Max(title.Min, slotMin), Vector2.Min(title.Max, slotMax), false);
            draw.AddImage(icon.Handle, slotMin + inset, slotMax - inset, Vector2.Zero, Vector2.One, ImGui.GetColorU32(tint));
            draw.PopClipRect();
        }
    }

    private static TitleBarButton Button(FontAwesomeIcon icon, string label, int priority, Action open) => new()
    {
        Icon = icon,
        Priority = priority,
        Click = button => { if (button == ImGuiMouseButton.Left) open(); },
        ShowTooltip = () => ImGui.SetTooltip(label)
    };
}
