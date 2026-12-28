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
    public bool CanOpenRecipeCreation => session != null && (CanDefinePotions || CanDefineCooking || CanDefineBlacksmith || CanEdit("other.edit") || CanEdit("tomes.edit"));
    public bool CanOpenCommunityManagement => CanCreateSeasons || CanSelectSeason || WorkspaceAccess.CommunityManagement(community, session?.Character.Id);
    private bool CanManageCommunityMembers => Owner || CanNominatePermit || CanEdit("combat.health") || CanEdit("crafting.bonuses") || CanCoins || CanGiveItemRewards || community?.MyCapabilities.Contains("inventory.remove") == true;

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
        if (kind != WorkspaceKind.CommunityManagement && (kind != WorkspaceKind.Season || !LauncherDock.IsHorizontal(InterfaceSettings.HubNavigationEdge)))
            ImGui.TextColored(InventoryGold, WorkspaceWindow.Title(kind).ToUpperInvariant());
        if (kind == WorkspaceKind.Season && !LauncherDock.IsHorizontal(InterfaceSettings.HubNavigationEdge)) DrawWorldHeader(ImGui.GetFrameHeight());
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
                if (choosingClasses && (page != CommunityBrowserPage.Character || SeasonGameplayUnavailable)) CloseClassPicker();
                switch (page)
                {
                    case CommunityBrowserPage.Overview:
                        DrawHomeOverview(); DrawOwnPermitNotice(); DrawOwnershipOffer(); break;
                    case CommunityBrowserPage.Character when choosingClasses:
                        if (classState == null) CloseClassPicker();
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

    private const string DeathManagementPage = "Death & revival";
    private string managementPage = "Overview";

    private void DrawCommunityManagementWorkspace()
    {
        var pages = new List<(string Group, string Name, Action Draw)>();
        void Add(string group, string name, bool allowed, Action draw)
        {
            if (allowed) pages.Add((group, name, draw));
        }
        Add("Season", "Overview", CanCreateSeasons || CanSelectSeason || CanGeneralModerate, DrawSeasonAdministration);
        Add("Season", "World guide", CanGeneralModerate, DrawWorldGuideEditor);
        Add("Season", "Announcements", community != null && CanAnnounce, () => DrawAnnouncements());
        Add("Community", "Members", CanManageCommunityMembers || IsSeasonAdministrator, () => DrawMembers(MemberView.Management));
        Add("Community", Owner ? "Group access" : "Groups", CanManageGroups, () => DrawCommunityGroups(administration: true));
        Add("Community", "GM rewards", CanGiveItemRewards, () => DrawMembers(MemberView.Management, rewardsOnly: true));
        Add("Community", "Badges", (CanEdit("badges.manage") || IsSeasonAdministrator) && community?.SeasonState == "active", DrawBadgeSettings);
        Add("Rules", "Character & combat", Owner, DrawStatPointSettings);
        Add("Rules", DeathManagementPage, Owner, DrawDeathSettings);
        Add("Rules", "Global Moodles", Owner, DrawOwnershipEffect);
        Add("Rules", "Adventuring", Owner, DrawHuntingManagement);
        Add("Libraries", "Classes", CanEdit("classes.edit"), DrawClassPolicy);
        Add("Libraries", "Skills & spells", CanEdit("skills.edit") || CanEdit("spells.edit"), DrawSkillLibrary);
        Add("Libraries", "Status effects", CanEdit("effects.edit"), DrawStatusEffects);
        Add("Libraries", "Recipes & items", CanOpenRecipeCreation && community != null, DrawRecipeCreationTabs);
        Add("Session", "Enemies", CanEdit("enemies.edit"), DrawEnemyLibrary);
        Add("Session", "Terrain", CanEdit("terrain.edit"), DrawTerrainLibrary);
        Add("Economy", Owner ? "Currency & shop" : "Currency", CanEdit("currency.settings"), DrawManagementCurrency);
        Add("Economy", "Writing & billing", Owner, DrawManagementWriting);
        Add("Economy", "Discord rewards", Owner, () => { LoadHomeDrafts(); DrawDiscordPolicy(); });
        Add("Developer", "Testing", IsSeasonAdministrator, DrawManagementTesting);
        if (pages.Count == 0) { DrawNoSeason(); return; }
        if (requestedManagementMembers)
        {
            managementPage = "Members";
            requestedManagementMembers = false;
        }
        if (!pages.Exists(p => p.Name == managementPage)) managementPage = pages[0].Name;

        var font = ImGui.GetFontSize();
        var narrow = ImGui.GetContentRegionAvail().X < 41 * font;
        if (narrow) ImGui.SetNextItemWidth(-1);
        var visible = narrow ? ImGui.BeginCombo("##ManagementPage", managementPage) :
            ImGui.BeginChild("ManagementNavigation", new(12 * font, 0), true);
        if (visible)
        {
            string? last = null;
            foreach (var page in pages)
            {
                if (last != page.Group)
                {
                    if (last != null) ImGui.Spacing();
                    DrawSectionHeading(page.Group.ToUpperInvariant());
                    last = page.Group;
                }
                if (ImGui.Selectable(page.Name, managementPage == page.Name))
                    managementPage = page.Name;
            }
        }
        if (narrow) { if (visible) ImGui.EndCombo(); }
        else { ImGui.EndChild(); ImGui.SameLine(); }

        var selectedPage = pages.First(p => p.Name == managementPage);
        if (ImGui.BeginChild("ManagementContent", new(0, 0)))
        {
            ImGui.TextDisabled(selectedPage.Group);
            DrawSectionHeading(selectedPage.Name);
            if (ImGui.BeginChild("ManagementPage###Management_" + managementPage, new(0, 0)))
                selectedPage.Draw();
            ImGui.EndChild();
        }
        ImGui.EndChild();
    }

    private void DrawManagementCurrency()
    {
        LoadHomeDrafts();
        BeginContentCard("EconomyCurrency", "Currency");
        DrawCurrencyNameEditor();
        if (Owner) DrawCurrencyIconEditor();
        EndContentCard();
        if (Owner) DrawShop(management: true);
    }

    private void DrawManagementWriting()
    {
        LoadHomeDrafts();
        BeginContentCard("WritingSettings", "Writing");
        DrawWritingAllowance();
        EndContentCard();
        DrawSectionHeading("Billing");
        DrawBillingPolicy();
    }

    private void DrawManagementTesting()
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
    }

    private void DrawSeasonAdministration()
    {
        if (community != null && CanGeneralModerate) DrawSeasonAdministrationProfile();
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
