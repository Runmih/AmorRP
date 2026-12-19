using AmorRP.Contracts.Common;
using AmorRP.Contracts.Groups;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
namespace AmorRP.Server.Features.Groups;

public sealed class GroupActivityService(AmorDbContext db, SessionAccess sessions, SeasonAccess communities, CommandStore commands, TimeProvider time, PageCursor pages)
{
    private const int GroupAnnouncementRetention = 50;

    public static void Owner(GroupRow row, Guid actor) => ApiFault.Require(row.OwnerCharacterId == actor, 403, "group_owner_required", "Only this group's owner may perform this action.");
    private async Task<(Guid Actor, GroupRow Group)> RequireAsync(HttpContext h, Guid communityId, Guid groupId, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        await communities.RequireAsync(communityId, actor, ct);
        var group = await db.Groups.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.Id == groupId && !x.Deleted, ct);
        ApiFault.Require(group != null, 404, "not_found", "Group is no longer available."); return (actor, group!);
    }
    private static GroupEvent Event(GroupEventRow row, string name) => new(row.Id, row.CommunityId, row.GroupId, name, row.Title, row.Description, row.Location, row.StartsAt, row.EndsAt, row.Version);
    private static void Text(string value, int maximum, bool required = true)
    {
        var error = PlainText.Error(value, maximum, multiline: true, required: required);
        ApiFault.Require(error == null, 422, "invalid_text", error ?? "Check the text.");
    }
    public async Task<IResult> HubAsync(HttpContext h, Guid communityId, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId; await communities.RequireAsync(communityId, actor, ct);
        var notices = await (from n in db.GroupNotices.AsNoTracking() join g in db.Groups on new { n.CommunityId, Id = n.GroupId } equals new { g.CommunityId, g.Id }
            where n.CommunityId == communityId && !g.Deleted orderby g.Name select new GroupNotice(n.GroupId, g.Name, n.Title, n.Message, n.Reward, n.Version)).ToArrayAsync(ct);
        var events = await (from e in db.GroupEvents.AsNoTracking() join g in db.Groups on new { e.CommunityId, Id = e.GroupId } equals new { g.CommunityId, g.Id }
            where e.CommunityId == communityId && !g.Deleted && e.EndsAt > time.GetUtcNow() orderby e.StartsAt select new { Row = e, g.Name }).ToArrayAsync(ct);
        return Results.Json(new GroupHub(notices, events.Select(x => Event(x.Row, x.Name)).ToArray()));
    }
    public async Task<IResult> FavoritesAsync(HttpContext h, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var rows = await (from f in db.GroupFavorites.AsNoTracking()
            join m in db.Memberships on new { f.CommunityId, f.CharacterId } equals new { m.CommunityId, m.CharacterId }
            join c in db.Seasons on f.CommunityId equals c.Id
            join g in db.Groups on new { f.CommunityId, Id = f.GroupId } equals new { g.CommunityId, g.Id }
            join e in db.GroupEvents on new { g.CommunityId, GroupId = g.Id } equals new { e.CommunityId, e.GroupId }
            where f.CharacterId == actor && m.Status == "active" && !c.Deleted && c.SeasonState != "archived" && !g.Deleted && e.EndsAt > time.GetUtcNow()
            orderby e.StartsAt select new { Row = e, g.Name }).Take(200).ToArrayAsync(ct);
        return Results.Json(new FavoriteEvents(rows.Select(x => Event(x.Row, x.Name)).ToArray()));
    }
    public async Task<IResult> PrivateAsync(HttpContext h, Guid communityId, Guid groupId, CancellationToken ct)
    {
        var (actor, group) = await RequireAsync(h, communityId, groupId, ct);
        var viewer = await GroupAuthorization.MemberAsync(db, group, actor, ct);
        var canRemove = GroupAuthorization.Effective(group, actor, viewer).Contains(GroupCapabilities.RemoveMembers);
        var scope = $"group-members:{communityId}:{groupId}:{actor}"; var (limit, after) = pages.Read(h, scope);
        var rows = await (from gm in db.GroupMemberships.AsNoTracking()
            join m in db.Memberships on new { gm.CommunityId, gm.CharacterId } equals new { m.CommunityId, m.CharacterId }
            join c in db.Characters on gm.CharacterId equals c.Id
            where gm.CommunityId == communityId && gm.GroupId == groupId && m.Status == "active" && (!after.HasValue || c.Id.CompareTo(after.Value) > 0)
            orderby c.Id select new { Membership = gm, c.DisplayName, c.HomeWorldName }).Take(limit + 1).ToArrayAsync(ct);
        var members = rows.Select(x => new GroupMember(x.Membership.CharacterId, x.DisplayName, x.HomeWorldName,
            x.Membership.CharacterId == group.OwnerCharacterId,
            actor == group.OwnerCharacterId ? x.Membership.Capabilities : null,
            canRemove ? GroupAuthorization.ETag(x.Membership) : null,
            actor == group.OwnerCharacterId || actor == x.Membership.CharacterId ? x.Membership.ClockedInAt : null,
            actor == group.OwnerCharacterId || actor == x.Membership.CharacterId ? x.Membership.CommissionPercent : null)).ToArray();
        const int previewCount = 5;
        var posts = await ReadAnnouncementsAsync(communityId, groupId, null, previewCount, ct);
        h.Response.Headers.CacheControl = "no-store";
        return Results.Json(new GroupPrivate(members.Take(limit).ToArray(), posts.Items,
            members.Length > limit ? pages.Write(members[limit - 1].CharacterId, scope) : null, posts.HasMore));
    }

    public async Task<IResult> OlderAnnouncementsAsync(HttpContext h, Guid communityId, Guid groupId, Guid before, CancellationToken ct)
    {
        var (actor, group) = await RequireAsync(h, communityId, groupId, ct);
        await GroupAuthorization.MemberAsync(db, group, actor, ct);
        var anchor = await db.GroupAnnouncements.AsNoTracking().SingleOrDefaultAsync(x =>
            x.CommunityId == communityId && x.GroupId == groupId && x.Id == before, ct);
        ApiFault.Require(anchor != null, 404, "not_found", "That announcement could not be found in this group.");
        h.Response.Headers.CacheControl = "no-store";
        return Results.Json(await ReadAnnouncementsAsync(communityId, groupId, anchor, 20, ct));
    }

    private async Task<GroupAnnouncementPage> ReadAnnouncementsAsync(Guid communityId, Guid groupId, GroupAnnouncementRow? before, int limit, CancellationToken ct)
    {
        var query = db.GroupAnnouncements.AsNoTracking().Where(row => row.CommunityId == communityId && row.GroupId == groupId);
        if (before != null)
        {
            var publishedAt = before.PublishedAt;
            var id = before.Id;
            query = query.Where(row => row.PublishedAt < publishedAt || row.PublishedAt == publishedAt && row.Id.CompareTo(id) < 0);
        }
        var items = await query.OrderByDescending(row => row.PublishedAt).ThenByDescending(row => row.Id).Take(limit + 1)
            .Select(row => new GroupAnnouncement(row.Id, row.Title, row.Message, row.PublishedAt)).ToArrayAsync(ct);
        return new(items.Take(limit).ToArray(), items.Length > limit);
    }
    public Task<IResult> JoinAsync(HttpContext h, Guid communityId, Guid groupId, GroupJoin body, CancellationToken ct) =>
        ExecuteAsync(h, communityId, groupId, "join", body, null, async (actor, group) =>
        {
            ApiFault.Require(group.JoinMode != "closed", 403, "group_closed", "This group is closed to new members.");
            if (!await db.GroupMemberships.AnyAsync(x => x.CommunityId == communityId && x.GroupId == groupId && x.CharacterId == actor, ct))
            {
                var supplied = body.Password;
                ApiFault.Require(supplied == null || supplied.Length <= 64, 422, "invalid_password", "Password is too long.");
                ApiFault.Require(group.JoinMode != "password" || (group.PasswordHash != null && supplied != null && new PasswordHasher<GroupRow>().VerifyHashedPassword(group, group.PasswordHash, supplied) != PasswordVerificationResult.Failed), 403, "group_password_invalid", "That group password is incorrect.");
                db.GroupMemberships.Add(new() { CommunityId = communityId, GroupId = groupId, CharacterId = actor });
            }
        }, ct);

    public Task<IResult> LeaveAsync(HttpContext h, Guid communityId, Guid groupId, CancellationToken ct) =>
        ExecuteAsync(h, communityId, groupId, "leave", null, null, async (actor, group) =>
        {
            ApiFault.Require(group.OwnerCharacterId != actor, 409, "group_owner_leave", "Delete your group before leaving it.");
            var removed = await db.GroupMemberships.Where(x => x.CommunityId == communityId && x.GroupId == groupId && x.CharacterId == actor).ExecuteDeleteAsync(ct);
            if (removed > 0) await SeasonClassService.RevokeGroupClassesAsync(db, communityId, groupId, actor, ct);
        }, ct);

    public Task<IResult> FavoriteAsync(HttpContext h, Guid communityId, Guid groupId, bool enabled, CancellationToken ct) =>
        ExecuteAsync(h, communityId, groupId, "favorite", null, null, async (actor, group) =>
        {
            var current = await db.GroupFavorites.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.GroupId == groupId && x.CharacterId == actor, ct);
            if (!enabled) { if (current != null) db.GroupFavorites.Remove(current); }
            else if (current == null) db.GroupFavorites.Add(new() { CommunityId = communityId, GroupId = groupId, CharacterId = actor });
        }, ct);

    public Task<IResult> RemoveMemberAsync(HttpContext h, Guid communityId, Guid groupId, Guid characterId, CancellationToken ct) =>
        ExecuteAsync(h, communityId, groupId, "member.remove", null, GroupCapabilities.RemoveMembers, async (actor, group) =>
        {
            ApiFault.Require(characterId != group.OwnerCharacterId && characterId != actor, 409, "group_member_protected", "You cannot remove yourself or the group owner.");
            var target = await db.GroupMemberships.SingleOrDefaultAsync(x => x.CommunityId == communityId
                && x.GroupId == groupId && x.CharacterId == characterId, ct);
            ApiFault.Require(target != null, 404, "not_found", "This character is no longer in the group.");
            CommandStore.Match(h, GroupAuthorization.ETag(target!));
            db.GroupMemberships.Remove(target!);
            await SeasonClassService.RevokeGroupClassesAsync(db, communityId, groupId, characterId, ct);
        }, ct, subject: characterId);

    public Task<IResult> NoticeAsync(HttpContext h, Guid communityId, Guid groupId, NoticeWrite? body, CancellationToken ct) =>
        ExecuteAsync(h, communityId, groupId, "notice", body, GroupCapabilities.Notice, async (actor, group) =>
        {
            var notice = await db.GroupNotices.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.GroupId == groupId, ct);
            if (body == null) { if (notice != null) { CommandStore.Match(h, CommandStore.ETag("group-notice", groupId, notice.Version)); db.GroupNotices.Remove(notice); } return; }
            var n = body; Text(n.Title, 40); Text(n.Message, 300); Text(n.Reward, 100, false);
            if (notice == null) { notice = new() { CommunityId = communityId, GroupId = groupId }; db.GroupNotices.Add(notice); }
            else { CommandStore.Match(h, CommandStore.ETag("group-notice", groupId, notice.Version)); notice.Version++; }
            notice.Title = n.Title.Trim(); notice.Message = n.Message; notice.Reward = n.Reward ?? "";
        }, ct);

    public Task<IResult> EventAsync(HttpContext h, Guid communityId, Guid groupId, EventWrite? body, Guid? eventId, CancellationToken ct) =>
        ExecuteAsync(h, communityId, groupId, "event", body, GroupCapabilities.Events, async (actor, group) =>
        {
            var row = eventId.HasValue ? await db.GroupEvents.SingleOrDefaultAsync(x => x.CommunityId == communityId && x.GroupId == groupId && x.Id == eventId, ct) : null;
            if (eventId.HasValue) { ApiFault.Require(row != null, 404, "not_found", "Event is no longer available."); CommandStore.Match(h, CommandStore.ETag("group-event", row!.Id, row.Version)); }
            if (body == null) { ApiFault.Require(row != null, 404, "not_found", "Choose an event."); db.GroupEvents.Remove(row!); return; }
            var e = body; Text(e.Title, 40); Text(e.Description, 100); Text(e.Location, 100);
            ApiFault.Require(e.EndsAt > e.StartsAt && e.EndsAt > time.GetUtcNow() && e.StartsAt < time.GetUtcNow().AddYears(2), 422, "invalid_event_range", "Enter a future event with an end after its start, within the next two years.");
            if (row == null)
            {
                await db.GroupEvents.Where(x => x.CommunityId == communityId && x.GroupId == groupId && x.EndsAt <= time.GetUtcNow()).ExecuteDeleteAsync(ct);
                ApiFault.Require(await db.GroupEvents.CountAsync(x => x.CommunityId == communityId && x.GroupId == groupId, ct) < 20, 409, "group_events_full", "A group can schedule up to 20 upcoming events.");
                row = new() { CommunityId = communityId, GroupId = groupId }; db.GroupEvents.Add(row);
            }
            else row.Version++;
            row.Title = e.Title.Trim(); row.Description = e.Description ?? ""; row.Location = e.Location; row.StartsAt = e.StartsAt.ToUniversalTime(); row.EndsAt = e.EndsAt.ToUniversalTime();
        }, ct);

    public Task<IResult> AnnouncementAsync(HttpContext h, Guid communityId, Guid groupId, AnnouncementWrite body, CancellationToken ct) =>
        ExecuteAsync(h, communityId, groupId, "announcement", body, GroupCapabilities.Announcements, async (actor, group) =>
        {
            var a = body; Text(a.Title, AmorRP.Contracts.Announcements.AnnouncementCreate.MaximumTitleCharacters); Text(a.Message, AmorRP.Contracts.Announcements.AnnouncementCreate.MaximumBodyCharacters);
            db.GroupAnnouncements.Add(new() { CommunityId = communityId, GroupId = groupId, Title = a.Title.Trim(), Message = a.Message, PublishedAt = time.GetUtcNow() });
            var remove = await db.GroupAnnouncements.Where(x => x.CommunityId == communityId && x.GroupId == groupId)
                .OrderByDescending(x => x.PublishedAt).ThenByDescending(x => x.Id).Skip(GroupAnnouncementRetention - 1).ToArrayAsync(ct);
            db.GroupAnnouncements.RemoveRange(remove);
        }, ct);

    // The envelope owns authorization, locking and durable receipts. Each
    // public handler supplies a typed action; the body is only hashed/stored here.
    private async Task<IResult> ExecuteAsync(HttpContext h, Guid communityId, Guid groupId, string kind,
        object? body, string? capability, Func<Guid, GroupRow, Task> change, CancellationToken ct, Guid? subject = null)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, ["character:" + actor, "season:" + communityId], ct);
        var (_, group) = await RequireAsync(h, communityId, groupId, ct);
        if (capability != null) await GroupAuthorization.ActionAsync(db, group, actor, capability, ct);
        var scope = "character:" + actor;
        var replay = await commands.ReplayAsync(h, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        await change(actor, group);
        var op = commands.New(h, scope, body, actor, communityId, "group." + kind);
        op.SubjectCharacterId = subject;
        op.Summary = subject.HasValue ? "Group member removed." : "Group " + kind + " updated.";
        var result = await commands.SaveAsync(h, op, new Receipt(op.Id), ct);
        await tx.CommitAsync(ct); return result;
    }
}
