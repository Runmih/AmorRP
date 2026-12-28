using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Groups;
using AmorRP.Plugin.Features.Seasons;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;

namespace AmorRP.Plugin.Features.Shell;

public sealed class MainWindow : Window, IDisposable
{
    private readonly AmorRP.Plugin.Features.Seasons.SeasonsPanel communities;

    public MainWindow(IPlayerState playerState, IPartyList party, Configuration configuration, Action save, ITextureProvider textures, IFontAtlas atlas, ITargetManager targets)
        : base("Amor RP - Settings###AmorRPMain")
    {
        communities = new(playerState, configuration, save, party, textures, atlas, targets);
        Size = new Vector2(660, 500);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new(460, 360), MaximumSize = new(float.MaxValue) };
        communities.OpenSettingsWindow = () => { IsOpen = true; BringToFront(); };
        communities.OpenOnboardingWindow = () => OpenOnboarding?.Invoke();
        communities.CloseOnboardingWindow = () => CloseOnboarding?.Invoke();
        communities.OpenWorkspaceWindow = kind => OpenWorkspace?.Invoke(kind);
        communities.OpenTradeWindow = () => OpenTrade?.Invoke();
        communities.SetTradeRequestWindow = visible => SetTradeRequest?.Invoke(visible);
        communities.OpenCreateCommunity = () => OpenCreateCommunity?.Invoke();
        communities.CloseCreateCommunity = () => CloseCreateCommunity?.Invoke();
        communities.SetFavoriteEventsVisible = visible => SetFavoriteEventsVisible?.Invoke(visible);
        communities.SetCoinHudVisible = visible => SetCoinHudVisible?.Invoke(visible);
        communities.SetPotionHudVisible = visible => SetPotionHudVisible?.Invoke(visible);
        communities.SetHealthHudVisible = visible => SetHealthHudVisible?.Invoke(visible);
        communities.SetActionsHudVisible = visible => SetActionsHudVisible?.Invoke(visible);
        communities.SetLauncherVisible = visible => SetLauncherVisible?.Invoke(visible);
    }

    public MoodleAdapter Moodles { set => communities.Moodles = value; }
    internal PenumbraHeightTest HeightTest { set => communities.HeightTest = value; }
    internal void FinishHeightTestFrame() => communities.FinishHeightTestFrame();
    public SessionProximityReader SessionProximity { set => communities.ObserveSessionProximity = value.Read; }
    public void Tick() { communities.EnsureScope(ProductServer.Origin); communities.Tick(); }
    public void SaveUnfocusedBadgeDesigns() => communities.SaveUnfocusedBadgeDesigns();
    public void RefreshData() => communities.RefreshData();
    public int PendingTradeRequests => communities.PendingTradeRequests;
    public bool HasOutgoingTradeRequest => communities.HasOutgoingTradeRequest;
    public bool HasPlaySessionInvites => communities.HasPlaySessionInvites;
    public int UnreadAnnouncements => communities.UnreadAnnouncements;
    public bool GroupsSelected => communities.GroupsSelected;
    public void SelectGroupsPage() => communities.SelectGroupsPage();
    public bool CanOpenRecipeCreation => communities.CanOpenCreator;
    public void OpenContentCreator() => communities.OpenContentCreator();
    internal void DrawCraftingPoints(float height) => communities.DrawCraftingPoints(height);
    internal void DrawWorldHeader(float height) => communities.DrawWorldHeader(height);
    public bool CanOpenCommunityManagement => communities.CanOpenCommunityManagement;
    internal bool OnboardingActive => communities.OnboardingActive;
    internal void OfferOnboarding() => communities.OfferOnboarding();
    internal Configuration? OnboardingConfiguration => communities.OnboardingConfiguration;
    internal void EndOnboarding() => communities.CloseOnboarding();
    internal OnboardingStep OnboardingStage => communities.OnboardingStage;
    internal bool TouringSession => communities.TouringSession;
    internal Func<WorkspaceKind, bool>? ShowOnboardingTour { get; set; }
    internal void OpenOnboardingHome() => communities.OpenOnboardingHome();
    internal Action? OpenOnboarding { get; set; }
    internal Action? CloseOnboarding { get; set; }
    internal void DrawOnboarding() => communities.DrawOnboarding();
    public Action<WorkspaceKind>? OpenWorkspace { get; set; }
    public void ShowWorkspace(WorkspaceKind kind) => communities.OpenWorkspace(kind);
    public void DrawWorkspace(WorkspaceKind kind)
    {
        if (ShowOnboardingTour?.Invoke(kind) == true) communities.DrawOnboardingTourCard();
        communities.Draw(ProductServer.Origin, workspace: kind);
    }
    public void SetWritingLogVisible(bool visible) => communities.SetWritingLogVisible(visible);
    public void OpenTradeFromLauncher() => communities.OpenTradeFromLauncher();
    public void OpenTradeRequests() => communities.OpenTradeRequests();
    public bool HasPendingAction => communities.HasPendingAction;
    public void DrawActivityLog() => communities.DrawActivityLog();
    public void DrawFavoriteEvents(GroupEvent[] events) => communities.DrawFavoriteEvents(events);
    public GroupEvent[] UpcomingFavoriteEvents() => communities.UpcomingFavoriteEvents();
    public string[] CoinBalance() => communities.CoinBalance();
    public void DrawCoinHud(string[] balance) => communities.DrawCoinHud(balance);
    public AmorRP.Contracts.Combat.CombatSheet[] HealthHudRows() => communities.HealthHudRows();
    public void DrawHealthHud(AmorRP.Contracts.Combat.CombatSheet[] sheets) => communities.DrawHealthHud(sheets);
    public CombatSheet[] ActionsHudRows() => communities.ActionsHudRows();
    public void DrawActionsHud(CombatSheet[] sheets) => communities.DrawActionsHud(sheets);
    public Action<bool>? SetActionsHudVisible { get; set; }
    public int ActionsHudFrameRows(CombatSheet[] sheets) => communities.ActionsHudFrameRows(sheets);
    public Action<bool>? SetPotionHudVisible { get; set; }
    public CombatSheet[] PotionHudRows() => communities.PotionHudRows();
    public void DrawPotionHud(CombatSheet[] rows) => communities.DrawPotionHud(rows);
    public bool HasDiscordInvite => communities.HasDiscordInvite;
    public IDalamudTextureWrap? DiscordIcon() => communities.DiscordIcon();
    public void OpenDiscordInvite() => communities.OpenDiscordInvite();
    internal string DiscordInviteTooltip() => communities.DiscordInviteTooltip();
    internal Vector4 DiscordInviteTint(Vector4 normal) => communities.DiscordInviteTint(normal);
    public Action<bool>? SetHealthHudVisible { get; set; }
    public Action<bool>? SetCoinHudVisible { get; set; }
    public Action<bool>? SetFavoriteEventsVisible { get; set; }
    public Action<bool>? SetLauncherVisible { get; set; }
    internal Action? CheckForPluginUpdates { set => communities.CheckForPluginUpdates = value; }
    public Action? OpenTrade { get; set; }
    public Action<bool>? SetTradeRequest { get; set; }
    public void DrawTradeRequest() => communities.DrawTradeRequestWindow();
    public void DrawTrade() => communities.DrawTradeWindow();
    public void TradeOpened() => communities.TradeWindowOpened();
    public void TradeClosed() => communities.TradeWindowClosed();
    public Action? OpenCreateCommunity { get; set; }
    public Action? CloseCreateCommunity { get; set; }
    public bool CanDrawCommunityForms => communities.CanDrawCommunityForms;
    public void DrawCreateCommunity() => communities.DrawCreateCommunity();
    public void DrawCompact() => communities.Draw(ProductServer.Origin, compactMode: true);
    public override void Draw() => communities.Draw(ProductServer.Origin);
    public void ClearFeedback() => communities.WindowOpened();
    public override void OnOpen() => ClearFeedback();
    public void SelectTarget(CharacterTarget target) => communities.SelectTradeTarget(target);
    public bool CanOfferPrivatePermit => communities.CanOfferPrivatePermit;
    public void OpenPrivatePermit(CharacterTarget target) => communities.OpenPrivatePermit(target);
    public void InspectCharacter(CharacterTarget target) => communities.InspectCharacter(target);
    public void DrawInspection() => communities.DrawInspection();
    public void CloseInspection() => communities.CloseInspection();
    public bool CanOpenContextBilling => communities.CanOpenContextBilling;
    public bool OpenContextBilling(CharacterTarget target) => communities.OpenContextBilling(target);
    public void DrawContextBilling() => communities.DrawContextBilling();
    public void ClearContextBilling() => communities.ClearContextBilling();
    public void Dispose()
    {
        communities.EndHeightTest();
        communities.Dispose();
    }
}
