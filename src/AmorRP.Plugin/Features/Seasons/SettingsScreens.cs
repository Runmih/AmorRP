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
        if (ImGui.IsItemDeactivatedAfterEdit()) save();
    }

    private void DrawInterfaceSettings()
    {
        if (ImGui.CollapsingHeader("Quick bar")) DrawQuickBarSettings();

        if (ImGui.CollapsingHeader("Main window")) DrawNavigationSettings();
        if (ImGui.CollapsingHeader("Automatic HUDs")) DrawAutomaticHudSettings();

        if (ImGui.CollapsingHeader("Favorite Events")) DrawFavoriteEventsSettings();
        if (ImGui.CollapsingHeader("Coins"))
            DrawHudSettings("CoinHud", "Show coins", "Hide when the balance is unavailable", configuration.CoinHud, SetCoinHudVisible);
        if (ImGui.CollapsingHeader("Health"))
            DrawHudSettings("HealthHud", "Show health", "Hide when health is unavailable", configuration.HealthHud, SetHealthHudVisible);
        if (ImGui.CollapsingHeader("Potions"))
            DrawHudSettings("PotionHud", "Show potions", "Hide when no potions are equipped", configuration.PotionHud, SetPotionHudVisible);
        if (ImGui.CollapsingHeader("Actions"))
        {
            DrawHudSettings("ActionsHud", "Show Actions", "Hide when combat is unavailable", configuration.ActionsHud, SetActionsHudVisible);
            DrawActionsGridSettings();
        }
    }

    private void DrawNavigationSettings()
    {
        var navigation = (int)configuration.HubNavigationEdge;
        if (ImGui.Combo("Navigation position", ref navigation, NavigationEdges, NavigationEdges.Length))
        {
            configuration.HubNavigationEdge = (LauncherEdge)navigation;
            save();
        }
    }

    private void DrawAutomaticHudSettings()
    {
        var attached = configuration.ShowAttachedInterfaces;
        if (ImGui.Checkbox("Enable automatic HUDs", ref attached))
        { configuration.ShowAttachedInterfaces = attached; save(); }
        Wrapped("The quick bar’s Power button also controls automatic HUDs.");
    }

    private void DrawQuickBarSettings(bool onboarding = false)
    {
        ImGui.PushID("QuickBar");
        var show = configuration.ShowLauncher;
        if (ImGui.Checkbox(onboarding ? "Keep the quick bar after setup###Show quick bar" : "Show quick bar", ref show))
        { configuration.ShowLauncher = show; save(); SetLauncherVisible?.Invoke(show); }
        PercentSlider("Size", configuration.QuickBarSize, 60, 160, 100, x => configuration.QuickBarSize = x);
        PercentSlider("Opacity", configuration.QuickBarOpacity, 25, 100, 100, x => configuration.QuickBarOpacity = x);
        ImGui.PopID();
    }

    private void DrawFavoriteEventsSettings(bool onboarding = false)
    {
        ImGui.PushID("FavoriteEvents");
        var events = configuration.ShowFavoriteEvents;
        if (ImGui.Checkbox(onboarding ? "Keep Favorite Events after setup###Show Favorite Events" : "Show Favorite Events", ref events))
        { configuration.ShowFavoriteEvents = events; save(); SetFavoriteEventsVisible?.Invoke(events); }
        var header = configuration.FavoriteEventsShowHeader;
        if (ImGui.Checkbox("Show header", ref header)) { configuration.FavoriteEventsShowHeader = header; save(); }
        var hideEmpty = configuration.FavoriteEventsHideWhenEmpty;
        if (ImGui.Checkbox("Hide when there are no events", ref hideEmpty)) { configuration.FavoriteEventsHideWhenEmpty = hideEmpty; save(); }
        PercentSlider("Width", configuration.FavoriteEventsSize, 60, 160, 100, x => configuration.FavoriteEventsSize = x);
        PercentSlider("Opacity", configuration.FavoriteEventsOpacity, 25, 100, 100, x => configuration.FavoriteEventsOpacity = x);
        PercentSlider("Background opacity", configuration.FavoriteEventsBackgroundOpacity, 0, 100, 100, x => configuration.FavoriteEventsBackgroundOpacity = x);
        ImGui.PopID();
    }

    private void DrawHudSettings(string id, string visibleLabel, string emptyLabel, CoinHudSettings panel, Action<bool>? setVisible)
    {
        ImGui.PushID(id);
        var show = panel.Visible;
        if (ImGui.Checkbox(visibleLabel, ref show))
        { panel.Visible = show; save(); setVisible?.Invoke(show); }
        var header = panel.ShowHeader;
        if (ImGui.Checkbox("Show header", ref header)) { panel.ShowHeader = header; save(); }
        var hideEmpty = panel.HideWhenEmpty;
        if (ImGui.Checkbox(emptyLabel, ref hideEmpty))
        { panel.HideWhenEmpty = hideEmpty; save(); }
        PercentSlider("Width", panel.Width, 60, 160, 100, x => panel.Width = x);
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
