using System.Numerics;
using AmorRP.Contracts.Auth;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Core.Combat;
using AmorRP.Plugin.Features.Shell;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private enum MemberView { Directory, Management }
    private Guid? pendingMemberSelection;
    private string memberSearch = "", appliedMemberSearch = "";
    private bool grantDraftPreview;
    private readonly HashSet<string> blockedGameplayGrants = [];
    private Member? SelectedMember => members.FirstOrDefault(x => x.Character.Id == memberSelection);
    private void SelectMember(Member row)
    {
        if (!members.Any(x => x.Character.Id == row.Character.Id)) members = [..members, row];
        inspectorRefresh.Reset();
        memberSelection = row.Character.Id; memberDraftEtag = row.Etag;
        ResetCreationPermissionEditor();
        LoadMemberCraftingLimits(row, row.CraftingLimits ?? new MemberCraftingLimits());
        LoadPersonalNote(row);
        blockedGameplayGrants.Clear();
        blockedGameplayGrants.UnionWith(row.BlockedGameplayGrants ?? []);
        grantGathering = row.Capabilities.Contains(CraftingTypes.GatherPermission);
        grantBlacksmithing = row.Capabilities.Contains(CraftingTypes.BlacksmithPermission);
        grantBlacksmithDefinitions = row.Capabilities.Contains(CraftingTypes.BlacksmithRecipePermission);
        combatAllowed = !row.CombatRestricted;
        staffHp = CombatRules.StartingHitPoints;
        grantCooking = row.Capabilities.Contains("items.cooking.create"); grantCookingDefinitions = row.Capabilities.Contains("items.cooking.define");
        grantGameMaster = row.Capabilities.Contains(AmorRP.Contracts.Inventory.ItemReward.Permission);
        grantPermitListings = row.Capabilities.Contains(ManagePermitListings);
        grantGroupCreation = row.Capabilities.Contains("groups.create"); grantGroupManagement = row.Capabilities.Contains("groups.manage");
        grantDraftPreview = row.Capabilities.Contains(SeasonCapabilities.PreviewDraft);
        grantGeneralModeration = row.Capabilities.Contains("season.moderate"); grantAnnouncements = row.Capabilities.Contains("announcements.manage"); grantGameplayPermissions = row.Capabilities.Contains("members.gameplay.manage");
        grantCoins = row.Capabilities.Contains("currency.manage"); grantPotions = row.Capabilities.Contains("items.potion.create"); grantRemoval = row.Capabilities.Contains("inventory.remove"); tradingAllowed = !row.TradingRestricted; grantDefinitions = row.Capabilities.Contains("items.potion.define");
        reason = itemRemovalReason = delta = ""; removeItemsConfirmed = false;
        memberHoldings = []; memberInventoryFor = memberInventoryRequestedFor = memberHoldingSelection = null; memberHoldingCursor = null;
        ClearMemberBalance();
    }
    private void DrawMembers(MemberView view = MemberView.Directory, bool rewardsOnly = false)
    {
        var globalRoster = community == null && view == MemberView.Management && IsSeasonAdministrator;
        if (community == null && !globalRoster) { DrawNoSeason(); return; }
        if (globalRoster) ReadCreationRoster();
        else
        {
            ReadDirectory();
            if (view == MemberView.Directory) DrawAvailabilityButton();
        }
        var narrow = ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize("Character description and private notes").X * 1.7f;
        if (!ImGui.BeginTable("MemberLayout", narrow ? 1 : 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupColumn("Members", ImGuiTableColumnFlags.WidthStretch, .38f); if (!narrow) ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthStretch, .62f);
        ImGui.TableNextColumn(); ImGui.BeginChild("MemberRoster", new(0, narrow ? ImGui.GetTextLineHeightWithSpacing() * 9 : 0), true);
        UiIcons.SearchLabel();
        ImGui.SetNextItemWidth(Math.Max(70, ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() * 1.6f));
        var searchNow = ImGui.InputTextWithHint("##MemberSearch", "Search members…", ref memberSearch, 201, ImGuiInputTextFlags.EnterReturnsTrue);
        if (searchNow || ImGui.IsItemDeactivatedAfterEdit()) SearchRoster();
        ImGui.SameLine();
        ImGui.BeginDisabled(memberSearch.Length == 0 && appliedMemberSearch.Length == 0);
        if (UiIcons.ClearButton("Clear member search")) { memberSearch = ""; SearchRoster(); }
        ImGui.EndDisabled();
        Guid? clicked = null;
        if (globalRoster)
        {
            if (ImGui.BeginTable("MemberRows", 1, ListRows))
            {
                foreach (var item in creationRoster.Items)
                {
                    var row = item.Character;
                    ImGui.TableNextColumn();
                    if (SelectListRow(row.DisplayName + "###Member" + row.Id, memberSelection == row.Id))
                        clicked = row.Id;
                }
                ImGui.EndTable();
            }
            if (creationRoster.NextCursor != null && ActionButton("More members", mutation: false)) SearchRoster(more: true);
        }
        else clicked = DrawDirectory(view);
        if (clicked is { } selectedCharacter) RequestMemberSelection(selectedCharacter);
        DrawMemberSwitchDialog();
        ImGui.EndChild(); ImGui.TableNextColumn(); ImGui.BeginChild("SelectedMember", Vector2.Zero, true); ImGui.PushItemWidth(-1);
        var target = SelectedMember;
        var listed = directory.FirstOrDefault(x => x.Id == memberSelection);
        if (view == MemberView.Directory && (target?.Status != "active" || listed == null || listed.State == "inactive"
            || availableOnly && listed.State != "available")) target = null;
        if (rewardsOnly)
        {
            if (target?.Status == "active" && CanGiveItemRewards)
            {
                ImGui.TextUnformatted(target.Character.DisplayName);
                DrawItemReward(target);
            }
            else Wrapped("Select an active member to send an item.");
        }
        else if (target == null)
        {
            if (globalRoster && globalRosterSelection is { } character)
            {
                ImGui.TextUnformatted(character.DisplayName);
                DrawCommunityPermissions(character, null);
            }
            else Wrapped("Select a member on the left. Their available actions appear here.");
        }
        else
        {
            ImGui.TextUnformatted(target.Character.DisplayName);
            if (listed?.Availability is { } info)
            {
                BeginContentCard("MemberAvailability", null);
                ImGui.PushTextWrapPos();
                DrawAvailabilityText(info);
                ImGui.PopTextWrapPos();
                EndContentCard();
            }
            if (view != MemberView.Management)
            {
                if (target.Description.Length > 0) Wrapped(target.Description);
                if (!SeasonGameplayUnavailable && target.Status == "active" && target.Character.Id != session!.Character.Id && !target.TradingRestricted && !community!.MyTradingRestricted && ImGui.Button("Trade with this member"))
                { if (BeginTradeRequest()) SendTradeRequest(target); }
                DrawMemberBadges(target.Character.Id);
                DrawPersonalNote(target);
            }
            if (CanNominatePermit && target.Status == "active" && ActionButton("List on Slave shop")) NominatePermit(target);
            if (view == MemberView.Directory && (CanManageCommunityMembers || IsSeasonAdministrator) && ImGui.Button("Manage this member"))
            { requestedManagementMembers = true; OpenWorkspaceWindow?.Invoke(WorkspaceKind.CommunityManagement); }
            if (view != MemberView.Directory && CanManageGameplay && target.Status == "active")
            {
                if (target.IsOwner)
                {
                    ImGui.Separator(); ImGui.TextUnformatted("Gameplay permissions");
                    ImGui.TextDisabled("Season owner — all permissions enabled.");
                }
                else DrawMemberAuthorizations(target);
            }
            if (view == MemberView.Management && CanManageGameplay && target.Status == "active" && (!target.IsOwner || Owner))
                DrawMemberCraftingLimits(target);
            if (view == MemberView.Management && CanGiveItemRewards && target.Status == "active") DrawItemReward(target);
            if (view == MemberView.Management && CanGeneralModerate && target.Status == "active") DrawCombatHealthAdmin(target);
            if (view == MemberView.Management && (IsSeasonAdministrator || Owner && target.Status == "active" && !target.IsOwner))
                DrawCommunityPermissions(target.Character, Owner && target.Status == "active" && !target.IsOwner ? target : null);
            if (view != MemberView.Directory && CanCoins && target.Status == "active")
            {
                EnsureMemberBalance(target);
                if (ImGui.CollapsingHeader("Currency")) DrawMemberCurrency(target);
            }
            if (view != MemberView.Directory && (Owner || community!.MyCapabilities.Contains("inventory.remove")) && ImGui.CollapsingHeader("Manage items")) DrawMemberInventory(target);
            if (view != MemberView.Directory && Owner && !target.IsOwner && ImGui.CollapsingHeader("Ownership")) DrawMemberOwnershipTransfer(target);
        }
        ImGui.PopItemWidth(); ImGui.EndChild(); ImGui.EndTable();

        void SearchRoster(bool more = false)
        {
            if (globalRoster) ReadCreationRoster(search: true, more: more);
            else appliedMemberSearch = memberSearch.Trim();
        }
    }
    private bool HasMemberDrafts()
    {
        if (creationPermissionDraft.HasValue) return true;
        var current = SelectedMember;
        if (current == null) return false;
        var caps = current.Capabilities;
        return !blockedGameplayGrants.SetEquals(current.BlockedGameplayGrants ?? []) || personalNote != savedPersonalNote
            || (craftingLimitsTarget == (community!.Id, current.Character.Id) && craftingLimitsDraft != savedCraftingLimits)
            || delta.Length > 0 || reason.Length > 0 || itemRemovalReason.Length > 0
            || tradingAllowed == current.TradingRestricted || grantCoins != caps.Contains("currency.manage")
            || grantGathering != caps.Contains(CraftingTypes.GatherPermission)
            || grantBlacksmithing != caps.Contains(CraftingTypes.BlacksmithPermission)
            || grantBlacksmithDefinitions != caps.Contains(CraftingTypes.BlacksmithRecipePermission)
            || combatAllowed == current.CombatRestricted
            || grantPotions != caps.Contains("items.potion.create") || grantCooking != caps.Contains("items.cooking.create")
            || grantDefinitions != caps.Contains("items.potion.define") || grantCookingDefinitions != caps.Contains("items.cooking.define")
            || grantRemoval != caps.Contains("inventory.remove") || grantGeneralModeration != caps.Contains("season.moderate")
            || grantAnnouncements != caps.Contains("announcements.manage") || grantGameplayPermissions != caps.Contains("members.gameplay.manage")
            || grantPermitListings != caps.Contains(ManagePermitListings)
            || grantGameMaster != caps.Contains(AmorRP.Contracts.Inventory.ItemReward.Permission)
            || grantDraftPreview != caps.Contains(SeasonCapabilities.PreviewDraft)
            || grantGroupCreation != caps.Contains("groups.create") || grantGroupManagement != caps.Contains("groups.manage");
    }
    private void RequestMemberSelection(Guid characterId)
    {
        if (memberSelection == characterId) return;
        if (!HasMemberDrafts()) { SelectRosterCharacter(characterId); return; }
        pendingMemberSelection = characterId; ImGui.OpenPopup("Switch member and discard drafts?");
    }

    private void SelectRosterCharacter(Guid characterId)
    {
        if (community == null)
        {
            memberSelection = characterId;
            globalRosterSelection = creationRoster.Items.FirstOrDefault(row => row.Character.Id == characterId)?.Character;
            ResetCreationPermissionEditor();
        }
        else if (members.FirstOrDefault(row => row.Character.Id == characterId) is { } member)
            SelectMember(member);
        else if (session is { } actor && origin is { } uri)
        {
            var id = community.Id;
            Start(async ct =>
            {
                var loaded = await client.GetAsync<Member>(uri, $"api/v2/seasons/{id}/members/{characterId}", actor.AccessToken, ct);
                return () => { if (community?.Id == id) SelectMember(loaded); };
            }, "Loading member…");
        }
    }
    private void DrawMemberSwitchDialog()
    {
        if (!ImGui.BeginPopupModal("Switch member and discard drafts?", ImGuiWindowFlags.AlwaysAutoResize)) return;
        Wrapped("You have unfinished member changes or private notes. Switching will discard those drafts.");
        if (ImGui.Button("Discard drafts and switch"))
        {
            if (pendingMemberSelection is { } next) SelectRosterCharacter(next);
            pendingMemberSelection = null; ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine(); if (ImGui.Button("Keep editing")) { pendingMemberSelection = null; ImGui.CloseCurrentPopup(); }
        ImGui.EndPopup();
    }
    private void DrawMemberAuthorizations(Member target)
    {
        if (community == null) return;
        ImGui.Separator(); ImGui.TextUnformatted("Gameplay permissions");
        DrawPermissionConflict(target);
        ImGui.Checkbox("Trading", ref tradingAllowed);
        ImGui.Checkbox("Combat attacks", ref combatAllowed);
        ImGui.Checkbox("Craft Alchemy Items", ref grantPotions);
        ImGui.Checkbox("Craft Cooking Items", ref grantCooking);
        ImGui.Checkbox("Adventuring", ref grantGathering);
        ImGui.Checkbox("Blacksmithing", ref grantBlacksmithing);
        if (ImGui.CollapsingHeader("Gameplay restrictions"))
        {
            foreach (var grant in CraftingTypes.ClassGameplayGrants)
            {
                var blocked = blockedGameplayGrants.Contains(grant);
                if (!ImGui.Checkbox("Block " + ClassGrantName(grant), ref blocked)) continue;
                if (blocked) blockedGameplayGrants.Add(grant);
                else blockedGameplayGrants.Remove(grant);
            }
        }
        ImGui.BeginDisabled(memberDraftEtag != target.Etag);
        if (ActionButton("Save permissions"))
        {
            // Preserve moderator grants; this form only changes gameplay actions.
            var actions = target.Capabilities.Where(x => x is not ("items.potion.create" or "items.cooking.create" or CraftingTypes.GatherPermission or CraftingTypes.BlacksmithPermission)).ToList();
            if (grantPotions) actions.Add("items.potion.create");
            if (grantCooking) actions.Add("items.cooking.create");
            if (grantGathering) actions.Add(CraftingTypes.GatherPermission);
            if (grantBlacksmithing) actions.Add(CraftingTypes.BlacksmithPermission);
            SaveMemberPermissions(target, new MemberCapabilities(actions.ToArray(), tradingAllowed, combatAllowed, blockedGameplayGrants.Order().ToArray()));
        }
        ImGui.EndDisabled(); DrawAuthorizationFeedback(target);
    }
    private void DrawPermissionConflict(Member target)
    {
        if (memberDraftEtag == target.Etag) return;
        Wrapped("Permissions changed. Reload before saving.");
        if (ActionButton("Reload permissions", mutation: false)) ReloadSavedPermissions(target);
    }
    private void SaveMemberPermissions(Member target, MemberCapabilities permissions)
    {
        authorizationResultFor = target.Character.Id; authorizationResult = "Saving permissions…"; authorizationDiagnostic = "";
        Mutate("PUT", $"api/v2/seasons/{community!.Id}/members/{target.Character.Id}/capabilities", permissions, memberDraftEtag ?? target.Etag);
    }
    private void DrawCommunityPermissions(Character character, Member? target)
    {
        if (!ImGui.CollapsingHeader("Season permissions")) return;
        if (IsSeasonAdministrator) DrawCreationPermission(character);
        if (target == null) return;
        if (IsSeasonAdministrator) ImGui.Separator();
        DrawPermissionConflict(target);
        ImGui.TextUnformatted("Moderation");
        if (DraftPreview)
        {
            ImGui.Checkbox("Preview draft season", ref grantDraftPreview);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Allows this character to open this draft. Their other permissions control what they can edit.");
        }
        ImGui.Checkbox("General Moderation", ref grantGeneralModeration);
        ImGui.Checkbox("Manage Gameplay Permissions", ref grantGameplayPermissions);
        ImGui.Checkbox("Create Announcements", ref grantAnnouncements);
        ImGui.Checkbox("Manage Slave listings", ref grantPermitListings);
        ImGui.Checkbox("GM item rewards", ref grantGameMaster);

        ImGui.Separator(); ImGui.TextUnformatted("Recipe creation");
        ImGui.Checkbox("Create Alchemy Recipes", ref grantDefinitions);
        ImGui.Checkbox("Create Cooking Recipes", ref grantCookingDefinitions);
        ImGui.Checkbox("Create Blacksmithing Recipes", ref grantBlacksmithDefinitions);
        ImGui.Separator(); ImGui.TextUnformatted("Group administration");
        ImGui.Checkbox("Create Groups", ref grantGroupCreation);
        ImGui.Checkbox("Manage Groups", ref grantGroupManagement);
        ImGui.Separator(); ImGui.TextUnformatted("Economy");
        ImGui.Checkbox("Manage currency", ref grantCoins);
        ImGui.Checkbox("Remove other members' items", ref grantRemoval);
        ImGui.BeginDisabled(memberDraftEtag != target.Etag);
        if (ActionButton("Save moderator permissions"))
        {
            // Do not silently save or discard an unfinished gameplay draft.
            var actions = target.Capabilities.Where(x => x is not ("currency.manage" or "inventory.remove" or "items.potion.define" or "season.moderate" or "announcements.manage" or "members.gameplay.manage" or "groups.create" or "groups.manage" or "items.cooking.define" or CraftingTypes.BlacksmithRecipePermission or ManagePermitListings or AmorRP.Contracts.Inventory.ItemReward.Permission)).ToList();
            if (DraftPreview)
            {
                actions.Remove(SeasonCapabilities.PreviewDraft);
                if (grantDraftPreview) actions.Add(SeasonCapabilities.PreviewDraft);
            }
            if (grantGameMaster) actions.Add(AmorRP.Contracts.Inventory.ItemReward.Permission);
            if (grantPermitListings) actions.Add(ManagePermitListings);
            if (grantGroupCreation) actions.Add("groups.create");
            if (grantGroupManagement) actions.Add("groups.manage");
            if (grantGeneralModeration) actions.Add("season.moderate");
            if (grantGameplayPermissions) actions.Add("members.gameplay.manage");
            if (grantAnnouncements) actions.Add("announcements.manage");
            if (grantCoins) actions.Add("currency.manage");
            if (grantRemoval) actions.Add("inventory.remove");
            if (grantDefinitions) actions.Add("items.potion.define");
            if (grantCookingDefinitions) actions.Add("items.cooking.define");
            if (grantBlacksmithDefinitions) actions.Add(CraftingTypes.BlacksmithRecipePermission);
            SaveMemberPermissions(target, new MemberCapabilities(actions.ToArray()));
        }
        ImGui.EndDisabled();
    }
    private void DrawMemberOwnershipTransfer(Member target)
    {
        if (community != null && ShiftMemberButton("Propose ownership transfer"))
            Mutate("POST", $"api/v2/seasons/{community.Id}/ownership-transfers", new OwnershipProposal(target.Character.Id));
    }
    private bool ShiftMemberButton(string label, bool valid = true)
    {
        ImGui.BeginDisabled(!ImGui.GetIO().KeyShift || !valid);
        var clicked = ActionButton(label);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(valid ? "Hold Shift to enable this button." : "Enter a reason (1–500 characters), then hold Shift to enable this button.");
        return clicked;
    }
}
