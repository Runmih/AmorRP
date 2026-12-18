using System.Numerics;
using AmorRP.Plugin.Features.Shell;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

internal enum OnboardingStep { Welcome, Health, Coins, Potions, FavoriteEvents, Actions, QuickBar, FindHome, Walkthrough }

public sealed partial class SeasonsPanel
{
    private sealed record TourPage(string Title, string Instructions, WorkspaceKind Workspace, CommunityBrowserPage? Tab = null);

    private static readonly TourPage[] TourPages =
    [
        new("Overview", "Start here for season announcements and the season’s description.", WorkspaceKind.Season, CommunityBrowserPage.Overview),
        new("Character", "Assign your stats, choose a class when a slot is available, and write a description. This is also where you manage inventory, gear, and potions.", WorkspaceKind.Season, CommunityBrowserPage.Character),
        new("Members", "Find other characters, read their profiles, and start a trade with an eligible member.", WorkspaceKind.Season, CommunityBrowserPage.Members),
        new("Groups", "Browse player groups. Open a group to see its activity and favorite it to follow upcoming events.", WorkspaceKind.Season, CommunityBrowserPage.Groups),
        new("Noticeboard", "Read group notices for public requests, offers, and opportunities to get involved.", WorkspaceKind.Season, CommunityBrowserPage.Noticeboard),
        new("Events", "Browse upcoming season events. Open an event to see when and where it takes place.", WorkspaceKind.Season, CommunityBrowserPage.Events),
        new("Badges", "See the badges you’ve received, or design and give your own within the season’s limits.", WorkspaceKind.Season, CommunityBrowserPage.Badges),
        new("Shop", "Browse what’s for sale and use your coins to buy what you need.", WorkspaceKind.Shop),
        new("Crafting", "Use your available crafting skills to make items. Your Character page shows when your weekly resources reset.", WorkspaceKind.Crafting),
        new("Writing Log", "Read your written works and write something new when you have writing allowance.", WorkspaceKind.Writing),
        new("Session", "Start a roleplay session or join an invitation. The board and rolls are shared with the party.", WorkspaceKind.Session),
    ];

    private int onboardingPage;
    internal OnboardingStep OnboardingStage { get; private set; }
    internal bool TouringSession => TourPages[onboardingPage].Workspace == WorkspaceKind.Session;
    public bool CanPreviewOnboarding => IsSeasonAdministrator;
    public Action? OpenOnboardingWindow { get; set; }
    public Action? CloseOnboardingWindow { get; set; }

    private void StartOnboardingPreview()
    {
        if (!CanPreviewOnboarding) return;
        OnboardingStage = OnboardingStep.Welcome;
        onboardingPage = 0;
        OpenOnboardingWindow?.Invoke();
    }

    internal void OpenOnboardingHome()
    {
        if (!CanPreviewOnboarding || OnboardingStage != OnboardingStep.FindHome) return;
        OnboardingStage = OnboardingStep.Walkthrough;
        ShowTourPage(0);
    }

    private void ShowTourPage(int page)
    {
        onboardingPage = page;
        var tour = TourPages[page];
        if (tour.Tab is { } homeTab) requestedCommunityPage = homeTab;
        OpenWorkspace(tour.Workspace);
    }

