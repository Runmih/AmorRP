using System.Numerics;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace AmorRP.Plugin.Features.Shell;

public sealed class LauncherWindow : Window
{
    private readonly Action toggleWriting, toggleTrade, toggleInterfaces;
    private readonly Action<WorkspaceKind> toggleWorkspace;
    private readonly Func<WorkspaceKind, bool> workspaceVisible;
    private readonly Func<(int Incoming, bool Outgoing)> tradeRequests;
    private readonly Func<int> announcements;
    private readonly Func<bool> canDraw, interfacesVisible, canManageCommunity, writingVisible, tradeVisible, sessionInvites;

    private readonly Func<Configuration> currentConfiguration;
    private Configuration configuration => currentConfiguration();
    private readonly Action save;
    private LauncherDock dock;
    private readonly PanelHandle handle = new();
    private readonly Action openSettings, openLog;
    private bool expanded, showAdmin, showTrade;
    private int incomingTrades;
    private float buttonSize;
    private LauncherEdge drawnEdge;
    internal bool Preview { get; set; }
    internal bool PointToHome { get; set; }

    public LauncherWindow(Func<Configuration> configuration, Action save, Action openSettings, Action openLog, Action toggleWriting, Action toggleTrade, Action<WorkspaceKind> toggleWorkspace,
        Func<bool> writingVisible, Func<bool> tradeVisible, Func<WorkspaceKind, bool> workspaceVisible,
        Func<(int Incoming, bool Outgoing)> tradeRequests, Func<int> announcements, Func<bool> canDraw, Func<bool> interfacesVisible,
        Action toggleInterfaces, Func<bool> canManageCommunity, Func<bool> sessionInvites)
        : base("Amor RP launcher###AmorRPLauncher", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNavFocus)
    {
        currentConfiguration = configuration;
        this.save = save;
        this.openSettings = openSettings;
        this.openLog = openLog;
        this.toggleWriting = toggleWriting; this.toggleTrade = toggleTrade; this.tradeRequests = tradeRequests;
        this.canDraw = canDraw; this.toggleWorkspace = toggleWorkspace; this.announcements = announcements;
        this.writingVisible = writingVisible; this.tradeVisible = tradeVisible; this.workspaceVisible = workspaceVisible;
        this.canManageCommunity = canManageCommunity;
        this.sessionInvites = sessionInvites;
        this.interfacesVisible = interfacesVisible; this.toggleInterfaces = toggleInterfaces;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
    }

    public override bool DrawConditions() => canDraw();

    public override void PreDraw()
    {
        drawnEdge = configuration.QuickBarEdge;
        showAdmin = canManageCommunity();
        var requests = tradeRequests();
        incomingTrades = requests.Incoming;
        showTrade = incomingTrades > 0 || requests.Outgoing;
        expanded = handle.IsExpanded(configuration.QuickBarDocked, drawnEdge, configuration.QuickBarAutoHide) || Preview;
        buttonSize = ImGui.GetFrameHeight() * 1.4f * LauncherDock.ClampPercent(configuration.QuickBarSize, 60, 160, 100) / 100;
        var position = configuration.QuickBarDocked ? new Vector2(configuration.QuickBarPosition, 0)
            : new Vector2(configuration.QuickBarFloatX, configuration.QuickBarFloatY);
        dock = Place(new(configuration.QuickBarDocked, drawnEdge, position), expanded);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.SetNextWindowPos(dock.Position, ImGuiCond.Always);
        ImGui.SetNextWindowSize(dock.Size, ImGuiCond.Always);
    }

    public override void PostDraw() => ImGui.PopStyleVar(2);

    private LauncherDock Place(PanelPlacement placement, bool show)
    {
        var viewport = ImGui.GetMainViewport();
        return LauncherDock.Place(placement.Edge, viewport.WorkPos, viewport.WorkSize, placement.Position.X,
            buttonSize, ImGuiHelpers.GlobalScale, 6 + (showAdmin ? 1 : 0) + (showTrade ? 1 : 0), show,
            placement.Docked, placement.Position);
    }

