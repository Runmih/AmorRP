using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;

namespace AmorRP.Plugin.Features.Shell;

internal static class MenuWindowButtons
{
    public static TitleBarButton? Add(Window window, Action openSettings, Action openLog, Action refresh, bool isLog = false)
    {
        window.TitleBarButtons.Add(Button(FontAwesomeIcon.Cog, "Settings", 0, openSettings));
        window.TitleBarButtons.Add(Button(FontAwesomeIcon.SyncAlt, "Refresh", 2, refresh));
        if (isLog) return null;
        var log = Button(FontAwesomeIcon.History, "Activity Log", 3, openLog);
        window.TitleBarButtons.Add(log);
        return log;
    }

    public static TitleBarButton Discord(Action join) => Button(FontAwesomeIcon.Gamepad, "Join Discord", 1, join);

    public static unsafe void DrawDiscordIcon(IEnumerable<Window> windows, TitleBarButton button, IDalamudTextureWrap icon)
    {
        // Dalamud owns the button and its hit box. Its title bar accepts glyphs only, so
        // draw the Discord texture over that same slot in each window's draw list.
        var style = ImGui.GetStyle();
        var frame = ImGui.GetFrameCount();
        foreach (var menu in windows)
        {
            if (!menu.IsOpen || menu.IsClickthrough) continue;
            var window = ImGuiP.FindWindowByName(menu.WindowName);
            if (window.IsNull || window.LastFrameActive != frame || window.Flags.HasFlag(ImGuiWindowFlags.NoTitleBar)) continue;
            var title = window.TitleBarRect();
            var buttonSize = title.Max.Y - title.Min.Y - 2 * style.FramePadding.Y;
            if (buttonSize <= 0) continue;
            var nativeButtons = window.HasCloseButton ? 1 : 0;
            if (!window.Flags.HasFlag(ImGuiWindowFlags.NoCollapse) && style.WindowMenuButtonPosition == ImGuiDir.Right)
                nativeButtons++;
            var ahead = menu.TitleBarButtons.Count(other => other.Priority > button.Priority);
            var padding = (nativeButtons + ahead) * (buttonSize + style.ItemInnerSpacing.X);
            if (nativeButtons == 0) padding += style.FramePadding.X;
            var center = new Vector2(title.Max.X - padding - buttonSize / 2, (title.Min.Y + title.Max.Y) / 2);
            var halfIcon = new Vector2(buttonSize * .48f);
            var draw = window.DrawList;
            draw.PushClipRect(title.Min, title.Max, false);
            draw.AddImage(icon.Handle, center - halfIcon, center + halfIcon, Vector2.Zero, Vector2.One, ImGui.GetColorU32(ImGuiCol.Text));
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
