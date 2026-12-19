using System.Globalization;
using System.Numerics;
using AmorRP.Contracts.Groups;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private enum GroupDetail { Description, Password, Settings, Announcements, Post, Member, Schedule, Notice, EditNotice, Treasury, Billing, Storage, Discord }
    private GroupDetail groupDetail;
    private GroupDetail? requestedGroupDetail;
    private bool confirmMemberRemoval;
    private bool discardProfileDraftOnDismiss;

    private void DrawGroupDashboard(Group group)
    {
        ImGui.PushID(group.Id.ToString());
        LoadGroupPrivate(group);

        var width = ImGui.GetContentRegionAvail().X;
        var font = ImGui.GetFontSize();
        var gap = ImGui.GetStyle().ItemSpacing;
        var line = ImGui.GetFrameHeightWithSpacing();
        var paired = width >= font * 31;
        var headerWidth = paired ? (width - gap.X) / 2 : 0;
        DrawGroupIdentityCard(group, headerWidth, line * 8.5f);
        if (paired) ImGui.SameLine();
        DrawGroupAnnouncementCard(group, headerWidth, line * 8.5f);

        var treasuryEnabled = group.EnabledFeatures?.Contains(GroupCapabilities.Treasury) == true;
        var hasTreasury = group.IsMember && treasuryEnabled;
        var canViewBills = CanGroupAction(group, GroupCapabilities.Billing) || CanGroupAction(group, GroupCapabilities.TreasuryRecords);
        var hasBilling = treasuryEnabled || group.IsTrusted;
        var wide = width >= font * 46;
        var cardWidth = wide ? (width - gap.X * 2) / 3 : headerWidth;
        var activityWidth = wide ? cardWidth * 2 + gap.X : 0;
        var cardHeight = line * 6.75f;
        DrawGroupMembersCard(group, wide ? cardWidth : 0, wide ? cardHeight * 2 + gap.Y : line * 9);
        if (wide) ImGui.SameLine();

        ImGui.BeginGroup();
        DrawGroupScheduleCard(group, hasTreasury ? cardWidth : activityWidth, cardHeight);
        if (hasTreasury)
        {
            if (paired) ImGui.SameLine();
            DrawGroupTreasuryCard(group, cardWidth, cardHeight);
        }
        DrawGroupNoticeCard(group, hasBilling ? cardWidth : activityWidth, cardHeight);
        if (hasBilling)
        {
            if (paired) ImGui.SameLine();
            DrawGroupBillingCard(group, cardWidth, cardHeight, canViewBills);
        }
        ImGui.EndGroup();

        if (CanGroupAction(group, GroupCapabilities.Storage) || CanGroupAction(group, GroupCapabilities.StorageWithdraw))
            GroupDetailButton("Group storage", GroupDetail.Storage);
        if (OwnSelectedGroup && group.EnabledFeatures?.Contains(GroupCapabilities.Discord) == true)
        {
            if (CanGroupAction(group, GroupCapabilities.Storage) || CanGroupAction(group, GroupCapabilities.StorageWithdraw))
                ContinueGroupButtons("Discord");
            GroupDetailButton("Discord", GroupDetail.Discord);
        }
        DrawGroupDetail(group, canViewBills);
        ImGui.PopID();
    }

    private void DrawGroupIdentityCard(Group group, float width, float height)
    {
        UiPanels.BeginSurface("GroupIdentity", new(width, height));
        ImGui.BeginGroup();
        DrawNestedGroupLogo(group, OwnSelectedGroup, 3.6f);
        ImGui.EndGroup();
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(group.Name);
        ImGui.PopStyleColor();
        ImGui.TextDisabled(group.JoinMode switch
        {
            "password" => "Password protected",
            "closed" => "Closed to new members",
            _ => "Open to members"
        });
        ImGui.EndGroup();
        ImGui.Separator();

        Wrapped(group.Description);
        if (CanGroupAction(group, GroupCapabilities.Profile))
        {
            GroupDetailButton("Edit description", GroupDetail.Description);
            if (group.JoinMode == "password")
            {
                ContinueGroupButtons("Change password");
                GroupDetailButton("Change password", GroupDetail.Password);
            }
            if (OwnSelectedGroup)
            {
                ContinueGroupButtons("Group settings");
                GroupDetailButton("Group settings", GroupDetail.Settings);
            }
        }
        UiPanels.EndSurface();
    }

    private void DrawGroupAnnouncementCard(Group group, float width, float height)
    {
        UiPanels.BeginSurface("GroupAnnouncements", new(width, height));
        DrawSectionHeading("Announcements");
        if (group.IsMember)
        {
            var announcements = groupPrivate?.Announcements;
            if (announcements?.FirstOrDefault() is { } latest) DrawGroupAnnouncement(latest);
            else ImGui.TextDisabled(announcements == null ? "Loading announcements…" : "No announcements yet.");
            if (announcements is { Length: > 1 }) GroupDetailButton("Past announcements", GroupDetail.Announcements);
            if (CanGroupAction(group, GroupCapabilities.Announcements))
            {
                if (announcements is { Length: > 1 }) ContinueGroupButtons("Post announcement");
                GroupDetailButton("Post announcement", GroupDetail.Post);
            }
        }
        else Wrapped("Join the group to read its announcements.");
        UiPanels.EndSurface();
    }

    private void DrawGroupMembersCard(Group group, float width, float height)
    {
        UiPanels.BeginSurface("GroupMembership", new(width, height), UiPanels.NoScroll);
        DrawSectionHeading("Members");
        if (!group.IsMember)
        {
            DrawGroupJoin(group);
            UiPanels.EndSurface();
            return;
        }

        var canLeave = !OwnSelectedGroup;
        var listHeight = canLeave ? -ImGui.GetFrameHeightWithSpacing() : 0;
        if (ImGui.BeginChild("GroupRoster", new(0, listHeight), false))
        {
            if (groupPrivate is { } roster)
            {
                if (ImGui.BeginTable("GroupMemberRows", 1, ListRows))
                {
                    ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                    foreach (var member in roster.Members)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        if (CanManageGroupMember(group, member))
                        {
                            if (SelectListRow(member.Name + "###staff" + member.CharacterId, groupStaffSelection == member.CharacterId))
                            {
                                if (groupStaffSelection != member.CharacterId) groupStaffDraft.Clear();
                                groupStaffSelection = member.CharacterId;
                                requestedGroupDetail = GroupDetail.Member;
                            }
                        }
                        else Wrapped(member.Name);
                        if (ImGui.IsItemHovered()) ImGui.SetTooltip(member.World);
                    }
                    ImGui.EndTable();
                }
                if (roster.NextCursor != null && ImGui.GetScrollMaxY() - ImGui.GetScrollY() < ImGui.GetTextLineHeight())
                    LoadGroupPrivate(group, more: true);
            }
            else ImGui.TextDisabled("Loading members…");
        }
        ImGui.EndChild();
        if (canLeave && ActionButton("Leave group")) Mutate("DELETE", GroupPath(group) + "/membership", null);
        UiPanels.EndSurface();
    }

    private bool CanManageGroupMember(Group group, GroupMember member) =>
        !member.IsOwner && member.CharacterId != session?.Character.Id && member.Etag != null
        && (OwnSelectedGroup || CanGroupAction(group, GroupCapabilities.RemoveMembers));

    private void DrawGroupScheduleCard(Group group, float width, float height)
    {
        UiPanels.BeginSurface("GroupSchedule", new(width, height));
        DrawSectionHeading("Schedule & events");
        GroupDetailButton("View schedule", GroupDetail.Schedule);
        var upcoming = hub.Events.FirstOrDefault(item => item.GroupId == group.Id && item.EndsAt > DateTimeOffset.UtcNow);
        if (upcoming != null)
        {
            Wrapped(upcoming.Title);
            Wrapped(FavoriteEventSchedule.CardRange(upcoming));
            Wrapped(upcoming.Location);
        }
        else Wrapped(hubRefresh.HasLoaded ? "No upcoming events." : "Loading events…");
        UiPanels.EndSurface();
    }

    private void DrawGroupNoticeCard(Group group, float width, float height)
    {
        UiPanels.BeginSurface("GroupNoticeCard", new(width, height));
        DrawSectionHeading("Noticeboard");
        var notice = hub.Notices.FirstOrDefault(item => item.GroupId == group.Id);
        if (notice != null) GroupDetailButton("View notice", GroupDetail.Notice);
        if (CanGroupAction(group, GroupCapabilities.Notice) && hubRefresh.HasLoaded)
        {
            var label = notice == null ? "Post notice" : "Edit notice";
            if (notice != null) ContinueGroupButtons(label);
            GroupDetailButton(label, GroupDetail.EditNotice);
        }
        if (notice != null) DrawGroupNotice(notice);
        else Wrapped(hubRefresh.HasLoaded ? "No current notice." : "Loading notice…");
        UiPanels.EndSurface();
    }

    private void DrawGroupTreasuryCard(Group group, float width, float height)
    {
        if (!Busy && connectionError.Length == 0) LoadTreasury(group);
        UiPanels.BeginSurface("GroupTreasuryCard", new(width, height));
        DrawSectionHeading("Treasury");
        GroupDetailButton("View treasury", GroupDetail.Treasury);
        if (treasuryBalance != null) Wrapped(treasuryBalance.Available + " " + community!.Currency.Name);
        else ImGui.TextDisabled("Loading balance…");
        UiPanels.EndSurface();
    }

    private void DrawGroupBillingCard(Group group, float width, float height, bool canViewBills)
    {
        UiPanels.BeginSurface("GroupBillingCard", new(width, height));
        DrawSectionHeading("Billing");
        GroupDetailButton(canViewBills ? "View bills" : "Billing preferences", GroupDetail.Billing);
        Wrapped(group.IsTrusted ? "Automatic billing trust is on" : "Automatic billing trust is off");
        UiPanels.EndSurface();
    }

    private void GroupDetailButton(string label, GroupDetail detail)
    {
        if (ImGui.Button(label)) requestedGroupDetail = detail;
    }

    private static void ContinueGroupButtons(string label) =>
        UiPanels.ContinueLine(ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2);

    private void DrawGroupDetail(Group group, bool canViewBills)
    {
        const string popupId = "###GroupDetail";
        if (discardProfileDraftOnDismiss && !ImGui.IsPopupOpen(popupId))
        {
            groupDraft.Load(group);
            discardProfileDraftOnDismiss = false;
        }
        if (requestedGroupDetail is { } requested)
        {
            requestedGroupDetail = null;
            groupDetail = requested;
            discardProfileDraftOnDismiss = requested is GroupDetail.Description or GroupDetail.Password or GroupDetail.Settings;
            if (discardProfileDraftOnDismiss) groupDraft.Load(group);
            confirmMemberRemoval = false;
            ImGui.OpenPopup(popupId);
        }

        var (width, maxHeight) = groupDetail switch
        {
            GroupDetail.Schedule => (29f, 18f),
            GroupDetail.Treasury or GroupDetail.Billing or GroupDetail.Storage => (34f, 25f),
            _ => (29f, 25f),
        };
        if (!UiPanels.BeginDismissiblePopup(popupId, width, maxHeight)) return;
        var member = groupPrivate?.Members.FirstOrDefault(item => item.CharacterId == groupStaffSelection);
        var title = groupDetail switch
        {
            GroupDetail.Description => "Edit description",
            GroupDetail.Password => "Change password",
            GroupDetail.Settings => "Group settings",
            GroupDetail.Announcements => "Past announcements",
            GroupDetail.Post => "Post announcement",
            GroupDetail.Member => member?.Name ?? "Group member",
            GroupDetail.Schedule => "Schedule & events",
            GroupDetail.Notice => "Group notice",
            GroupDetail.EditNotice => "Edit notice",
            GroupDetail.Treasury => "Treasury",
            GroupDetail.Billing => canViewBills ? "Billing" : "Billing preferences",
            GroupDetail.Storage => "Group storage",
            _ => "Discord",
        };
        if (UiPanels.HeadingButton(title, "Close", "CloseGroupDetail"))
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }
        ImGui.PushItemWidth(-1);

        switch (groupDetail)
        {
            case GroupDetail.Description when CanGroupAction(group, GroupCapabilities.Profile):
                DrawGroupDescriptionInput();
                if (SaveGroupProfile(group, "Save description"))
                {
                    discardProfileDraftOnDismiss = false;
                    ImGui.CloseCurrentPopup();
                }
                break;
            case GroupDetail.Password when CanGroupAction(group, GroupCapabilities.Profile) && group.JoinMode == "password":
                FieldLabel("New password");
                ImGui.InputText("##GroupPassword", ref groupDraft.Password, 65, ImGuiInputTextFlags.Password);
                if (SaveGroupProfile(group, "Save password", passwordRequired: true))
                {
                    discardProfileDraftOnDismiss = false;
                    ImGui.CloseCurrentPopup();
                }
                break;
            case GroupDetail.Settings when OwnSelectedGroup:
                DrawGroupSettings(group);
                DrawGroupDelete(group);
                break;
            case GroupDetail.Announcements when group.IsMember:
                DrawGroupAnnouncementArchive(group);
                break;
            case GroupDetail.Post when CanGroupAction(group, GroupCapabilities.Announcements):
                DrawGroupAnnouncementComposer(group);
                break;
            case GroupDetail.Member when member != null && CanManageGroupMember(group, member):
                if (OwnSelectedGroup) DrawGroupMemberPermissions(group, member);
                if (!confirmMemberRemoval)
                {
                    if (ActionButton("Kick member")) confirmMemberRemoval = true;
                }
                else
                {
                    Wrapped($"Remove {member.Name} from {group.Name}?");
                    if (ActionButton("Remove member"))
                    {
                        Mutate("DELETE", GroupPath(group) + "/members/" + member.CharacterId, null, member.Etag);
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.SameLine();
                    if (ImGui.Button("Cancel removal")) confirmMemberRemoval = false;
                }
                break;
            case GroupDetail.Schedule:
                if (CanGroupAction(group, GroupCapabilities.Billing))
                {
                    DrawSectionHeading("Staff schedule");
                    DrawGroupShifts(group);
                }
                DrawSectionHeading("Events");
                DrawGroupEvents(group);
                break;
            case GroupDetail.Notice:
                if (hub.Notices.FirstOrDefault(item => item.GroupId == group.Id) is { } notice) DrawGroupNotice(notice);
                else Wrapped("No current notice.");
                break;
            case GroupDetail.EditNotice when CanGroupAction(group, GroupCapabilities.Notice):
                DrawNoticeEditor(group);
                break;
            case GroupDetail.Treasury when group.IsMember && group.EnabledFeatures?.Contains(GroupCapabilities.Treasury) == true:
                DrawGroupTreasury(group);
                break;
            case GroupDetail.Billing:
                DrawTrust(group);
                if (canViewBills) DrawGroupBilling(group);
                break;
            case GroupDetail.Storage when CanGroupAction(group, GroupCapabilities.Storage) || CanGroupAction(group, GroupCapabilities.StorageWithdraw):
                DrawGroupStorage(group);
                break;
            case GroupDetail.Discord when OwnSelectedGroup && group.EnabledFeatures?.Contains(GroupCapabilities.Discord) == true:
                DrawDiscordGroup(group);
                break;
            default:
                if (groupDetail != GroupDetail.Member || groupPrivate != null) ImGui.CloseCurrentPopup();
                else ImGui.TextDisabled("Loading member…");
                break;
        }

        ImGui.PopItemWidth();
        ImGui.EndPopup();
    }

    private static void DrawGroupAnnouncement(GroupAnnouncement announcement)
    {
        ImGui.TextDisabled(announcement.PublishedAt.ToLocalTime().ToString("dd MMM yyyy · HH:mm", CultureInfo.CurrentCulture));
        Wrapped(announcement.Title);
        Wrapped(announcement.Message);
    }

    private static void DrawGroupNotice(GroupNotice notice)
    {
        Wrapped(notice.Title);
        Wrapped(notice.Message);
        if (notice.Reward.Length > 0) Wrapped("Offered reward · " + notice.Reward);
    }
}