    public override void Draw()
    {
        var opacity = LauncherDock.ClampPercent(configuration.QuickBarOpacity, 25, 100, 100) / 100;
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * opacity);
        try
        {
            var announcementCount = announcements();
            if (expanded)
            {
                if (ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByPopup)) handle.HoldOpen();
                ImGui.GetWindowDrawList().AddRectFilled(dock.Position, dock.Position + dock.Size,
                    ImGui.GetColorU32(ImGuiCol.WindowBg), ImGui.GetStyle().WindowRounding);
            }
            DrawHandle(incomingTrades, announcementCount);
            if (expanded) DrawButtons(announcementCount > 0);
            else NotificationBadge.DrawOnHandle(dock, LauncherDock.IsHorizontal(drawnEdge),
                incomingTrades > 0, announcementCount > 0);
        }
        finally { ImGui.PopStyleVar(); }
    }

    private void DrawHandle(int tradeCount, int announcementCount)
    {
        var status = (tradeCount > 0, announcementCount > 0) switch
        {
            (true, true) => $"Red · Trade requests ({tradeCount})\nBlue · Unread announcements ({announcementCount})",
            (true, false) => $"Red · Trade requests ({tradeCount})",
            (false, true) => $"Blue · Unread announcements ({announcementCount})",
            _ => null
        };
        handle.Draw(dock, placement => Place(placement, true), next =>
        {
            configuration.QuickBarDocked = next.Docked;
            configuration.QuickBarEdge = next.Edge;
            if (next.Docked) configuration.QuickBarPosition = next.Position.X;
            else
            {
                configuration.QuickBarFloatX = next.Position.X;
                configuration.QuickBarFloatY = next.Position.Y;
            }
        }, save, Preview ? null : openSettings, Preview ? null : openLog, status);
    }

    public override void OnClose() => handle.Closed();

    private void DrawButtons(bool hasAnnouncements)
    {
        ImGui.SetCursorScreenPos(dock.Position + dock.ButtonsPosition);
        var size = new Vector2(dock.ButtonSize);
        void Next()
        {
            var end = ImGui.GetItemRectMax();
            var start = dock.Position + dock.ButtonsPosition;
            ImGui.SetCursorScreenPos(LauncherDock.IsHorizontal(drawnEdge)
                ? new(end.X + dock.Gap, start.Y)
                : new(start.X, end.Y + dock.Gap));
        }
        if (Preview) ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1);
        ImGui.BeginDisabled(Preview && !PointToHome);
        DrawWorkspaceButton("LauncherCommunity", FontAwesomeIcon.Home, size, WorkspaceKind.Season, hasAnnouncements);
        ImGui.EndDisabled();
        if (PointToHome) DrawHomePointer(ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        ImGui.BeginDisabled(Preview);
        Next();
        DrawWorkspaceButton("LauncherCrafting", FontAwesomeIcon.Hammer, size, WorkspaceKind.Crafting);
        Next();
        if (ToggleButton("LauncherWriting", FontAwesomeIcon.BookOpen, size, writingVisible(), "Writing log")) toggleWriting();
        Next();
        DrawWorkspaceButton("LauncherGroupManagement", FontAwesomeIcon.Flag, size, WorkspaceKind.Groups);
        Next();
        DrawWorkspaceButton("LauncherSession", FontAwesomeIcon.DiceD20, size, WorkspaceKind.Session, sessionInvites());
        if (showTrade)
        {
            Next();
            if (ToggleButton("LauncherTrade", FontAwesomeIcon.BalanceScale, size, tradeVisible(), "trade requests", incomingTrades > 0)) toggleTrade();
        }
        if (showAdmin)
        {
            Next();
            DrawWorkspaceButton("LauncherCommunityManagement", FontAwesomeIcon.Key, size, WorkspaceKind.CommunityManagement);
        }
        Next();
        if (ToggleButton("##LauncherInterfaces", FontAwesomeIcon.PowerOff, size, interfacesVisible(), "HUD panels", power: true)) toggleInterfaces();
        ImGui.EndDisabled();
        if (Preview) ImGui.PopStyleVar();
    }

    private static void DrawHomePointer(Vector2 buttonMin, Vector2 buttonMax)
    {
        const string label = "Click Home";
        var viewport = ImGui.GetMainViewport();
        var scale = ImGuiHelpers.GlobalScale;
        var bubbleSize = ImGui.CalcTextSize(label) + new Vector2(20, 10) * scale;
        var gap = 20 * scale;
        var x = (buttonMin.X + buttonMax.X) / 2;
        var above = buttonMin.Y - gap - bubbleSize.Y >= viewport.WorkPos.Y;
        var y = above ? buttonMin.Y - gap - bubbleSize.Y : buttonMax.Y + gap;
        var left = Math.Clamp(x - bubbleSize.X / 2, viewport.WorkPos.X,
            viewport.WorkPos.X + Math.Max(0, viewport.WorkSize.X - bubbleSize.X));
        var bubble = new Vector2(left, y);
        var tip = new Vector2(x, above ? buttonMin.Y - 3 * scale : buttonMax.Y + 3 * scale);
        var tailY = above ? bubble.Y + bubbleSize.Y : bubble.Y;
        var tailX = Math.Clamp(x, left + 8 * scale, left + bubbleSize.X - 8 * scale);
        var draw = ImGui.GetForegroundDrawList(viewport);
        var accent = ImGui.ColorConvertFloat4ToU32(PluginTheme.Accent);
        draw.AddRect(buttonMin - new Vector2(2 * scale), buttonMax + new Vector2(2 * scale), accent, 5 * scale, ImDrawFlags.None, 2 * scale);
        draw.AddRectFilled(bubble, bubble + bubbleSize, accent, 5 * scale);
        draw.AddTriangleFilled(new(tailX - 7 * scale, tailY), new(tailX + 7 * scale, tailY), tip, accent);
        draw.AddText(bubble + new Vector2(10, 5) * scale,
            ImGui.ColorConvertFloat4ToU32(new Vector4(.15f, .12f, .08f, 1)), label);
    }

    private void DrawWorkspaceButton(string id, FontAwesomeIcon icon, Vector2 size, WorkspaceKind kind, bool badge = false)
    {
        if (ToggleButton(id, icon, size, workspaceVisible(kind), WorkspaceWindow.Title(kind), badge, announcement: kind == WorkspaceKind.Season)) toggleWorkspace(kind);
    }

    private static bool ToggleButton(string id, FontAwesomeIcon icon, Vector2 size, bool active, string label, bool badge = false, bool power = false, bool announcement = false)
    {
        if (active) ImGui.PushStyleColor(ImGuiCol.Button, PluginTheme.SelectedButton);
        bool clicked;
        ImGui.PushFont(UiBuilder.IconFont);
        try { clicked = ImGui.Button(icon.ToIconString() + "###" + id, size); }
        finally
        {
            ImGui.PopFont();
            if (active) ImGui.PopStyleColor();
        }
        if (badge) NotificationBadge.Draw(announcement);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            var action = power ? (active ? "Turn off " : "Turn on ") : (active ? "Close " : "Open ");
            ImGui.SetTooltip(action + label);
        }
        return clicked;
    }
}
