using System.Numerics;
using System.Globalization;
using System.Text.Json;
using AmorRP.Contracts.Announcements;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly Dictionary<Guid, int> announcementUnread = [];
    private AnnouncementSummary[] announcements = [];
    private Task<Action>? announcementWork;
    private DateTimeOffset nextAnnouncementPoll;
    private long announcementEpoch;
    private bool announcementsLoaded;
    private string announcementTitle = "", announcementBody = "", announcementError = "", announcementPostError = "";
    public int UnreadAnnouncements => session != null && community != null ? announcementUnread.GetValueOrDefault(community.Id) : 0;
    private void InvalidateAnnouncements() { announcementEpoch++; nextAnnouncementPoll = default; }
    private void ClearSelectedAnnouncements()
    {
        announcements = []; announcementsLoaded = false; reader = null;
        showReader = false;
        announcementTitle = announcementBody = announcementError = announcementPostError = ""; InvalidateAnnouncements();
    }
    private void ClearAnnouncementNotifications()
    {
        announcementUnread.Clear(); ClearSelectedAnnouncements();
        if (announcementWork != null) _ = announcementWork.ContinueWith(t => { _ = t.Exception; }, TaskScheduler.Default);
        announcementWork = null;
    }
    private void TickAnnouncements()
    {
        if (announcementWork is { IsCompleted: true })
        {
            var done = announcementWork; announcementWork = null;
            if (done.IsCompletedSuccessfully) done.Result();
            else { _ = done.Exception; if (done.IsCanceled) nextAnnouncementPoll = default; else announcementError = "Announcements could not refresh. Retrying shortly."; }
        }
        if (session == null || communities.Length == 0) { announcementUnread.Clear(); return; }
        if (announcementWork != null || session == null || origin == null || !serviceCompatible || currentCommand != null
            || communities.Length == 0 || session.AccessExpiresAt <= DateTimeOffset.UtcNow || DateTimeOffset.UtcNow < nextAnnouncementPoll) return;
        nextAnnouncementPoll = DateTimeOffset.UtcNow.AddSeconds(30);
        var uri = origin; var token = session.AccessToken; var actor = session.Character.Id; var selectedId = community?.Id;
        var epoch = announcementEpoch; var ct = requests.Token; var preview = DraftPreview;
        announcementWork = Task.Run(async () =>
        {
            var unread = await client.GetAsync<AnnouncementUnreadPage>(uri, "api/v2/announcements/unread", token, ct);
            AnnouncementPage? page = null;
            if (selectedId.HasValue && (preview || unread.Seasons.Any(x => x.CommunityId == selectedId)))
                page = await client.GetAsync<AnnouncementPage>(uri, $"api/v2/seasons/{selectedId}/announcements", token, ct);
            return (Action)(() =>
            {
                if (epoch != announcementEpoch || actor != session?.Character.Id || uri != origin || selectedId != community?.Id)
                { nextAnnouncementPoll = default; return; }
                announcementUnread.Clear(); foreach (var entry in unread.Seasons) announcementUnread[entry.CommunityId] = entry.UnreadCount;
                announcements = page?.Items ?? [];
                if (selectedId.HasValue && page != null) announcementUnread[selectedId.Value] = page.Items.Count(x => x.Unread);
                announcementsLoaded = true; announcementError = "";
            });
        }, ct);
    }
    private void DrawAnnouncements(bool editable = true)
    {
        UiIcons.Draw(FontAwesomeIcon.Bullhorn); ImGui.SameLine();
        ImGui.TextUnformatted("Announcements"); ImGui.Separator();
        if (editable && CanAnnounce) DrawAnnouncementComposer();
        DrawAnnouncementPosts();
    }

    private void DrawAnnouncementPosts()
    {
        if (announcementError.Length > 0) Wrapped(announcementError);
        else if (!announcementsLoaded) ImGui.TextDisabled("Loading announcements…");
        else if (announcements.Length == 0) ImGui.TextDisabled("No announcements yet.");
        DrawGuideRows("Announcements", AnnouncementEntries());
    }

    private void OpenAnnouncement(Guid id, GuideReader selection)
    {
        void ShowPost(Announcement post)
        {
            var author = post.Author.DisplayName + " @ " + post.Author.HomeWorldName;
            selection.Entries[selection.Index] = new(post.Id, post.Title, author + " · " + post.PublishedAt.LocalDateTime.ToString("g"), post.Body, selection.Entries[selection.Index].Tag);
            ShowEntry(selection);
        }

        var communityId = community!.Id; var uri = origin!; var token = session!.AccessToken;
        var preview = DraftPreview;
        Start(async ct =>
        {
            var path = $"api/v2/seasons/{communityId}/announcements/{id}";
            var post = await client.GetAsync<Announcement>(uri, path, token, ct);
            if (preview) return () => { if (community?.Id == communityId) { ShowPost(post); } };
            var json = await client.CommandAsync(uri, new CommandRequest("PUT", path + "/read", null, null), Guid.CreateVersion7(), token, ct);
            var read = JsonSerializer.Deserialize<AnnouncementReadResult>(json, FoundationClient.Json)!;
            return () =>
            {
                if (community?.Id != communityId) return;
                ShowPost(post);
                announcementUnread[communityId] = read.UnreadCount;
                announcements = announcements.Select(x => x.Id == id ? x with { Unread = false } : x).ToArray();
                InvalidateAnnouncements();
            };
        }, "Opening announcement…");
    }
    private void DrawAnnouncementComposer()
    {
        var previousTitle = announcementTitle; var previousBody = announcementBody;
        ImGui.PushItemWidth(-1);
        FieldLabel("Title"); LimitedInput("##AnnouncementTitle", ref announcementTitle, AnnouncementCreate.MaximumTitleCharacters);
        FieldLabel("Message"); WrappedInput("##AnnouncementMessage", ref announcementBody, 65536, new(-1, ImGui.GetTextLineHeightWithSpacing() * 5), maximumCharacters: AnnouncementCreate.MaximumBodyCharacters);
        if (previousTitle != announcementTitle || previousBody != announcementBody) announcementPostError = "";
        var error = PlainText.Error(announcementTitle, AnnouncementCreate.MaximumTitleCharacters)
            ?? PlainText.Error(announcementBody, AnnouncementCreate.MaximumBodyCharacters, multiline: true);
        if (error != null && (announcementTitle.Length > 0 || announcementBody.Length > 0)) Wrapped(error);
        if (announcementPostError.Length > 0) Wrapped(announcementPostError);
        ImGui.BeginDisabled(error != null);
        if (ActionButton("Publish")) { announcementPostError = ""; Mutate("POST", $"api/v2/seasons/{community!.Id}/announcements", new AnnouncementCreate(announcementTitle, announcementBody)); }
        ImGui.EndDisabled(); ImGui.PopItemWidth(); ImGui.Spacing(); ImGui.Separator();
    }
    private int sharedDialogsFrame = -1;
    private void DrawSharedDialogsOnce()
    {
        var frame = ImGui.GetFrameCount();
        if (sharedDialogsFrame != frame)
        { sharedDialogsFrame = frame; files.Draw(); }
        // Popup IDs belong to their opening window. Keep checking each window so
        // opening another workspace cannot strand an already-open announcement.
        DrawGuideReader();
    }
}
