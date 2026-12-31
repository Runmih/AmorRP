using System.Globalization;
using System.Text.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Groups;
using AmorRP.Contracts.Permits;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Billing;
using AmorRP.Server.Features.Currency;
using AmorRP.Server.Features.Groups;
using AmorRP.Server.Features.Inventory;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Features.Shop;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Permits;

public sealed partial class PermitService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, CommandStore commands,
    DebtSettlement settlement, InventoryDelivery delivery, TimeProvider time)
{
    public const string ManageListings = "permits.list.manage";

    public async Task<IResult> ReadAsync(HttpContext h, Guid seasonId, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, _) = await seasons.RequireAsync(seasonId, actor, ct);
        var now = time.GetUtcNow();
        var listings = await ListingsAsync(season, actor, ct);
        var permits = await (from p in db.OwnershipPermits.AsNoTracking()
            join owner in db.Characters on p.OwnerId equals owner.Id
            join c in db.Characters on p.CharacterId equals c.Id
            where p.CommunityId == seasonId && p.ReleasedAt == null && (p.CharacterId == actor || p.OwnerId == actor)
            orderby c.DisplayName select new OwnershipPermit(p.Id, p.CharacterId, c.DisplayName, owner.Id, owner.DisplayName,
                p.RegisteredAt, p.ReleasedAt, db.PermitOffers.Any(x => x.CommunityId == seasonId && x.Id == p.Id && x.Private))).ToArrayAsync(ct);
        return Results.Json(new PermitShop(new(Units(season.PermitPrice), season.PermitEnabled), listings, permits, await ActiveTransfersAsync(seasonId, actor, now, ct)));
    }

    public Task<IResult> PolicyAsync(HttpContext h, Guid season, PermitPolicy body, CancellationToken ct) =>
        RunAsync(h, season, body, "permit.policy", async (model, actor, op) =>
        {
            SeasonAccess.Owner(model, actor.CharacterId);
            if (body.Cleanup == "listings")
            {
                foreach (var row in await db.PermitListings.Where(x => x.CommunityId == season && (x.Status == "listed" || x.Status == "pending")).ToArrayAsync(ct))
                {
                    row.Status = "withdrawn";
                    row.Version++;
                }
                op.Summary = "Cleared season slave listings.";
            }
            else if (body.Cleanup == "ownership")
            {
                var now = time.GetUtcNow();
                foreach (var row in await db.OwnershipPermits.Where(x => x.CommunityId == season && x.ReleasedAt == null).ToArrayAsync(ct))
                    row.ReleasedAt = now;
                foreach (var transfer in await OpenTransfers(db, season, now).ToArrayAsync(ct)) transfer.State = "cancelled";
                op.Summary = "Released all slaves in this season.";
            }
            else
            {
                ApiFault.Require(body.Cleanup == null, 422, "invalid_cleanup", "Unknown cleanup action.");
                var valid = WholeUnits.TryNormalize(body.BasePrice, out _, out var amount);
                ApiFault.Require(valid && amount > 0, 422, "invalid_price", "Enter a positive price.");
                model.PermitPrice = amount;
                model.PermitEnabled = body.Enabled;
                op.Summary = "Updated slave settings.";
            }
            var price = model.PermitPrice;
            return new PermitPolicy(Units(price), model.PermitEnabled);
        }, ct);

    public Task<IResult> NominateAsync(HttpContext h, Guid season, PermitListingEdit body, CancellationToken ct) =>
        RunAsync(h, season, body, "permit.nominate", async (model, actor, op) =>
        {
            if (body.CharacterId != actor.CharacterId) SeasonAccess.Action(model, actor, ManageListings);
            RequireEnabled(model);
            var target = await seasons.TargetAsync(season, body.CharacterId, true, ct);
            await RequireAvailableAsync(season, body.CharacterId, ct);
            var listing = await FindListingAsync(season, body.CharacterId, ct);
            ApiFault.Require(listing?.Status != "listed", 409, "listing_exists", "This character is already listed.");
            if (listing == null)
            {
                listing = new PermitListingRow { CommunityId = season, CharacterId = body.CharacterId, Status = "listed" };
                db.PermitListings.Add(listing);
            }
            else
            {
                listing.Status = "listed";
                listing.Version++;
            }
            op.SubjectCharacterId = body.CharacterId;
            return await ListingAsync(model, target, listing, ct);
        }, ct);

    public Task<IResult> ListingConsentAsync(HttpContext h, Guid season, PermitListingConsent body, CancellationToken ct) =>
        RunAsync(h, season, body, "permit.listing_consent", async (model, actor, op) =>
        {
            var listing = await FindListingAsync(season, actor.CharacterId, ct);
            ApiFault.Require(listing != null && listing.Status is "pending" or "listed", 404, "not_found", "Listing unavailable.");
            CommandStore.Match(h, ListingEtag(listing!));
            if (body.Publish)
            {
                RequireEnabled(model);
                ApiFault.Require(body.ExpectedTotal == Units(await ListedTotalAsync(model, actor.CharacterId, ct) - CurrencyAccounts.Available(actor)),
                    409, "permit_quote_changed", "The listing price changed. Review the updated listing price.");
                await RequireAvailableAsync(season, actor.CharacterId, ct);
                ApiFault.Require(listing!.Status == "pending", 409, "listing_exists", "This listing is already public.");
            }
            listing!.Status = body.Publish ? "listed" : "withdrawn";
            listing.Version++;
            op.SubjectCharacterId = actor.CharacterId;
            return await ListingAsync(model, actor, listing, ct);
        }, ct);

    public Task<IResult> BuyAsync(HttpContext h, Guid season, PermitPurchase body, CancellationToken ct) =>
        RunAsync(h, season, body, "permit.purchase", async (model, actor, op) =>
        {
            RequireEnabled(model);
            ApiFault.Require(body.CharacterId != actor.CharacterId, 422, "invalid_target", "Choose another character.");
            ApiFault.Require(body.GroupId == null, 422, "personal_only", "Buy with your personal balance.");
            var listing = await FindListingAsync(season, body.CharacterId, ct);
            ApiFault.Require(listing?.Status == "listed", 409, "listing_unavailable", "Listing unavailable.");
            CommandStore.Match(h, ListingEtag(listing!));
            ApiFault.Require(!await db.Trades.AnyAsync(t => t.CommunityId == season && t.SlaveId == body.CharacterId
                && (t.State == "open" || t.State == "confirming") && t.ExpiresAt > time.GetUtcNow(), ct),
                409, "trade_busy", "A private sale is in progress.");
            var participant = await seasons.TargetAsync(season, body.CharacterId, true, ct);
            var terms = await TermsAsync(model, participant, ct);
            ApiFault.Require(body.ExpectedTotal == Units(terms.Total), 409, "permit_quote_changed", "Review the updated price.");
            op.SubjectCharacterId = participant.CharacterId;
            op.Summary = $"Purchased ownership for {terms.Total} net.";
            return await PurchaseAsync(model, actor, participant, terms, op.Id, listing, ct);
        }, ct);

    public Task<IResult> ReleaseAsync(HttpContext h, Guid season, Guid id, CancellationToken ct) =>
        RunAsync(h, season, null, "permit.release", async (model, actor, op) =>
        {
            RequireEnabled(model);
            var permit = await db.OwnershipPermits.SingleOrDefaultAsync(x => x.CommunityId == season && x.Id == id && x.ReleasedAt == null, ct);
            ApiFault.Require(permit != null, 404, "not_found", "Permit unavailable.");
            ApiFault.Require(permit!.OwnerId == actor.CharacterId, 403, "owner_required", "Only the owner can release this character.");
            permit.ReleasedAt = time.GetUtcNow();
            op.SubjectCharacterId = permit.CharacterId;
            return await ViewPermitAsync(permit, ct);
        }, ct);

    private async Task<IResult> RunAsync<T>(HttpContext h, Guid seasonId, object? body, string kind,
        Func<CommunityRow, MembershipRow, OperationRow, Task<T>> action, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var scope = "character:" + actor;
        await CommandStore.LockAsync(db, [scope, "season:" + seasonId], ct);
        var (season, member) = await seasons.RequireAsync(seasonId, actor, ct);
        var replay = await commands.ReplayAsync(h, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        var op = commands.New(h, scope, body, actor, seasonId, kind);
        var value = await action(season, member, op);
        var result = await commands.SaveAsync(h, op, new CommandResult<T>(op.Id, value), ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task<PermitListing[]> ListingsAsync(CommunityRow season, Guid actor, CancellationToken ct)
    {
        var rows = await (from l in db.PermitListings.AsNoTracking()
            join c in db.Characters on l.CharacterId equals c.Id
            join m in db.Memberships.AsNoTracking() on new { l.CommunityId, l.CharacterId } equals new { m.CommunityId, m.CharacterId }
            where l.CommunityId == season.Id && (l.Status == "listed" && (season.PermitEnabled || l.CharacterId == actor) || l.Status == "pending" && l.CharacterId == actor)
            orderby c.DisplayName, c.Id select new { Listing = l, c.DisplayName, Wealth = m.CollectionPending ? 0 : m.Owned - m.Reserved }).ToArrayAsync(ct);
        var debts = await db.Bills.AsNoTracking().Where(x => x.CommunityId == season.Id && x.Collected < x.Amount)
            .GroupBy(x => x.CharacterId).Select(g => new { CharacterId = g.Key, Debt = g.Sum(x => (decimal)(x.Amount - x.Collected)) }).ToDictionaryAsync(x => x.CharacterId, x => x.Debt, ct);
        return rows.Select(x => new PermitListing(x.Listing.CharacterId, x.DisplayName, x.Listing.Status,
            (season.PermitPrice + debts.GetValueOrDefault(x.Listing.CharacterId) - x.Wealth).ToString(CultureInfo.InvariantCulture),
            ListingEtag(x.Listing), Units(x.Wealth), debts.GetValueOrDefault(x.Listing.CharacterId).ToString(CultureInfo.InvariantCulture))).ToArray();
    }

    private Task<PermitListingRow?> FindListingAsync(Guid season, Guid character, CancellationToken ct) =>
        db.PermitListings.SingleOrDefaultAsync(x => x.CommunityId == season && x.CharacterId == character, ct);

    private async Task RequireAvailableAsync(Guid season, Guid character, CancellationToken ct) =>
        ApiFault.Require(!await db.OwnershipPermits.AnyAsync(x => x.CommunityId == season && x.CharacterId == character && x.ReleasedAt == null, ct),
            409, "already_registered", "This character already has an active permit.");

    private static void RequireEnabled(CommunityRow season) =>
        ApiFault.Require(season.PermitEnabled, 403, "permits_disabled", "The season owner has disabled new permits.");

    private static string Units(Int128 value) => value.ToString(CultureInfo.InvariantCulture);
    private static string ListingEtag(PermitListingRow row) => CommandStore.ETag("permit-listing", row.CharacterId, row.Version);
    private async Task<Int128> ListedTotalAsync(CommunityRow season, Guid character, CancellationToken ct)
    {
        var amounts = await db.Bills.Where(x => x.CommunityId == season.Id && x.CharacterId == character && x.Collected < x.Amount)
            .Select(x => x.Amount - x.Collected).ToArrayAsync(ct);
        return amounts.Aggregate((Int128)season.PermitPrice, (total, amount) => total + amount);
    }

    private async Task<PermitListing> ListingAsync(CommunityRow season, MembershipRow subject, PermitListingRow row, CancellationToken ct)
    {
        var gross = await ListedTotalAsync(season, subject.CharacterId, ct);
        var wealth = CurrencyAccounts.Available(subject);
        return new(subject.CharacterId, await NameAsync(subject.CharacterId, ct), row.Status,
            Units(gross - wealth), ListingEtag(row), Units(wealth), Units(gross - season.PermitPrice));
    }

    internal sealed record Terms(long Price, Int128 Debt, long Wealth, BillRow[] Bills, HoldingRow[] Items)
    {
        public Int128 Total => Price + Debt - Wealth;
    }

    internal async Task<Terms> TermsAsync(CommunityRow season, MembershipRow subject, CancellationToken ct)
    {
        RequireEnabled(season);
        var id = subject.CharacterId;
        await RequireAvailableAsync(season.Id, id, ct);
        ApiFault.Require(!subject.CollectionPending, 409, "repayment_pending", "Wait for debt collection to finish.");
        var bills = await db.Bills.Where(x => x.CommunityId == season.Id && x.CharacterId == id && x.Collected < x.Amount)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToArrayAsync(ct);
        var debt = bills.Aggregate((Int128)0, (sum, bill) => sum + bill.Amount - bill.Collected);
        var inventory = await db.Holdings.Where(x => x.CommunityId == season.Id && x.CharacterId == id && x.Quantity > 0).ToArrayAsync(ct);
        var terms = new Terms(season.PermitPrice, debt, CurrencyAccounts.Available(subject), bills,
            inventory.Where(x => Offered(x) > 0).ToArray());
        ApiFault.Require(terms.Total <= long.MaxValue, 409, "balance_overflow", "Purchase price exceeds the balance limit.");
        return terms;
    }

    internal static int Offered(HoldingRow item) => item.Quantity - item.Reserved - (item.ArmorPoints.HasValue ? 1 : 0);

    internal async Task<OwnershipPermit> PurchaseAsync(CommunityRow model, MembershipRow buyer, MembershipRow subject,
        Terms terms, Guid operationId, PermitListingRow? listing, CancellationToken ct)
    {
        var season = model.Id;
        ApiFault.Require(buyer.CharacterId != subject.CharacterId && !buyer.TradingRestricted && !subject.TradingRestricted,
            403, "trading_restricted", "Choose another eligible player.");
        CurrencyAccounts.Apply(subject, -terms.Wealth);
        CurrencyAccounts.Apply(buyer, -(long)terms.Total);
        ShopService.CreditSeason(model, terms.Price);
        await settlement.PayForPurchaseAsync(subject, terms.Bills, operationId, ct);
        if (terms.Total < 0) await settlement.CollectAsync(buyer, "ownership.assets", operationId, ct);
        await delivery.TransferAvailableAsync(season, subject.CharacterId, buyer.CharacterId, terms.Items, time.GetUtcNow(), ct);
        model.InventoryVersion++;
        var purchase = new PermitOfferRow { CommunityId = season, CharacterId = subject.CharacterId, BuyerId = buyer.CharacterId,
            Private = listing == null, ListingVersion = listing?.Version, Status = "completed", ExpiresAt = time.GetUtcNow() };
        db.PermitOffers.Add(purchase);
        var permit = new OwnershipPermitRow { CommunityId = season, Id = purchase.Id, CharacterId = subject.CharacterId,
            OwnerId = buyer.CharacterId, RegisteredAt = time.GetUtcNow() };
        db.OwnershipPermits.Add(permit);
        listing ??= await FindListingAsync(season, subject.CharacterId, ct);
        if (listing is { Status: "listed" or "pending" }) { listing.Status = "completed"; listing.Version++; }
        return (await ViewPermitAsync(permit, ct)) with { Private = purchase.Private };
    }

    private async Task<OwnershipPermit> ViewPermitAsync(OwnershipPermitRow permit, CancellationToken ct) =>
        new(permit.Id, permit.CharacterId, await NameAsync(permit.CharacterId, ct), permit.OwnerId,
            await NameAsync(permit.OwnerId, ct), permit.RegisteredAt, permit.ReleasedAt);

    private Task<string> NameAsync(Guid id, CancellationToken ct) =>
        db.Characters.Where(x => x.Id == id).Select(x => x.DisplayName).SingleAsync(ct);
}
