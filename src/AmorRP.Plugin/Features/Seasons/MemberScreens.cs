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
    private Member? SelectedMember => members.FirstOrDefault(x => x.Character.Id == memberSelection);
    private void SelectMember(Member row)
    {
        if (!members.Any(x => x.Character.Id == row.Character.Id)) members = [..members, row];
        inspectorRefresh.Reset();
        memberSelection = row.Character.Id; memberDraftEtag = row.Etag;
        ResetCreationPermissionEditor();
        LoadMemberCraftingLimits(row, row.CraftingLimits ?? new MemberCraftingLimits());
        LoadPersonalNote(row);
        LoadPermissions(row);
        staffHp = CombatRules.StartingHitPoints;
        reason = itemRemovalReason = delta = ""; removeItemsConfirmed = false;
        memberHoldings = []; memberInventoryFor = memberInventoryRequestedFor = memberHoldingSelection = null;
        ClearMemberBalance();
    }
    private void DrawMembers(MemberView view = MemberView.Directory, bool rewardsOnly = false)
    {
        if (CanNominatePermit) ReadPermitShop();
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
        ImGui.TableSetupColumn("Members", ImGuiTableColumnFlags.WidthStretch, view == MemberView.Management ? .27f : .38f); if (!narrow) ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthStretch, view == MemberView.Management ? .73f : .62f);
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
            if (view == MemberView.Directory) ImGui.TextUnformatted(target.Character.DisplayName);
            if (view == MemberView.Directory && listed?.Availability is { } info)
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
            if (permitShop?.Policy.Enabled == true && view == MemberView.Directory && CanNominatePermit && target.Status == "active" && ActionButton("List on Slave shop")) NominatePermit(target);
            if (view == MemberView.Directory && (CanManageCommunityMembers || IsSeasonAdministrator) && ImGui.Button("Manage this member"))
            { requestedManagementMembers = true; OpenWorkspaceWindow?.Invoke(WorkspaceKind.CommunityManagement); }
            if (view == MemberView.Management) DrawMemberTools(target);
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
        return personalNote != savedPersonalNote || !permissionDraft.SetEquals(savedPermissions)
            || (craftingLimitsTarget == (community!.Id, current.Character.Id) && craftingLimitsDraft != savedCraftingLimits)
            || delta.Length > 0 || reason.Length > 0 || itemRemovalReason.Length > 0;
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
