using System.Numerics;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace AmorRP.Plugin.Features.Shell;

internal sealed class HubWindow : Window
{
    private static readonly (WorkspaceKind Page, FontAwesomeIcon Icon)[] Tabs =
    [
        (WorkspaceKind.Season, FontAwesomeIcon.Home),
        (WorkspaceKind.Shop, FontAwesomeIcon.ShoppingBag),
        (WorkspaceKind.Crafting, FontAwesomeIcon.Hammer),
        (WorkspaceKind.RecipeCreation, FontAwesomeIcon.Scroll),
        (WorkspaceKind.Writing, FontAwesomeIcon.BookOpen)
    ];

    private readonly Func<Configuration> configuration;
    private readonly Action<WorkspaceKind> draw;
    private readonly Action<float> drawCraftingPoints;
    private readonly Action<float> drawWorldHeader;
    private readonly Func<bool> loaded, canCreateRecipes;
    public Action? OpenCreator { get; init; }

    public HubWindow(Func<Configuration> configuration, Action<WorkspaceKind> draw, Action<float> drawCraftingPoints, Action<float> drawWorldHeader, Func<bool> loaded, Func<bool> canCreateRecipes)
        : base("Amor RP - Main###AmorRPSeasonWorkspace", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.configuration = configuration;
        this.draw = draw;
        this.drawCraftingPoints = drawCraftingPoints;
        this.drawWorldHeader = drawWorldHeader;
        this.loaded = loaded;
        this.canCreateRecipes = canCreateRecipes;
        Size = new(1040, 760);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new(660, 480), MaximumSize = new(float.MaxValue) };
    }

    public WorkspaceKind Page { get; private set; } = WorkspaceKind.Season;
    public static bool Contains(WorkspaceKind page) => Tabs.Any(tab => tab.Page == page);
    public override bool DrawConditions() => loaded();

    public void Show(WorkspaceKind page)
    {
        Page = page;
        IsOpen = true;
        BringToFront();
    }

    public void TogglePage(WorkspaceKind page)
    {
        if (IsOpen && Page == page) IsOpen = false;
        else Show(page);
    }

    public override void Draw()
    {
        var showRecipeCreation = canCreateRecipes();
        if (!showRecipeCreation && Page == WorkspaceKind.RecipeCreation) Page = WorkspaceKind.Crafting;
        var edge = configuration().HubNavigationEdge;
        var horizontal = LauncherDock.IsHorizontal(edge);
        var button = ImGui.GetFrameHeight() * 1.4f;
        var spacing = ImGui.GetStyle().ItemSpacing;
        var navSize = horizontal ? new Vector2(0, button) : new Vector2(button, 0);
        var contentSize = horizontal ? new Vector2(0, -button - spacing.Y) : new Vector2(-button - spacing.X, 0);

        if (edge is LauncherEdge.Bottom or LauncherEdge.Right)
        {
            DrawContent(contentSize, horizontal ? 0 : button);
            if (!horizontal) ImGui.SameLine();
            DrawTabs(navSize, button, horizontal, showRecipeCreation);
        }
        else
        {
            DrawTabs(navSize, button, horizontal, showRecipeCreation);
            if (!horizontal) ImGui.SameLine();
            DrawContent(Vector2.Zero, horizontal ? 0 : button);
        }
    }

    private void DrawContent(Vector2 size, float verticalNavHeight)
    {
        if (ImGui.BeginChild("HubContent", size, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (Page == WorkspaceKind.Crafting && verticalNavHeight > 0) drawCraftingPoints(verticalNavHeight);
            draw(Page);
        }
        ImGui.EndChild();
    }

    private void DrawTabs(Vector2 size, float button, bool horizontal, bool showRecipeCreation)
    {
        if (ImGui.BeginChild("HubNavigation", size, false, ImGuiWindowFlags.NoScrollbar))
        {
            for (var i = 0; i < Tabs.Length; i++)
            {
                var (page, icon) = Tabs[i];
                if (page == WorkspaceKind.RecipeCreation && !showRecipeCreation) continue;
                if (i > 0 && horizontal) ImGui.SameLine();
                var selected = page == Page;
                if (selected) ImGui.PushStyleColor(ImGuiCol.Button, PluginTheme.SelectedButton);
                ImGui.PushFont(UiBuilder.IconFont);
                if (ImGui.Button(icon.ToIconString() + $"###Hub{page}", new Vector2(button)))
                {
                    if (page == WorkspaceKind.RecipeCreation) OpenCreator?.Invoke();
                    else Page = page;
                }
                ImGui.PopFont();
                if (selected) ImGui.PopStyleColor();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(WorkspaceWindow.Title(page));
            }
            if (horizontal && Page == WorkspaceKind.Season) drawWorldHeader(button);
            if (horizontal && Page == WorkspaceKind.Crafting)
            {
                ImGui.SameLine(0, ImGui.GetStyle().ItemSpacing.X * 2);
                drawCraftingPoints(button);
            }
        }
        ImGui.EndChild();
    }
}