    public void DrawOnboardingPreview()
    {
        if (!CanPreviewOnboarding) return;
        var step = OnboardingStage;
        var footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2;
        BeginCharacterPanel("OnboardingCard", ImGui.GetContentRegionAvail().Y);
        if (ImGui.BeginChild($"OnboardingStep{step}_{onboardingPage}", new Vector2(0, -footerHeight), false))
        {
            ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X * .55f);
            DrawOnboardingStep(step);
            ImGui.PopItemWidth();
        }
        ImGui.EndChild();
        ImGui.Separator();
        DrawOnboardingNavigation(step);
        EndCharacterPanel();
    }

    internal void DrawOnboardingTourCard()
    {
        if (!CanPreviewOnboarding || OnboardingStage != OnboardingStep.Walkthrough) return;
        var tour = TourPages[onboardingPage];
        var font = ImGui.GetFontSize();
        var textWidth = Math.Max(font, ImGui.GetContentRegionAvail().X - 2 * font);
        var textHeight = ImGui.CalcTextSize(tour.Instructions, false, textWidth).Y;
        var rows = community == null && !TouringSession ? 4 : 3;
        if (onboardingPage == 0) rows++;
        BeginCharacterPanel("OnboardingTourCard", textHeight + rows * ImGui.GetFrameHeightWithSpacing());
        DrawOnboardingStep(OnboardingStep.Walkthrough);
        ImGui.Separator();
        DrawOnboardingNavigation(OnboardingStep.Walkthrough);
        EndCharacterPanel();
        ImGui.Spacing();
    }

    private void DrawOnboardingStep(OnboardingStep step)
    {
        switch (step)
        {
            case OnboardingStep.Welcome:
                DrawSectionHeading("Welcome to Amor RP!");
                Wrapped("Let’s set up your interface, then take a short tour of the pages you’ll use to play.");
                break;
            case OnboardingStep.Health:
                DrawSectionHeading("Health");
                Wrapped("Your HP bar shows your character’s health. Drag the small handle to move it. Drop it near a screen edge to dock, or farther inside the screen to let it float.");
                DrawHudSettings("HealthHud", "Keep Health after setup", "Hide when health is unavailable", configuration.HealthHud, SetHealthHudVisible);
                break;
            case OnboardingStep.Coins:
                DrawSectionHeading("Coins");
                Wrapped("Keep your spendable coin balance in view while you play. Use the handle to place it beside your other panels.");
                DrawHudSettings("CoinHud", "Keep Coins after setup", "Hide when the balance is unavailable", configuration.CoinHud, SetCoinHudVisible);
                break;
            case OnboardingStep.Potions:
                DrawSectionHeading("Potions");
                Wrapped("Use a potion here with one click during play. Equip potions from Character when your class gives you potion slots.");
                DrawHudSettings("PotionHud", "Keep Potions after setup", "Hide when no potions are equipped", configuration.PotionHud, SetPotionHudVisible);
                break;
            case OnboardingStep.FavoriteEvents:
                DrawSectionHeading("Favorite Events");
                Wrapped("Favorite a group to see its upcoming events here. During play, click an event title to open its details on Home.");
                DrawFavoriteEventsSettings(onboarding: true);
                break;
            case OnboardingStep.Actions:
                DrawSectionHeading("Actions");
                Wrapped("Roll ability checks, attack your selected in-game target, or use a skill or spell granted by your class. Choose where rolls appear and which buttons to show.");
                DrawHudSettings("ActionsHud", "Keep Actions after setup", "Hide when combat is unavailable", configuration.ActionsHud, SetActionsHudVisible);
                DrawActionsGridSettings();
                break;
            case OnboardingStep.QuickBar:
                DrawSectionHeading("Quick bar");
                Wrapped("Home opens your character and season pages. The hammer opens Crafting, the book opens Writing Log, the flag opens Groups, and the dice opens Session. Trade appears when a request is open.");
                Wrapped("The Power button switches the automatic HUDs on or off. Hover over an edge handle to reveal a docked bar. Click the handle to pin it open.");
                DrawQuickBarSettings(onboarding: true);
                DrawAutomaticHudSettings();
                break;
            case OnboardingStep.FindHome:
                DrawSectionHeading("Open Home");
                Wrapped("Click the Home button marked by the arrow on your quick bar to start the page tour.");
                break;
            case OnboardingStep.Walkthrough:
                var tour = TourPages[onboardingPage];
                DrawSectionHeading(tour.Title);
                Wrapped(tour.Instructions);
                if (onboardingPage == 0) DrawNavigationSettings();
                if (community == null && tour.Workspace != WorkspaceKind.Session)
                    ImGui.TextDisabled("Season content appears when a season is active.");
                break;
        }
    }

    private void DrawOnboardingNavigation(OnboardingStep step)
    {
        if (step == OnboardingStep.Welcome)
        {
            if (ImGui.Button("Next")) OnboardingStage = OnboardingStep.Health;
            ImGui.SameLine();
            if (ImGui.Button("Set up later")) CloseOnboardingWindow?.Invoke();
            ImGui.SameLine();
            if (ImGui.Button("I’ll figure it out myself"))
            {
                CloseOnboardingWindow?.Invoke();
                requestedCommunityPage = CommunityBrowserPage.Overview;
                OpenWorkspace(WorkspaceKind.Season);
            }
            return;
        }

        if (step < OnboardingStep.FindHome && ImGui.Button("Next")) OnboardingStage++;
        if (step == OnboardingStep.Walkthrough)
        {
            var last = onboardingPage == TourPages.Length - 1;
            if (ImGui.Button(last ? "Finish" : "Next"))
            {
                if (last) CloseOnboardingWindow?.Invoke();
                else ShowTourPage(onboardingPage + 1);
            }
            ImGui.SameLine();
            if (ImGui.Button("Show this page")) ShowTourPage(onboardingPage);
        }
        if (step != OnboardingStep.FindHome) ImGui.SameLine();
        if (ImGui.Button("Back"))
        {
            if (step == OnboardingStep.Walkthrough && onboardingPage > 0) ShowTourPage(onboardingPage - 1);
            else OnboardingStage--;
        }
    }
}
