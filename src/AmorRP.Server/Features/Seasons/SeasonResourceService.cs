using AmorRP.Contracts.Auth;
using AmorRP.Contracts.Seasons;
using AmorRP.Contracts.Currency;
using AmorRP.Contracts.History;
using AmorRP.Contracts.Common;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using AmorRP.Server.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AmorRP.Server.Features.Seasons;

public sealed partial class SeasonResourceService(AmorDbContext db, SessionAccess sessions, SeasonAccess access, CommandStore commands,
    PageCursor pages, IOptions<ServicePolicyOptions> policy, TimeProvider time, AmorRP.Server.Features.Trading.TradeReservations trades, SeasonService seasons)
{
    public async Task<IResult> ListAsync(HttpContext http, CancellationToken ct)
    {
        var session = await sessions.GetAsync(http, ct);
        await seasons.EnsureMembershipAsync(session.CharacterId, ct);
        var administrator = await access.IsAdministratorAsync(session.CharacterId, ct);
        var drafts = access.PreviewableDrafts(session.CharacterId).Select(x => x.Id);
        var rows = await (from m in db.Memberships join g in db.Seasons on m.CommunityId equals g.Id
            where m.CharacterId == session.CharacterId && m.Status == "active" && !g.Deleted
                && (administrator || g.SeasonState != "draft" || drafts.Contains(g.Id))
            orderby g.Id select new { G = g, M = m }).ToArrayAsync(ct);
        var items = new List<Season>();
        foreach (var row in rows) items.Add(await access.ViewAsync(row.G, row.M, time.GetUtcNow(), ct));
        return Results.Json(new SeasonPage(items.ToArray(), null, string.Join('-', items.Select(x => $"{x.Id:N}:{x.Version}")), null));
    }
    private static void ValidateDescription(string description) => ApiFault.Require(AmorRP.Core.Items.PlainText.Error(description, SeasonEdit.MaximumDescriptionCharacters, multiline: true, required: false) == null, 422, "invalid_request", "Season description must contain at most 300 plain-text characters.");

    public async Task<IResult> CreateAsync(HttpContext http, SeasonCreate body, CancellationToken ct)
    {
        ApiFault.Text(body.Name, 80); ValidateDescription(body.Description); ApiFault.Text(body.CurrencyName, 80); ApiFault.Text(body.CurrencySymbol, 16, false);
        ValidateWritingAllowance(body.WeeklyLetters);
        var session = await sessions.GetAsync(http, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var resources = new List<string> { "character:" + session.CharacterId };
        if (body.CopyFromSeasonId is { } sourceId) resources.Add("season:" + sourceId);
        await CommandStore.LockAsync(db, resources, ct);
        await seasons.RequireCreationAsync(session.CharacterId, ct);
        var scope = "character:" + session.CharacterId;
        var replay = await commands.ReplayAsync(http, scope, body, ct);
        if (replay != null)
        {
            if (replay.CommunityId.HasValue) await access.RequireAsync(replay.CommunityId.Value, session.CharacterId, ct);
            return commands.Replay(replay);
        }
        ApiFault.Require(await db.Seasons.CountAsync(x => x.CreatedByCharacterId == session.CharacterId, ct) < policy.Value.MaxRetainedSeasonsPerCreator,
            409, "season_retention_limit_reached", $"Retained season creation limit ({policy.Value.MaxRetainedSeasonsPerCreator}) reached. All retained seasons count until eligible data is purged by an operator.");
        var community = new CommunityRow { Name = body.Name.Trim(), Description = body.Description, OwnerCharacterId = session.CharacterId,
            SeasonState = "draft",
            CreatedByCharacterId = session.CharacterId,
            CurrencyName = body.CurrencyName.Trim(), CurrencySymbol = body.CurrencySymbol, PolicyPeriod = SeasonAccess.Period(time.GetUtcNow()),
            CurrentLetters = body.WeeklyLetters, NextLetters = body.WeeklyLetters };
        var member = new MembershipRow { CommunityId = community.Id, CharacterId = session.CharacterId };
        CommunityRow? source = null;
        if (body.CopyFromSeasonId is { } copyFrom)
        {
            source = await db.Seasons.AsNoTracking().SingleOrDefaultAsync(x => x.Id == copyFrom && !x.Deleted
                && x.OwnerCharacterId == session.CharacterId && x.SeasonState != "draft", ct);
            ApiFault.Require(source != null, 404, "copy_source_not_found", "Choose a live or archived season you own.");
        }
        db.Seasons.Add(community);
        if (source == null) AmorRP.Server.Features.Catalog.CatalogService.Seed(db, community.Id);
        db.Memberships.Add(member);
        await db.SaveChangesAsync(ct);
        await SeasonMemberships.EnrollAsync(db, null, community.Id, ct);
        if (source != null) await SeasonCarryOver.CopyAsync(db, source, community, body.CopyInventory, ct);
        var op = commands.New(http, scope, body, session.CharacterId, community.Id, "season.create");
        if (source != null) op.Summary = $"Created a draft from {source.Name}{(body.CopyInventory ? " with player items" : "")}.";
        http.Response.Headers.ETag = CommandStore.ETag("season", community.Id, community.Version);
        var result = await commands.SaveAsync(http, op, new CommandResult<Season>(op.Id, await access.ViewAsync(community, member, time.GetUtcNow(), ct)), ct);
        await tx.CommitAsync(ct); return result;
    }
    public async Task<IResult> ReadAsync(HttpContext http, Guid communityId, string kind, CancellationToken ct)
    {
        var session = await sessions.GetAsync(http, ct);
        var (community, member) = await access.RequireAsync(communityId, session.CharacterId, ct);
        object response;
        switch (kind)
        {
            case "policies": response = SeasonAccess.Policies(community, time.GetUtcNow()); http.Response.Headers.ETag = CommandStore.ETag("policy", community.Id, community.PolicyVersion); break;
            case "currency": response = SeasonAccess.Currency(community); http.Response.Headers.ETag = CommandStore.ETag("currency", community.CurrencyId, community.CurrencyVersion); break;
            case "balances": response = new BalancePage([SeasonAccess.Balance(community, member)], null, member.BalanceVersion.ToString(), null); break;
            default: response = await access.ViewAsync(community, member, time.GetUtcNow(), ct); http.Response.Headers.ETag = CommandStore.ETag("season", community.Id, community.Version); break;
        }
        return Results.Json(response);
    }
    public async Task<IResult> EditAsync(HttpContext http, Guid communityId, object? body, string kind, CancellationToken ct)
    {
        ApiFault.Require(kind is "edit" or "currency" or "policies", 400, "invalid_request", "Unknown season command.");
        var session = await sessions.GetAsync(http, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, ["character:" + session.CharacterId, "season:" + communityId], ct);
        var (community, member) = await access.RequireAsync(communityId, session.CharacterId, ct);
        if (kind is "edit" or "currency") SeasonAccess.Action(community, member, kind == "currency" ? "currency.settings" : "season.profile");
        else SeasonAccess.Owner(community, session.CharacterId);
        var scope = "character:" + session.CharacterId;
        var replay = await commands.ReplayAsync(http, scope, body, ct); if (replay != null) return commands.Replay(replay);
        var op = commands.New(http, scope, body, session.CharacterId, communityId, "season." + kind);
        object? payload = null;
        switch (body)
        {
            case SeasonEdit edit:
                ApiFault.Require(community.OwnerCharacterId == session.CharacterId || string.Equals(edit.Name?.Trim(), community.Name, StringComparison.Ordinal), 403, "owner_required", "Only the owner may rename the season.");
                CommandStore.Match(http, CommandStore.ETag("season", community.Id, community.Version));
                ApiFault.Text(edit.Name, 80); ValidateDescription(edit.Description);
                if (edit.DiscordInviteUrl is { } invite)
                {
                    SeasonAccess.Owner(community, session.CharacterId);
                    ApiFault.Require(AmorRP.Core.Items.DiscordInvite.TryNormalize(invite, out var url), 422,
                        "invalid_discord_invite", "Enter a Discord invite URL starting with https://discord.gg/ or https://discord.com/invite/.");
                    community.DiscordInviteUrl = url;
                }
                community.Name = edit.Name!.Trim(); community.Description = edit.Description; community.Version++;
                payload = await access.ViewAsync(community, member, time.GetUtcNow(), ct); http.Response.Headers.ETag = CommandStore.ETag("season", community.Id, community.Version); break;
            case PolicyEdit edit:
                CommandStore.Match(http, CommandStore.ETag("policy", community.Id, community.PolicyVersion)); ValidateWritingAllowance(edit.Letters);
                var now = time.GetUtcNow();
                SeasonAccess.PromotePolicy(community, now);
                community.NextLetters = edit.Letters;
                community.PolicyVersion++;
                payload = SeasonAccess.Policies(community, now);
                http.Response.Headers.ETag = CommandStore.ETag("policy", community.Id, community.PolicyVersion);
                break;
            case CurrencyEdit edit:
                ApiFault.Require(community.OwnerCharacterId == session.CharacterId || edit.Symbol == community.CurrencySymbol, 403, "owner_required", "This permission allows changing the currency name only.");
                CommandStore.Match(http, CommandStore.ETag("currency", community.CurrencyId, community.CurrencyVersion));
                ApiFault.Text(edit.Name, 80); ApiFault.Text(edit.Symbol, 16, false); community.CurrencyName = edit.Name.Trim(); community.CurrencySymbol = edit.Symbol; community.CurrencyVersion++;
                payload = SeasonAccess.Currency(community); http.Response.Headers.ETag = CommandStore.ETag("currency", community.CurrencyId, community.CurrencyVersion); break;
            default:
                ApiFault.Require(false, 400, "invalid_request", "Unknown season command."); break;
        }
        var response = payload == null ? (object)new Receipt(op.Id) : new CommandResult<object>(op.Id, payload);
        var result = await commands.SaveAsync(http, op, response, ct); await tx.CommitAsync(ct); return result;
    }
    private void ValidateWritingAllowance(int letters) => ApiFault.Require(letters >= 0 && letters <= policy.Value.MaxWeeklyLetters,
        422, "invalid_request", "Writing allowance exceeds supported bounds.");

}
