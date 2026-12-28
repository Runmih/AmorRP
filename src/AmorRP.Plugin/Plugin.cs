using AmorRP.Plugin.Features.Seasons;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Groups;
using AmorRP.Contracts.Inventory;
using AmorRP.Plugin.Features.Shell;
using AmorRP.Plugin.Features.Trading;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Game.Command;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AmorRP.Plugin;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/amorrp";
    private const string WindowNamespace = "AmorRP";
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IPlayerState playerState;
    private readonly List<TitleBarButton> logButtons = [];
    private readonly Window[] menuWindows;
    private readonly TitleBarButton discordButton;
    private bool discordButtonVisible;
    private readonly ActivityLogWindow activityLogWindow;
    private readonly WindowSystem windows = new(WindowNamespace);
    private readonly WindowSystem playerWindows = new(WindowNamespace);
    private readonly WindowSystem hudWindows = new(WindowNamespace);
    private readonly WindowSystem onboardingWindows = new(WindowNamespace);
    private readonly WindowSystem launcherWindows = new(WindowNamespace);
    private readonly WindowSystem updateWindows = new("AmorRPUpdate");
    private readonly PluginUpdateCheck updates;
    private readonly PluginUpdateWindow updateWindow;
    private bool showVersionStatus;
    private bool GameplayAvailable => updates.Status == PluginUpdateStatus.Current;
    private readonly Configuration configuration;
    private readonly LauncherWindow launcherWindow;
    private readonly HubWindow hub;
    private readonly OnboardingWindow onboardingWindow;
    private readonly List<Action<OnboardingStep?>> updateHudVisibility = [];
    private OnboardingStep? Onboarding => onboardingWindow.IsOpen && mainWindow.OnboardingActive ? mainWindow.OnboardingStage : null;
    private Configuration InterfaceSettings => Onboarding.HasValue ? mainWindow.OnboardingConfiguration ?? configuration : configuration;
    private bool TourWorkspaceOpen => mainWindow.TouringSession ? workspaceWindows[WorkspaceKind.Session].IsOpen : hub.IsOpen;
    private static readonly CombatSheet PreviewCharacter = new(1, [10, 10, 10, 10, 10, 10], 0, 0, 15, 20, 10, null, null, false, 0);
    private static Holding PreviewPotion(string name) =>
        new(Guid.Empty, Guid.Empty, Guid.Empty, "potion", name, Guid.Empty, 1, 0, 1, 1, null, null, null);
    private readonly Dictionary<WorkspaceKind, WorkspaceWindow> workspaceWindows = [];
    private readonly MainWindow mainWindow;
    private readonly AmorRP.Plugin.Features.Inventory.CompactWindow compactWindow;
    private readonly DockedHudWindow<AmorRP.Contracts.Combat.CombatSheet> actionsWindow;
    private readonly TradeWindow tradeWindow;
    private readonly TradeRequestWindow tradeRequestWindow;
    private readonly SeasonFormWindow createCommunityWindow;
    private readonly CharacterContext context;

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commands, IPlayerState playerState,
        IContextMenu contextMenu, IPartyList party, ITextureProvider textures, IObjectTable objects, ITargetManager targets, IClientState clientState)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.playerState = playerState;
        updates = new(typeof(Plugin).Assembly.GetName().Version!, readInstallerVersion: ReadDalamudUpdateVersion);
        updateWindow = new(updates, () => pluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.UpdateablePlugins, "Amor RP"));
        updateWindows.AddWindow(updateWindow);
        configuration = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (configuration.Version < 4) { configuration.Version = 4; pluginInterface.SavePluginConfig(configuration); }
        mainWindow = new MainWindow(playerState, party, configuration, () => pluginInterface.SavePluginConfig(configuration), textures, pluginInterface.UiBuilder.FontAtlas, targets);
        mainWindow.Moodles = new MoodleAdapter(pluginInterface, objects);
        mainWindow.HeightTest = new PenumbraHeightTest(pluginInterface, objects);
        mainWindow.SessionProximity = new SessionProximityReader(objects, clientState);
        mainWindow.CheckForPluginUpdates = CheckForUpdates;
        hub = new(() => InterfaceSettings, mainWindow.DrawWorkspace, mainWindow.DrawCraftingPoints, mainWindow.DrawWorldHeader,
            () => playerState.IsLoaded && (Onboarding != OnboardingStep.Walkthrough || !mainWindow.TouringSession), () => mainWindow.CanOpenRecipeCreation) { OpenCreator = mainWindow.OpenContentCreator };
        foreach (var kind in Enum.GetValues<WorkspaceKind>().Where(kind => kind != WorkspaceKind.Groups && !HubWindow.Contains(kind)))
            workspaceWindows[kind] = new(kind, mainWindow.DrawWorkspace,
                () => playerState.IsLoaded && (kind != WorkspaceKind.Session || Onboarding != OnboardingStep.Walkthrough || mainWindow.TouringSession));
        mainWindow.OpenWorkspace = kind =>
        {
            if (kind == WorkspaceKind.Groups)
            {
                mainWindow.SelectGroupsPage();
                hub.Show(WorkspaceKind.Season);
            }
            else if (HubWindow.Contains(kind)) hub.Show(kind);
            else
            {
                var window = workspaceWindows[kind];
                window.IsOpen = true;
                window.BringToFront();
            }
        };
        compactWindow = new(mainWindow.DrawCompact);
        tradeWindow = new(mainWindow.DrawTrade, mainWindow.TradeOpened, mainWindow.TradeClosed);
        tradeRequestWindow = new(mainWindow.DrawTradeRequest);
        mainWindow.OpenTrade = () =>
        {
            tradeWindow.IsOpen = true;
            tradeWindow.BringToFront();
        };
        mainWindow.SetTradeRequest = visible =>
        {
            tradeRequestWindow.IsOpen = visible;
            if (visible) tradeRequestWindow.BringToFront();
        };
        createCommunityWindow = new("Amor RP — Prepare season###AmorRPCreateCommunity", mainWindow.DrawCreateCommunity, () => mainWindow.CanDrawCommunityForms, new(560, 660), mainWindow.ClearFeedback);
        mainWindow.OpenCreateCommunity = () => createCommunityWindow.IsOpen = true;
        mainWindow.CloseCreateCommunity = () => createCommunityWindow.IsOpen = false;
        activityLogWindow = new(mainWindow.DrawActivityLog);
        onboardingWindow = new(mainWindow.DrawOnboarding,
            () => mainWindow.OnboardingActive && (Onboarding != OnboardingStep.Walkthrough || !TourWorkspaceOpen));
        mainWindow.ShowOnboardingTour = kind => Onboarding == OnboardingStep.Walkthrough
            && mainWindow.TouringSession == (kind == WorkspaceKind.Session);
        mainWindow.OpenOnboarding = () => { onboardingWindow.IsOpen = true; onboardingWindow.BringToFront(); };
        mainWindow.CloseOnboarding = () =>
        {
            onboardingWindow.IsOpen = false;
            mainWindow.EndOnboarding();
        };
        launcherWindow = new(() => InterfaceSettings, SaveHud, Open, OpenLog,
            () => ToggleWorkspace(WorkspaceKind.Writing),
            ToggleTradeRequests,
            ToggleWorkspace,
            () => IsWorkspaceOpen(WorkspaceKind.Writing), () => GameplayAvailable && tradeRequestWindow.IsOpen, IsWorkspaceOpen,
            () => GameplayAvailable ? (mainWindow.PendingTradeRequests, mainWindow.HasOutgoingTradeRequest) : default,
            () => GameplayAvailable ? mainWindow.UnreadAnnouncements : 0, () => playerState.IsLoaded,
            () => configuration.ShowAttachedInterfaces, ToggleAttachedInterfaces,
            () => mainWindow.CanOpenCommunityManagement, () => GameplayAvailable && mainWindow.HasPlaySessionInvites)
            { IsOpen = configuration.ShowLauncher };
        mainWindow.SetLauncherVisible = visible => launcherWindow.IsOpen = visible;
        var billingForm = new SeasonFormWindow("Amor RP — Billing###AmorRPContextBilling", mainWindow.DrawContextBilling,
            () => playerState.IsLoaded, new(420, 275), mainWindow.ClearFeedback, mainWindow.ClearContextBilling);
        var inspection = new SeasonFormWindow("Amor RP — Inspect character###AmorInspect", mainWindow.DrawInspection,
            () => playerState.IsLoaded, new(490, 550), mainWindow.ClearFeedback, mainWindow.CloseInspection);
        context = new(contextMenu, mainWindow.SelectTarget, target =>
        {
            if (!mainWindow.OpenContextBilling(target)) return;
            billingForm.IsOpen = true;
            billingForm.BringToFront();
        }, () => GameplayAvailable, () => mainWindow.CanOpenContextBilling, mainWindow.OpenPrivatePermit, () => mainWindow.CanOfferPrivatePermit, target =>
        {
            mainWindow.InspectCharacter(target);
            inspection.IsOpen = true;
            inspection.BringToFront();
        });
        void SaveHud()
        {
            if (Onboarding == null) pluginInterface.SavePluginConfig(configuration);
        }
        bool HudAvailable() => playerState.IsLoaded && (configuration.ShowAttachedInterfaces || Onboarding.HasValue);
        void AddHud<T>(OnboardingStep previewStep, DockedHudWindow<T> window, Func<bool> enabled)
        {
            hudWindows.AddWindow(window);
            updateHudVisibility.Add(step =>
            {
                window.Preview = step >= previewStep;
                window.IsOpen = window.Preview || (step == null && enabled());
            });
        }
        var favoriteEventsWindow = new DockedHudWindow<GroupEvent>(
            "Amor RP — Favorite events###AmorRPFavoriteEvents", "##EventsContent",
            () => new(InterfaceSettings.FavoriteEventsDocked, InterfaceSettings.FavoriteEventsEdge, InterfaceSettings.FavoriteEventsAutoHide,
                InterfaceSettings.FavoriteEventsPosition, new(InterfaceSettings.FavoriteEventsFloatX, InterfaceSettings.FavoriteEventsFloatY),
                InterfaceSettings.FavoriteEventsSize, InterfaceSettings.FavoriteEventsOpacity, InterfaceSettings.FavoriteEventsBackgroundOpacity,
                InterfaceSettings.FavoriteEventsShowHeader, InterfaceSettings.FavoriteEventsHideWhenEmpty),
            next =>
            {
                InterfaceSettings.FavoriteEventsDocked = next.Docked;
                InterfaceSettings.FavoriteEventsEdge = next.Edge;
                if (next.Docked) InterfaceSettings.FavoriteEventsPosition = next.Position.X;
                else { InterfaceSettings.FavoriteEventsFloatX = next.Position.X; InterfaceSettings.FavoriteEventsFloatY = next.Position.Y; }
            },
            SaveHud, mainWindow.UpcomingFavoriteEvents, mainWindow.DrawFavoriteEvents, HudAvailable,
            sampleRows: () => [new(Guid.Empty, Guid.Empty, Guid.Empty, "", "Example event", "", "", default, default, 1)])
            { IsOpen = configuration.ShowFavoriteEvents };
        mainWindow.SetFavoriteEventsVisible = visible => favoriteEventsWindow.IsOpen = visible;
        AddHud(OnboardingStep.FavoriteEvents, favoriteEventsWindow, () => configuration.ShowFavoriteEvents);
        var coin = configuration.CoinHud;
        var coinWindow = new DockedHudWindow<string>(
            "Amor RP — Coins###AmorRPCoins", "##CoinContent", () => InterfaceSettings.CoinHud.Layout(), next => InterfaceSettings.CoinHud.Move(next),
            SaveHud, mainWindow.CoinBalance, mainWindow.DrawCoinHud, HudAvailable, sampleRows: () => ["120 coins"]) { IsOpen = coin.Visible };
        mainWindow.SetCoinHudVisible = visible => coinWindow.IsOpen = visible;
        AddHud(OnboardingStep.Coins, coinWindow, () => configuration.CoinHud.Visible);
        var health = configuration.HealthHud;
        var healthWindow = new DockedHudWindow<AmorRP.Contracts.Combat.CombatSheet>(
            "Amor RP — Health###AmorRPHealth", "##HealthContent", () => InterfaceSettings.HealthHud.Layout(), next => InterfaceSettings.HealthHud.Move(next),
            SaveHud, mainWindow.HealthHudRows, mainWindow.DrawHealthHud, HudAvailable, sampleRows: () => [PreviewCharacter], measure: SeasonsPanel.MeasureHealthHud) { IsOpen = health.Visible };
        mainWindow.SetHealthHudVisible = visible => healthWindow.IsOpen = visible;
        AddHud(OnboardingStep.Health, healthWindow, () => configuration.HealthHud.Visible);
        var potions = configuration.PotionHud;
        var potionWindow = new DockedHudWindow<AmorRP.Contracts.Combat.CombatSheet>(
            "Amor RP — Potions###AmorRPPotionHud", "##PotionContent", () => InterfaceSettings.PotionHud.Layout(), next => InterfaceSettings.PotionHud.Move(next),
            SaveHud, mainWindow.PotionHudRows, mainWindow.DrawPotionHud, HudAvailable, measure: SeasonsPanel.MeasurePotionHud,
            sampleRows: () => [PreviewCharacter with { Potions = [PreviewPotion("Healing Potion"), PreviewPotion("Focus Tonic"), PreviewPotion("Restorative")] }],
            alwaysUseSample: true) { IsOpen = potions.Visible };
        mainWindow.SetPotionHudVisible = visible =>
        {
            potionWindow.IsOpen = visible;
            if (visible) potionWindow.Reveal();
        };
        AddHud(OnboardingStep.Potions, potionWindow, () => configuration.PotionHud.Visible);
        var actions = configuration.ActionsHud;
        actionsWindow = new("Amor RP — Actions###AmorRPCombatActionsWorkspace", "##ActionsContent",
            () => InterfaceSettings.ActionsHud.Layout() with { HideWhenEmpty = false }, next => InterfaceSettings.ActionsHud.Move(next), SaveHud,
            mainWindow.ActionsHudRows, mainWindow.DrawActionsHud, HudAvailable, baseWidth: 280, frameRows: mainWindow.ActionsHudFrameRows,
            sampleRows: () => [PreviewCharacter])
            { IsOpen = actions.Visible };
        mainWindow.SetActionsHudVisible = visible =>
        {
            actionsWindow.IsOpen = visible;
            if (visible) actionsWindow.Reveal();
        };
        AddHud(OnboardingStep.Actions, actionsWindow, () => configuration.ActionsHud.Visible);
        discordButton = MenuWindowButtons.Discord(mainWindow.OpenDiscordInvite, mainWindow.DiscordInviteTooltip);
        menuWindows = [mainWindow, hub, compactWindow, tradeWindow, tradeRequestWindow, createCommunityWindow, billingForm, inspection, activityLogWindow, .. workspaceWindows.Values];
        foreach (var menu in menuWindows)
        {
            if (MenuWindowButtons.Add(menu, Open, OpenLog, mainWindow.RefreshData, isLog: menu == activityLogWindow) is { } logButton)
                logButtons.Add(logButton);
            if (menu == hub || menu == workspaceWindows[WorkspaceKind.Session]) playerWindows.AddWindow(menu);
            else windows.AddWindow(menu);
        }
        onboardingWindows.AddWindow(onboardingWindow);
        launcherWindows.AddWindow(launcherWindow);
        commands.AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = "/amorrp → Settings" });
        pluginInterface.UiBuilder.Draw += Draw;
        pluginInterface.UiBuilder.OpenMainUi += Open;
        pluginInterface.UiBuilder.OpenConfigUi += Open;
    }

    private void Draw()
    {
        updates.Tick(DateTimeOffset.UtcNow);
        using var theme = PluginTheme.Apply();
        if (GameplayAvailable)
        {
            if (!showVersionStatus) updateWindow.IsOpen = false;
            mainWindow.SetWritingLogVisible(IsWorkspaceOpen(WorkspaceKind.Writing) && playerState.IsLoaded);
            mainWindow.Tick();
            if (!onboardingWindow.IsOpen && (mainWindow.IsOpen || hub.IsOpen)) mainWindow.OfferOnboarding();
            if (!mainWindow.OnboardingActive) onboardingWindow.IsOpen = false;
            if (!onboardingWindow.IsOpen && mainWindow.OnboardingConfiguration != null)
                mainWindow.EndOnboarding();
            UpdateDiscordButton();
            foreach (var button in logButtons)
                button.IconColor = mainWindow.HasPendingAction ? PluginTheme.Accent : null;
            var discord = discordButtonVisible ? mainWindow.DiscordIcon() : null;
            var discordIconColor = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
            discordButton.IconColor = discord == null ? mainWindow.DiscordInviteTint(discordIconColor) : System.Numerics.Vector4.Zero;
            var step = Onboarding;
            if (step == null) windows.Draw();
            if (step is null or OnboardingStep.Walkthrough) playerWindows.Draw();
            foreach (var update in updateHudVisibility) update(Onboarding);
            hudWindows.Draw();
            onboardingWindows.Draw();
            if (discord != null) MenuWindowButtons.DrawDiscordIcon(menuWindows, discordButton, discord, mainWindow.DiscordInviteTint(discordIconColor));
        }
        var launcherStep = GameplayAvailable ? Onboarding : null;
        launcherWindow.Preview = launcherStep >= OnboardingStep.QuickBar;
        launcherWindow.PointToHome = launcherStep == OnboardingStep.FindHome;
        launcherWindow.IsOpen = launcherWindow.Preview || (launcherStep == null && configuration.ShowLauncher);
        launcherWindows.Draw();
        updateWindows.Draw();
        if (GameplayAvailable) mainWindow.SaveUnfocusedBadgeDesigns();
        mainWindow.FinishHeightTestFrame();
        if (!updateWindow.IsOpen) showVersionStatus = false;
    }

    private void OnCommand(string command, string arguments)
    {
        if (!TryUseGameplay()) return;
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "log": OpenLog(); break;
            case "settings": Open(); break;
            case "compact": compactWindow.Toggle(); break;
            case "session": ToggleWorkspace(WorkspaceKind.Session); break;
            case "trade": mainWindow.OpenTradeFromLauncher(); break;
            case "writing": mainWindow.ShowWorkspace(WorkspaceKind.Writing); break;
            case "crafting": mainWindow.ShowWorkspace(WorkspaceKind.Crafting); break;
            case "actions": ShowCombatActions(); break;
            case "groups": mainWindow.ShowWorkspace(WorkspaceKind.Groups); break;
            case "manage": mainWindow.ShowWorkspace(WorkspaceKind.CommunityManagement); break;
            case "season": mainWindow.ShowWorkspace(WorkspaceKind.Season); break;
            case "launcher":
                configuration.ShowLauncher = !configuration.ShowLauncher; launcherWindow.IsOpen = configuration.ShowLauncher;
                pluginInterface.SavePluginConfig(configuration); break;
            case "panels": ToggleAttachedInterfaces(); break;
            default: mainWindow.Toggle(); break;
        }
    }
    private void Open()
    {
        if (!TryUseGameplay()) return;
        mainWindow.IsOpen = true;
        mainWindow.BringToFront();
    }

    private bool TryUseGameplay()
    {
        if (GameplayAvailable) return true;
        ShowUpdateWindow();
        return false;
    }

    private void ShowUpdateWindow()
    {
        updateWindow.IsOpen = true;
        updateWindow.BringToFront();
    }

    private void CheckForUpdates()
    {
        updates.Retry();
        showVersionStatus = true;
        ShowUpdateWindow();
    }

    private async Task<Version?> ReadDalamudUpdateVersion(CancellationToken cancellationToken)
    {
        var update = await pluginInterface.CheckForUpdateAsync()
            .WaitAsync(cancellationToken).ConfigureAwait(false);
        return update?.Version;
    }

    private void OpenLog()
    {
        if (!TryUseGameplay()) return;
        activityLogWindow.IsOpen = true;
        activityLogWindow.BringToFront();
    }

    private bool IsWorkspaceOpen(WorkspaceKind kind) => GameplayAvailable
        && (kind == WorkspaceKind.Groups ? hub.IsOpen && hub.Page == WorkspaceKind.Season && mainWindow.GroupsSelected
            : HubWindow.Contains(kind) ? hub.IsOpen && hub.Page == kind : workspaceWindows[kind].IsOpen);

    private void ToggleWorkspace(WorkspaceKind kind)
    {
        if (!TryUseGameplay()) return;
        if (kind == WorkspaceKind.Season && Onboarding == OnboardingStep.FindHome)
        {
            mainWindow.OpenOnboardingHome();
            return;
        }
        if (kind == WorkspaceKind.Groups)
        {
            if (IsWorkspaceOpen(kind)) hub.IsOpen = false;
            else mainWindow.ShowWorkspace(kind);
        }
        else if (HubWindow.Contains(kind)) hub.TogglePage(kind);
        else ToggleWindow(workspaceWindows[kind], () => mainWindow.ShowWorkspace(kind));
    }

    private void UpdateDiscordButton()
    {
        var visible = mainWindow.HasDiscordInvite;
        if (discordButtonVisible == visible) return;
        discordButtonVisible = visible;
        foreach (var menu in menuWindows)
        {
            if (visible) menu.TitleBarButtons.Add(discordButton);
            else menu.TitleBarButtons.Remove(discordButton);
        }
    }

    private void ToggleTradeRequests()
    {
        if (!TryUseGameplay()) return;
        ToggleWindow(tradeRequestWindow, mainWindow.OpenTradeRequests);
    }

    private static void ToggleWindow(Window window, Action open)
    {
        if (window.IsOpen) window.IsOpen = false;
        else open();
    }

    private void ShowCombatActions()
    {
        if (!configuration.ActionsHud.Visible)
        {
            configuration.ActionsHud.Visible = true;
            pluginInterface.SavePluginConfig(configuration);
        }
        actionsWindow.IsOpen = true;
        actionsWindow.Reveal();
        actionsWindow.BringToFront();
    }

    private void ToggleAttachedInterfaces()
    {
        configuration.ShowAttachedInterfaces = !configuration.ShowAttachedInterfaces;
        pluginInterface.SavePluginConfig(configuration);
    }

    public void Dispose()
    {
        pluginInterface.UiBuilder.Draw -= Draw;
        pluginInterface.UiBuilder.OpenMainUi -= Open;
        pluginInterface.UiBuilder.OpenConfigUi -= Open;
        commands.RemoveHandler(Command);
        context.Dispose();
        updateWindows.RemoveAllWindows();
        launcherWindows.RemoveAllWindows();
        windows.RemoveAllWindows();
        playerWindows.RemoveAllWindows();
        hudWindows.RemoveAllWindows();
        onboardingWindows.RemoveAllWindows();
        updates.Dispose();
        mainWindow.Dispose();
    }
}
