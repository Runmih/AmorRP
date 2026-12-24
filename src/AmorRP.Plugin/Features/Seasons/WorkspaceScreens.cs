using AmorRP.Plugin.Features.Shell;
using AmorRP.Plugin.Services.Identity;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private enum CommunityBrowserPage { Overview, Character, Members, Groups, Noticeboard, Events, Badges, Gathering }
    private CommunityBrowserPage? requestedCommunityPage;
    private bool requestedManagementMembers;
    public Action<WorkspaceKind>? OpenWorkspaceWindow { get; set; }
    private CommunityBrowserPage activeCommunityPage;
    public bool GroupsSelected => (requestedCommunityPage ?? activeCommunityPage) == CommunityBrowserPage.Groups;
    public void SelectGroupsPage() => requestedCommunityPage = CommunityBrowserPage.Groups;
    public bool CanOpenRecipeCreation => session != null && (CanDefinePotions || CanDefineCooking || CanDefineBlacksmith);
    public bool CanOpenCommunityManagement => CanCreateSeasons || CanSelectSeason || WorkspaceAccess.CommunityManagement(community, session?.Character.Id);
    private bool CanManageCommunityMembers => Owner || CanGeneralModerate || CanManageGameplay || CanCoins || CanGiveItemRewards || community?.MyCapabilities.Contains("inventory.remove") == true;

    public void OpenWorkspace(WorkspaceKind kind) => OpenWorkspaceWindow?.Invoke(kind);

    private void DrawWorkspace(WorkspaceKind kind)
    {
        if (kind == WorkspaceKind.Writing)
        {
            DrawSeasonState();
            DrawWritingLog();
            return;
        }
        if (kind == WorkspaceKind.Session)
        {
            DrawSeasonState();
            DrawPlaySession();
            return;
        }
        if (kind != WorkspaceKind.CommunityManagement)
            ImGui.TextColored(InventoryGold, WorkspaceWindow.Title(kind).ToUpperInvariant());
        if (kind == WorkspaceKind.CommunityManagement && (CanCreateSeasons || CanSelectSeason)) DrawSeasonManagementSelection();
        DrawSeasonState();
        if (community == null && kind != WorkspaceKind.Season)
        { if (kind == WorkspaceKind.CommunityManagement && CanOpenCommunityManagement) DrawCommunityManagementWorkspace(); else DrawNoSeason(); return; }
        var crafting = kind is WorkspaceKind.Crafting or WorkspaceKind.RecipeCreation;
        var scroll = crafting ? ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None;
        ImGui.BeginChild("WorkspaceContent", System.Numerics.Vector2.Zero, false, scroll);
        switch (kind)
        {
            case WorkspaceKind.Shop: DrawShop(); break;
            case WorkspaceKind.Crafting: DrawCraftingTabs(); break;
            case WorkspaceKind.RecipeCreation: DrawRecipeCreationTabs(); break;
            case WorkspaceKind.CommunityManagement:
                if (CanOpenCommunityManagement) DrawCommunityManagementWorkspace();
                else Wrapped("Season management requires an owner or a relevant delegated permission.");
                break;
            case WorkspaceKind.Season: DrawCommunityBrowser(); break;
        }
        ImGui.EndChild(); DrawSharedDialogsOnce();
    }

    private void DrawCommunityBrowser()
    {
        if (!ImGui.BeginTabBar("CommunityBrowserTabs", ImGuiTabBarFlags.FittingPolicyScroll)) return;
        foreach (var page in Enum.GetValues<CommunityBrowserPage>())
        {
            if (page == CommunityBrowserPage.Gathering && !CanGather) continue;
            var flags = requestedCommunityPage == page ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            if (!ImGui.BeginTabItem(page == CommunityBrowserPage.Gathering ? "Adventuring" : page.ToString(), flags)) continue;
            activeCommunityPage = page;
            if (requestedCommunityPage == page)
            {
                requestedCommunityPage = null;
                if (page is CommunityBrowserPage.Events or CommunityBrowserPage.Character) ImGui.SetScrollY(0);
            }
            if (page == CommunityBrowserPage.Events) DrawSeasonEvents();
            else if (community == null) DrawNoSeason();
            else
            {
                if (page != CommunityBrowserPage.Character) choosingClasses = false;
                switch (page)
                {
                    case CommunityBrowserPage.Overview:
                        DrawHomeOverview(); DrawOwnPermitNotice(); DrawOwnershipOffer(); break;
                    case CommunityBrowserPage.Character when choosingClasses:
                        if (ImGui.Button("Back to character")) choosingClasses = false;
                        if (classState == null) DrawRefreshState(classRefresh, "Classes");
                        else if (SeasonGameplayUnavailable) DrawSelectedClassCards(classState.Policy.Classes.Where(c => classState.Selected.Contains(c.Id)).ToArray());
                        else DrawClassSelection(classState);
                        break;
                    case CommunityBrowserPage.Character: DrawCharacterPage(); break;
                    case CommunityBrowserPage.Badges: DrawBadgeWorkspace(); break;
                    case CommunityBrowserPage.Gathering: DrawHunt(); break;
                    case CommunityBrowserPage.Members: DrawMembers(MemberView.Directory); break;
                    case CommunityBrowserPage.Groups: DrawCommunityGroups(); break;
                    case CommunityBrowserPage.Noticeboard: DrawNoticeboard(); break;
                }
            }
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawCommunityManagementWorkspace()
    {
        if (!ImGui.BeginTabBar("CommunityManagementTabs", ImGuiTabBarFlags.FittingPolicyScroll)) return;
        if ((CanCreateSeasons || CanSelectSeason || CanAnnounce || CanGeneralModerate) && ImGui.BeginTabItem("Season###Seasons"))
        {
            DrawSeasonAdministration();
            ImGui.EndTabItem();
        }
        if (CanGeneralModerate && ImGui.BeginTabItem("World guide"))
        {
            DrawWorldGuideEditor();
            ImGui.EndTabItem();
        }
        var membersFlags = requestedManagementMembers ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        if ((CanManageCommunityMembers || IsSeasonAdministrator) && ImGui.BeginTabItem("Members", membersFlags))
        {
            requestedManagementMembers = false;
            DrawMembers(MemberView.Management);
            ImGui.EndTabItem();
        }
        if (CanManageGroups && ImGui.BeginTabItem(Owner ? "Group access" : "Groups"))
        { DrawCommunityGroups(administration: true); ImGui.EndTabItem(); }
        var canManageBadges = (CanGeneralModerate || IsSeasonAdministrator) && community?.SeasonState == "active";
        if ((Owner || canManageBadges) && ImGui.BeginTabItem("Gameplay"))
        {
            if (Owner)
            {
                if (ImGui.CollapsingHeader("Global Moodles"))
                {
                    DrawOwnershipEffect();
                }
                if (ImGui.CollapsingHeader("Death and revival")) DrawDeathSettings();
                if (ImGui.CollapsingHeader("Character settings")) DrawStatPointSettings();
                if (ImGui.CollapsingHeader("Writing allowance")) DrawWritingAllowance();
            }
            if (canManageBadges && ImGui.CollapsingHeader("Badges", Owner ? ImGuiTreeNodeFlags.None : ImGuiTreeNodeFlags.DefaultOpen))
                DrawBadgeSettings();
            ImGui.EndTabItem();
        }
        if (Owner && ImGui.BeginTabItem("Adventuring"))
        {
            DrawHuntingManagement();
            ImGui.EndTabItem();
        }
        if (Owner && ImGui.BeginTabItem("Session"))
        {
            if (ImGui.BeginTabBar("SessionLibrary"))
            {
                if (ImGui.BeginTabItem("Enemies")) { DrawEnemyLibrary(); ImGui.EndTabItem(); }
                if (ImGui.BeginTabItem("Terrain")) { DrawTerrainLibrary(); ImGui.EndTabItem(); }
                ImGui.EndTabBar();
            }
            ImGui.EndTabItem();
        }
        if (Owner && ImGui.BeginTabItem("Classes"))
        {
            DrawClassPolicy();
            ImGui.EndTabItem();
        }
        if (Owner && ImGui.BeginTabItem("Status Effects"))
        {
            DrawStatusEffects();
            ImGui.EndTabItem();
        }
        if (Owner && ImGui.BeginTabItem("Skills & Spells"))
        {
            DrawSkillLibrary();
            ImGui.EndTabItem();
        }
        if (CanGeneralModerate && ImGui.BeginTabItem("Economy"))
        {
            LoadHomeDrafts();
            BeginContentCard("EconomyCurrency", "Currency");
            DrawCurrencyNameEditor();
            if (Owner) DrawCurrencyIconEditor();
            EndContentCard();
            if (Owner)
            {
                ImGui.Spacing();
                DrawSectionHeading("Billing");
                DrawBillingPolicy();
                ImGui.Spacing();
                DrawSectionHeading("Discord rewards");
                DrawDiscordPolicy();
            }
            ImGui.EndTabItem();
        }
        if (IsSeasonAdministrator && ImGui.BeginTabItem("Testing"))
        {
            if (ImGui.BeginTabBar("TestingPages"))
            {
                if (ImGui.BeginTabItem("Death modes")) { DrawHellTest(); ImGui.EndTabItem(); }
                if (ImGui.BeginTabItem("Tools"))
                {
                    if (ImGui.Button("Test onboarding")) StartOnboardingPreview();
                    DrawHeightTest();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("Rankings configuration")) { DrawRankingsDemo(true); ImGui.EndTabItem(); }
                if (ImGui.BeginTabItem("Rankings player view")) { DrawRankingsDemo(false); ImGui.EndTabItem(); }
                ImGui.EndTabBar();
            }
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawSeasonAdministration()
    {
        var profile = community != null && CanGeneralModerate;
        var announcements = community != null && CanAnnounce;
        if (profile && announcements && ImGui.GetContentRegionAvail().X >= 40 * ImGui.GetFontSize())
        {
            if (ImGui.BeginTable("SeasonAdministration", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.BordersInnerV))
            {
                ImGui.TableNextColumn();
                DrawSeasonAdministrationProfile();
                ImGui.TableNextColumn();
                DrawAnnouncements();
                ImGui.EndTable();
            }
        }
        else
        {
            if (profile) DrawSeasonAdministrationProfile();
            if (announcements) DrawAnnouncements();
        }
        if (!CanCreateSeasons && !CanSelectSeason) return;
        ImGui.Spacing();
        DrawSectionHeading("Season list");
        DrawSeasonManagement();
    }

    private void DrawSeasonAdministrationProfile()
    {
        DrawSectionHeading("Profile");
        DrawHomeProfile();
        if (Owner) DrawDiscordInviteEditor();
        DrawOwnershipCancellation();
    }
}
