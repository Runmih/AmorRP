using Dalamud.Interface;
using System.Globalization;
using System.Numerics;
using AmorRP.Contracts.Groups;
using AmorRP.Contracts.Announcements;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private GroupHub hub = new([], []);
    private GroupPrivate? groupPrivate;
    private GroupAnnouncementPage? olderGroupAnnouncements;
    private Guid? privateRequestedFor, eventEditId;
    private int groupPrivateReadVersion;
    private string? requestedRosterCursor;
    private int eventEditVersion;
    private bool groupEventEditorOpen;
    private string groupJoinPassword = "";
    private string noticeTitle = "", noticeMessage = "", noticeReward = "";
    private Guid? noticeDraftFor;
    private int noticeDraftVersion;
    private string eventTitle = "", eventDescription = "", eventLocation = "", eventStart = "", eventEnd = "";
    private string groupAnnouncementTitle = "", groupAnnouncementMessage = "";
    private string GroupPath(AmorRP.Contracts.Groups.Group group) => $"api/v2/seasons/{group.CommunityId}/groups/{group.Id}";
    private void ClearGroupPrivate()
    {
        groupPrivateReadVersion++;
        groupPrivate = null;
        olderGroupAnnouncements = null;
        privateRequestedFor = null;
        requestedRosterCursor = null;
    }

    private void LoadGroupPrivate(Group group, bool more = false)
    {
        if (!group.IsMember || Busy || connectionError.Length > 0) return;
        var previous = more ? groupPrivate : null;
        var cursor = previous?.NextCursor;
        if (more ? cursor == null || requestedRosterCursor == cursor : privateRequestedFor == group.Id) return;
        if (more) requestedRosterCursor = cursor;
        else privateRequestedFor = group.Id;
        var version = ++groupPrivateReadVersion;
        var token = session!.AccessToken; var uri = origin!;
        Start(async ct =>
        {
            var content = await client.GetAsync<GroupPrivate>(uri, GroupPath(group) + "/private"
                + (cursor == null ? "" : "?cursor=" + Uri.EscapeDataString(cursor)), token, ct);
            return () =>
            {
                if (groupPrivateReadVersion != version || selectedGroupId != group.Id || community?.Id != group.CommunityId
                    || SelectedGroup?.IsMember != true) return;
                groupPrivate = previous == null ? content : content with
                {
                    Members = previous.Members.Concat(content.Members).DistinctBy(member => member.CharacterId).ToArray()
                };
                requestedRosterCursor = null;
            };
        }, "Loading group members and announcements…");
    }

    private void DrawGroupAnnouncementComposer(Group group)
    {
        FieldLabel("Title");
        LimitedInput("##GroupAnnouncementTitle", ref groupAnnouncementTitle, AnnouncementCreate.MaximumTitleCharacters);
        FieldLabel("Message");
        WrappedInput("##GroupAnnouncementMessage", ref groupAnnouncementMessage, 524288,
            new(-1, ImGui.GetTextLineHeightWithSpacing() * 4), maximumCharacters: AnnouncementCreate.MaximumBodyCharacters);
        ImGui.BeginDisabled(string.IsNullOrWhiteSpace(groupAnnouncementTitle) || string.IsNullOrWhiteSpace(groupAnnouncementMessage));
        if (ActionButton("Publish announcement"))
            Mutate("POST", GroupPath(group) + "/announcements", new AnnouncementWrite(groupAnnouncementTitle, groupAnnouncementMessage));
        ImGui.EndDisabled();
    }

    private void DrawGroupAnnouncementArchive(Group group)
    {
        if (groupPrivate == null) { ImGui.TextDisabled("Loading announcements…"); return; }
        var archive = groupPrivate.Announcements.Skip(1).Concat(olderGroupAnnouncements?.Items ?? []).DistinctBy(post => post.Id);
        foreach (var announcement in archive)
        {
            DrawGroupAnnouncement(announcement);
            ImGui.Separator();
        }
        if (!(olderGroupAnnouncements?.HasMore ?? groupPrivate.HasOlderAnnouncements)) return;
        var before = (olderGroupAnnouncements?.Items.LastOrDefault() ?? groupPrivate.Announcements.Last()).Id;
        ImGui.BeginDisabled(Busy);
        if (ImGui.Button("Load older announcements"))
        {
            var version = groupPrivateReadVersion;
            var previous = olderGroupAnnouncements;
            var uri = origin!; var token = session!.AccessToken;
            Start(async ct =>
            {
                var page = await client.GetAsync<GroupAnnouncementPage>(uri, GroupPath(group) + "/announcements?before=" + before, token, ct);
                return () =>
                {
                    if (groupPrivateReadVersion != version || SelectedGroup is not { IsMember: true } current || current.Id != group.Id) return;
                    olderGroupAnnouncements = previous == null ? page : page with { Items = [..previous.Items, ..page.Items] };
                };
            }, "Loading older group announcements…");
        }
        ImGui.EndDisabled();
    }

    private void DrawGroupJoin(Group group)
    {
        ImGui.BeginDisabled(group.JoinMode == "closed");
        if (ActionButton("Join group"))
        {
            if (group.JoinMode == "password") { groupJoinPassword = ""; ImGui.OpenPopup("Group password"); }
            else Mutate("POST", GroupPath(group) + "/join", new GroupJoin());
        }
        ImGui.EndDisabled();
        if (!ImGui.IsPopupOpen("Group password")) { groupJoinPassword = ""; return; }
        if (!UiPanels.BeginDismissiblePopup("Group password", 24, 14)) return;
        DrawSectionHeading("Group password");
        Wrapped("Password for " + group.Name);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##JoinGroupPassword", ref groupJoinPassword, 65, ImGuiInputTextFlags.Password);
        ImGui.BeginDisabled(groupJoinPassword.Length == 0);
        if (ActionButton("Join"))
        {
            Mutate("POST", GroupPath(group) + "/join", new GroupJoin(groupJoinPassword));
            groupJoinPassword = "";
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            groupJoinPassword = "";
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void DrawNoticeEditor(AmorRP.Contracts.Groups.Group group)
    {
        DrawRefreshState(hubRefresh, "Notice");
        if (!hubRefresh.HasLoaded) return;
        var current = hub.Notices.FirstOrDefault(x => x.GroupId == group.Id);
        if (noticeDraftFor != group.Id)
        { noticeDraftFor = group.Id; noticeTitle = current?.Title ?? ""; noticeMessage = current?.Message ?? ""; noticeReward = current?.Reward ?? ""; noticeDraftVersion = current?.Version ?? 0; }
        FieldLabel("Request title"); LimitedInput("##NoticeTitle", ref noticeTitle, 40);
        FieldLabel("Request"); WrappedInput("##NoticeMessage", ref noticeMessage, 8192, new(-1, ImGui.GetTextLineHeightWithSpacing() * 4), maximumCharacters: 300);
        FieldLabel("Offered reward (optional)"); LimitedInput("##NoticeReward", ref noticeReward, 100);
        Wrapped("Rewards are agreed between players; publishing does not move currency or reserve items.");
        var stale = noticeDraftVersion != (current?.Version ?? 0);
        if (stale) { Wrapped("This notice changed. Reload before saving."); if (ImGui.Button("Reload notice")) noticeDraftFor = null; }
        ImGui.BeginDisabled(stale || string.IsNullOrWhiteSpace(noticeTitle) || string.IsNullOrWhiteSpace(noticeMessage));
        if (ActionButton(current == null ? "Publish notice" : "Save notice")) Mutate("PUT", GroupPath(group) + "/notice", new NoticeWrite(noticeTitle, noticeMessage, noticeReward), current == null ? null : ETag("group-notice", group.Id, noticeDraftVersion));
        ImGui.EndDisabled();
        if (current != null && ActionButton("Remove notice")) Mutate("DELETE", GroupPath(group) + "/notice", null, ETag("group-notice", group.Id, current.Version));
    }
    private static bool EventTime(string text, out DateTimeOffset value) => DateTimeOffset.TryParseExact(text, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);
    private void NewGroupEvent()
    {
        groupEventEditorOpen = false;
        eventEditId = null;
        eventEditVersion = 0;
        eventTitle = eventDescription = eventLocation = "";
        eventStart = DateTimeOffset.UtcNow.AddHours(1).ToString("yyyy-MM-dd HH:mm");
        eventEnd = DateTimeOffset.UtcNow.AddHours(2).ToString("yyyy-MM-dd HH:mm");
    }
    private void DrawGroupEvents(Group group)
    {
        DrawRefreshState(hubRefresh, "Group events");
        var canManage = CanGroupAction(group, GroupCapabilities.Events);
        var revealEditor = canManage && ImGui.Button("New event");
        if (revealEditor)
        {
            NewGroupEvent();
            groupEventEditorOpen = true;
        }
        if (ImGui.BeginTable("GroupEventRows", canManage ? 2 : 1, ListRows))
        {
            ImGui.TableSetupColumn("Event", ImGuiTableColumnFlags.WidthStretch);
            if (canManage) ListActionsColumn(2);
            foreach (var item in hub.Events.Where(x => x.GroupId == group.Id))
            {
                ImGui.PushID(item.Id.ToString());
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                DrawEvent(item);
                if (canManage)
                {
                    ImGui.TableNextColumn();
                    if (RowAction(FontAwesomeIcon.Edit, "Edit event", mutation: false))
                    {
                        groupEventEditorOpen = true;
                        revealEditor = true;
                        eventEditId = item.Id; eventEditVersion = item.Version;
                        eventTitle = item.Title; eventDescription = item.Description; eventLocation = item.Location;
                        eventStart = item.StartsAt.ToString("yyyy-MM-dd HH:mm"); eventEnd = item.EndsAt.ToString("yyyy-MM-dd HH:mm");
                    }
                    ImGui.SameLine();
                    if (RowAction(FontAwesomeIcon.Trash, "Cancel event", destructive: true))
                        Mutate("DELETE", GroupPath(group) + "/events/" + item.Id, null, ETag("group-event", item.Id, item.Version));
                }
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if (!canManage || !groupEventEditorOpen) return;
        DrawSectionHeading(eventEditId == null ? "New event" : "Edit event");
        if (revealEditor) ImGui.SetScrollHereY(0);
        FieldLabel("Event title"); LimitedInput("##EventTitle", ref eventTitle, 40);
        FieldLabel("Description"); WrappedInput("##EventDescription", ref eventDescription, 8192, new(-1, ImGui.GetTextLineHeightWithSpacing() * 3), maximumCharacters: 100);
        FieldLabel("Location"); LimitedInput("##EventLocation", ref eventLocation, 100);
        FieldLabel("Starts · Server Time / UTC · YYYY-MM-DD HH:MM"); LimitedInput("##EventStart", ref eventStart, 16);
        FieldLabel("Ends · Server Time / UTC · YYYY-MM-DD HH:MM"); LimitedInput("##EventEnd", ref eventEnd, 16);
        var valid = EventTime(eventStart, out var start) && EventTime(eventEnd, out var end) && end > start && end > DateTimeOffset.UtcNow;
        // Parse independently so both values are initialized even after short-circuit validation.
        EventTime(eventEnd, out var finish);
        if (!valid) Wrapped("Enter a valid date and time range, with an end after the start.");
        ImGui.BeginDisabled(!valid || string.IsNullOrWhiteSpace(eventTitle) || string.IsNullOrWhiteSpace(eventDescription) || string.IsNullOrWhiteSpace(eventLocation));
        if (ActionButton(eventEditId == null ? "Schedule event" : "Save event")) Mutate(eventEditId == null ? "POST" : "PUT", GroupPath(group) + "/events" + (eventEditId == null ? "" : "/" + eventEditId), new EventWrite(eventTitle, eventDescription, eventLocation, start, finish), eventEditId.HasValue ? ETag("group-event", eventEditId.Value, eventEditVersion) : null);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel##GroupEventEditor")) NewGroupEvent();
    }
    private static void DrawEvent(GroupEvent item)
    {
        ImGui.Separator(); Wrapped(item.GroupName + " · " + item.Title);
        Wrapped($"{item.StartsAt:yyyy-MM-dd HH:mm} → {item.EndsAt:yyyy-MM-dd HH:mm} ST / UTC");
        Wrapped(item.Location); if (item.Description.Length > 0) Wrapped(item.Description);
    }
}
