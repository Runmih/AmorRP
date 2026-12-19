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
        new("Groups", "Browse player groups. Open a group to see its activity and favorite it to see its upcoming events in your Favorite Events panel.", WorkspaceKind.Season, CommunityBrowserPage.Groups),
        new("Noticeboard", "Read group notices for public requests, offers, and opportunities to get involved.", WorkspaceKind.Season, CommunityBrowserPage.Noticeboard),
        new("Events", "Browse upcoming season events. Open an event to see when and where it takes place.", WorkspaceKind.Season, CommunityBrowserPage.Events),
        new("Badges", "See the badges you’ve received, or design and give your own within the season’s limits.", WorkspaceKind.Season, CommunityBrowserPage.Badges),
        new("Shop", "Spend your coins on items stocked by season staff.", WorkspaceKind.Shop),
        new("Crafting", "Use your available crafting skills to make items. Your Character page shows when your weekly resources reset.", WorkspaceKind.Crafting),
        new("Writing Log", "Read your written works or create something new. A weekly limit helps prevent spam. Abuse may lead to a lower limit.", WorkspaceKind.Writing),
        new("Session", "Start a roleplay session or join an invitation. The board and rolls are shared with the party.", WorkspaceKind.Session),
    ];

    private const string TourNavigationHelp = "Choose which edge of the main window holds the navigation icons.";
    private int onboardingPage;
    private bool onboardingPreview, onboardingOffered;
    internal Configuration? OnboardingConfiguration { get; private set; }
    private Configuration InterfaceSettings => OnboardingConfiguration ?? configuration;

    private void SaveInterfaceSettings()
    {
        if (OnboardingConfiguration == null) save();
    }

    internal void CloseOnboarding() => OnboardingConfiguration = null;
    internal OnboardingStep OnboardingStage { get; private set; }
    internal bool TouringSession => TourPages[onboardingPage].Workspace == WorkspaceKind.Session;
    private bool CanStartOnboarding => serviceCompatible && player.IsLoaded && session is { } actor
        && actor.AccessExpiresAt > DateTimeOffset.UtcNow && actor.Character.DisplayName == player.CharacterName
        && actor.Character.HomeWorldName == (player.HomeWorld.IsValid ? player.HomeWorld.Value.Name.ToString() : "");
    internal bool OnboardingActive => OnboardingConfiguration != null && (onboardingPreview ? IsSeasonAdministrator : CanStartOnboarding);
    public Action? OpenOnboardingWindow { get; set; }
    public Action? CloseOnboardingWindow { get; set; }

    internal void OfferOnboarding()
    {
        if (!configuration.OnboardingCompleted && !onboardingOffered && CanStartOnboarding)
            StartOnboarding();
    }

    private void StartOnboardingPreview()
    {
        if (IsSeasonAdministrator) StartOnboarding(preview: true);
    }

    private void StartOnboarding(bool preview = false)
    {
        if (!preview && !CanStartOnboarding) return;
        onboardingOffered = true;
        onboardingPreview = preview;
        OnboardingConfiguration = configuration.CopyInterface();
        OnboardingStage = OnboardingStep.Welcome;
        onboardingPage = 0;
        OpenOnboardingWindow?.Invoke();
    }

    private void FinishOnboarding(bool applyLayout)
    {
        if (!onboardingPreview && OnboardingConfiguration is { } draft)
        {
            if (applyLayout) configuration.ApplyOnboardingLayout(draft);
            configuration.OnboardingCompleted = true;
            save();
        }
        CloseOnboardingWindow?.Invoke();
    }

    internal void OpenOnboardingHome()
    {
        if (!OnboardingActive || OnboardingStage != OnboardingStep.FindHome) return;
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

    public void DrawOnboarding()
    {
        if (!OnboardingActive) return;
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
        if (!OnboardingActive || OnboardingStage != OnboardingStep.Walkthrough) return;
        var tour = TourPages[onboardingPage];
        var font = ImGui.GetFontSize();
        var textWidth = Math.Max(font, ImGui.GetContentRegionAvail().X - 2 * font);
        var textHeight = ImGui.CalcTextSize(tour.Instructions, false, textWidth).Y;
        var rows = community == null && !TouringSession ? 5 : 4;
        if (onboardingPage == 0)
        {
            rows += 3;
            textHeight += ImGui.CalcTextSize(TourNavigationHelp, false, textWidth).Y;
        }
        BeginCharacterPanel("OnboardingTourCard", textHeight + rows * ImGui.GetFrameHeightWithSpacing());
        DrawSectionHeading($"Onboarding · Page {onboardingPage + 1} of {TourPages.Length}");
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
                DrawHudSettings("HealthHud", null, "Hide when health is unavailable", InterfaceSettings.HealthHud, sizeLabel: "Size");
                break;
            case OnboardingStep.Coins:
                DrawSectionHeading("Coins");
                Wrapped("Keep your spendable coin balance in view while you play. Use the handle to place it beside your other panels.");
                DrawHudSettings("CoinHud", null, "Hide when the balance is unavailable", InterfaceSettings.CoinHud);
                break;
            case OnboardingStep.Potions:
                DrawSectionHeading("Potions");
                Wrapped("Use a potion here with one click during play. Equip potions from Character when your class gives you potion slots.");
                DrawHudSettings("PotionHud", null, "Hide when no potions are equipped", InterfaceSettings.PotionHud, sizeLabel: "Icon size");
                break;
            case OnboardingStep.FavoriteEvents:
                DrawSectionHeading("Favorite Events");
                Wrapped("Favorite a group to see its upcoming events here. During play, click an event title to open its details on Home.");
                DrawFavoriteEventsSettings(onboarding: true);
                break;
            case OnboardingStep.Actions:
                DrawSectionHeading("Actions");
                Wrapped("Roll ability checks, attack your selected in-game target, or use a skill or spell granted by your class. Choose where rolls appear and which buttons to show.");
                DrawHudSettings("ActionsHud", null, null, InterfaceSettings.ActionsHud);
                DrawActionsGridSettings(onboarding: true);
                break;
            case OnboardingStep.QuickBar:
                DrawSectionHeading("Quick bar");
                Wrapped("Home opens your character and season pages. The hammer opens Crafting, the book opens Writing Log, the flag opens Groups, and the dice opens Session. Trade appears when a request is open.");
                Wrapped("The Power button shows or hides your Health, Coins, Potions, Favorite Events, and Actions panels. Hover over an edge handle to reveal a docked bar. Click the handle to pin it open.");
                DrawQuickBarSettings(onboarding: true);
                break;
            case OnboardingStep.FindHome:
                DrawSectionHeading("Open Home");
                Wrapped("Click the Home button marked by the arrow on your quick bar to start the page tour.");
                break;
            case OnboardingStep.Walkthrough:
                var tour = TourPages[onboardingPage];
                ImGui.TextColored(InventoryGold, tour.Title);
                Wrapped(tour.Instructions);
                if (onboardingPage == 0)
                {
                    ImGui.Separator();
                    DrawSectionHeading("Main window navigation");
                    Wrapped(TourNavigationHelp);
                    DrawNavigationSettings();
                }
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
                FinishOnboarding(applyLayout: false);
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
                if (last) FinishOnboarding(applyLayout: true);
                else ShowTourPage(onboardingPage + 1);
            }
        }
        if (step != OnboardingStep.FindHome) ImGui.SameLine();
        if (ImGui.Button("Back"))
        {
            if (step == OnboardingStep.Walkthrough && onboardingPage > 0) ShowTourPage(onboardingPage - 1);
            else OnboardingStage--;
        }
        ImGui.SameLine();
        if (ImGui.Button("Exit")) CloseOnboardingWindow?.Invoke();
    }
}
