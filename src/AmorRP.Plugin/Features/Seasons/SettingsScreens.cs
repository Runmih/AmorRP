using AmorRP.Plugin.Features.Shell;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private string? connectedServerVersion;
    private bool requestedAccountSettings;
    internal Action? CheckForPluginUpdates { get; set; }
    private static string PluginVersion => typeof(SeasonsPanel).Assembly.GetName().Version?.ToString() ?? "Unknown";

    private void DrawSettingsWindow(bool busy, string localName, string localWorld, uint worldId)
    {
        ImGui.TextColored(InventoryGold, "SETTINGS");
        ImGui.BeginChild("SettingsContent", System.Numerics.Vector2.Zero, false);
        if (ImGui.BeginTabBar("PluginSettingsTabs", ImGuiTabBarFlags.FittingPolicyScroll))
        {
            if (ImGui.BeginTabItem("Interface")) { DrawInterfaceSettings(); ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("Account", requestedAccountSettings ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
            {
                requestedAccountSettings = false;
                ImGui.Spacing();
                DrawLogin(busy, localName, localWorld, worldId);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("About")) { DrawAboutSettings(); ImGui.EndTabItem(); }
            ImGui.EndTabBar();
        }
        ImGui.EndChild(); DrawSharedDialogsOnce();
    }

    private static readonly string[] NavigationEdges = ["Top", "Bottom", "Left", "Right"];

    private void PercentSlider(string name, float value, float minimum, float maximum, float fallback, Action<float> update)
    {
        value = LauncherDock.ClampPercent(value, minimum, maximum, fallback);
        if (ImGui.SliderFloat(name, ref value, minimum, maximum, "%.0f%%")) update(value);
        if (ImGui.IsItemDeactivatedAfterEdit()) SaveInterfaceSettings();
    }

    private void DrawInterfaceSettings()
    {
        if (CanStartOnboarding && ImGui.Button("Start onboarding")) StartOnboarding();
        if (ImGui.CollapsingHeader("Quick bar")) DrawQuickBarSettings();

        if (ImGui.CollapsingHeader("Main window")) DrawNavigationSettings();
        if (ImGui.CollapsingHeader("HUD panels###Automatic HUDs")) DrawAutomaticHudSettings();

        if (ImGui.CollapsingHeader("Favorite Events")) DrawFavoriteEventsSettings();
        if (ImGui.CollapsingHeader("Coins"))
            DrawHudSettings("CoinHud", "Show coins", "Hide when the balance is unavailable", InterfaceSettings.CoinHud, SetCoinHudVisible);
        if (ImGui.CollapsingHeader("Health"))
            DrawHudSettings("HealthHud", "Show health", "Hide when health is unavailable", InterfaceSettings.HealthHud, SetHealthHudVisible, "Size");
        if (ImGui.CollapsingHeader("Potions"))
            DrawHudSettings("PotionHud", "Show potions", "Hide when no potions are equipped", InterfaceSettings.PotionHud, SetPotionHudVisible, "Icon size");
        if (ImGui.CollapsingHeader("Actions"))
        {
            DrawHudSettings("ActionsHud", "Show Actions", null, InterfaceSettings.ActionsHud, SetActionsHudVisible);
            DrawActionsGridSettings();
        }
    }

    private void DrawNavigationSettings()
    {
        var navigation = (int)InterfaceSettings.HubNavigationEdge;
        if (ImGui.Combo("Navigation position", ref navigation, NavigationEdges, NavigationEdges.Length))
        {
            InterfaceSettings.HubNavigationEdge = (LauncherEdge)navigation;
            SaveInterfaceSettings();
        }
    }

    private void DrawAutomaticHudSettings()
    {
        var attached = InterfaceSettings.ShowAttachedInterfaces;
        if (ImGui.Checkbox("Show HUD panels###Enable automatic HUDs", ref attached))
        { InterfaceSettings.ShowAttachedInterfaces = attached; SaveInterfaceSettings(); }
        Wrapped("The quick bar’s Power button also shows or hides Health, Coins, Potions, Favorite Events, and Actions.");
    }

    private void DrawQuickBarSettings(bool onboarding = false)
    {
        ImGui.PushID("QuickBar");
        var show = InterfaceSettings.ShowLauncher;
        if (!onboarding && ImGui.Checkbox("Show quick bar", ref show))
        { InterfaceSettings.ShowLauncher = show; SaveInterfaceSettings(); SetLauncherVisible?.Invoke(show); }
        PercentSlider("Size", InterfaceSettings.QuickBarSize, 60, 160, 100, x => InterfaceSettings.QuickBarSize = x);
        PercentSlider("Opacity", InterfaceSettings.QuickBarOpacity, 25, 100, 100, x => InterfaceSettings.QuickBarOpacity = x);
        ImGui.PopID();
    }

    private void DrawFavoriteEventsSettings(bool onboarding = false)
    {
        ImGui.PushID("FavoriteEvents");
        var events = InterfaceSettings.ShowFavoriteEvents;
        if (!onboarding && ImGui.Checkbox("Show Favorite Events", ref events))
        { InterfaceSettings.ShowFavoriteEvents = events; SaveInterfaceSettings(); SetFavoriteEventsVisible?.Invoke(events); }
        var header = InterfaceSettings.FavoriteEventsShowHeader;
        if (ImGui.Checkbox("Show header", ref header)) { InterfaceSettings.FavoriteEventsShowHeader = header; SaveInterfaceSettings(); }
        var hideEmpty = InterfaceSettings.FavoriteEventsHideWhenEmpty;
        if (ImGui.Checkbox("Hide when there are no events", ref hideEmpty)) { InterfaceSettings.FavoriteEventsHideWhenEmpty = hideEmpty; SaveInterfaceSettings(); }
        PercentSlider("Width", InterfaceSettings.FavoriteEventsSize, 60, 160, 100, x => InterfaceSettings.FavoriteEventsSize = x);
        PercentSlider("Opacity", InterfaceSettings.FavoriteEventsOpacity, 25, 100, 100, x => InterfaceSettings.FavoriteEventsOpacity = x);
        PercentSlider("Background opacity", InterfaceSettings.FavoriteEventsBackgroundOpacity, 0, 100, 100, x => InterfaceSettings.FavoriteEventsBackgroundOpacity = x);
        ImGui.PopID();
    }

    private void DrawHudSettings(string id, string? visibleLabel, string? emptyLabel, CoinHudSettings panel,
        Action<bool>? setVisible = null, string sizeLabel = "Width")
    {
        ImGui.PushID(id);
        var show = panel.Visible;
        if (visibleLabel != null && ImGui.Checkbox(visibleLabel, ref show))
        { panel.Visible = show; SaveInterfaceSettings(); setVisible?.Invoke(show); }
        var header = panel.ShowHeader;
        if (ImGui.Checkbox("Show header", ref header)) { panel.ShowHeader = header; SaveInterfaceSettings(); }
        var hideEmpty = panel.HideWhenEmpty;
        if (emptyLabel != null && ImGui.Checkbox(emptyLabel, ref hideEmpty))
        { panel.HideWhenEmpty = hideEmpty; SaveInterfaceSettings(); }
        PercentSlider(sizeLabel + "###Width", panel.Width, 60, 160, 100, x => panel.Width = x);
        PercentSlider("Opacity", panel.Opacity, 25, 100, 100, x => panel.Opacity = x);
        PercentSlider("Background opacity", panel.BackgroundOpacity, 0, 100, 100, x => panel.BackgroundOpacity = x);
        ImGui.PopID();
    }

    private void DrawAboutSettings()
    {
        ImGui.Spacing();
        ImGui.TextUnformatted("Amor RP " + PluginVersion);
        ImGui.TextUnformatted("Server version (last connected): " + (connectedServerVersion ?? "Not connected"));
        if (connectedServerVersion != null && session != null)
            ImGui.TextDisabled("Seasons");
        ImGui.Spacing();
        Wrapped("Settings: /amorrp settings · Activity Log: /amorrp log");
        Wrapped("Windows: /amorrp season (Home), /amorrp crafting, /amorrp actions, /amorrp writing, /amorrp groups, /amorrp manage and /amorrp trade");
        ImGui.Spacing();
        if (ImGui.Button("Copy version info"))
            ImGui.SetClipboardText($"Amor RP plugin: {PluginVersion}\nServer (last connected): {connectedServerVersion ?? "Not connected"}");
        if (CheckForPluginUpdates is { } checkForUpdates)
        {
            ImGui.SameLine();
            if (ImGui.Button("Check for updates")) checkForUpdates();
        }
    }
}
