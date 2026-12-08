using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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

    public static TitleBarButton Discord(Action join)
    {
        var button = Button(FontAwesomeIcon.Comments, "Join the season Discord", 1, join);
        button.IconColor = new(.66f, .70f, 1, 1);
        return button;
    }

    private static TitleBarButton Button(FontAwesomeIcon icon, string label, int priority, Action open) => new()
    {
        Icon = icon,
        Priority = priority,
        Click = button => { if (button == ImGuiMouseButton.Left) open(); },
        ShowTooltip = () => ImGui.SetTooltip(label)
    };
}
