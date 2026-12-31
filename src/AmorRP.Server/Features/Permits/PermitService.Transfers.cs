using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Permits;
using AmorRP.Server.Features.Currency;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Permits;

public sealed partial class PermitService
{
    private static IQueryable<PermitTransferRow> OpenTransfers(AmorDbContext context, Guid season, DateTimeOffset now) =>
        context.PermitTransfers.Where(x => x.CommunityId == season && x.ExpiresAt > now
            && (x.State == "pending" || x.State == "approved"));

    private async Task<PermitTransfer[]> ActiveTransfersAsync(Guid season, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await (from offer in OpenTransfers(db, season, now).AsNoTracking()
            join permit in db.OwnershipPermits on new { offer.CommunityId, Id = offer.PermitId } equals new { permit.CommunityId, permit.Id }
            join seller in db.Characters on offer.SellerId equals seller.Id
            join buyer in db.Characters on offer.BuyerId equals buyer.Id
            join character in db.Characters on permit.CharacterId equals character.Id
            where permit.ReleasedAt == null && permit.OwnerId == seller.Id
                && (offer.SellerId == actor || offer.BuyerId == actor || permit.CharacterId == actor)
            orderby offer.ExpiresAt, offer.Id
            select new { Offer = offer, Character = character, Seller = seller.DisplayName, Buyer = buyer.DisplayName }).ToArrayAsync(ct);
        return rows.Select(row => new PermitTransfer(row.Offer.Id, row.Offer.PermitId, row.Character.Id, row.Character.DisplayName,
            row.Offer.SellerId, row.Seller, row.Offer.BuyerId, row.Buyer, Units(row.Offer.Price),
            row.Offer.ExpiresAt, row.Offer.State == "approved")).ToArray();
    }

    public Task<IResult> OfferTransferAsync(HttpContext h, Guid season, Guid permitId, PermitTransferCreate body, CancellationToken ct) =>
        RunAsync(h, season, body, "permit.transfer.offer", async (model, actor, operation) =>
        {
            RequireEnabled(model);
            ApiFault.Require(WholeUnits.TryNormalize(body.Price, out _, out var price) && price >= 0, 422,
                "invalid_price", "Enter a whole-unit price of zero or more.");
            var permit = await db.OwnershipPermits.SingleOrDefaultAsync(x => x.CommunityId == season
                && x.Id == permitId && x.ReleasedAt == null, ct);
            ApiFault.Require(permit != null, 404, "not_found", "Permit unavailable.");
            ApiFault.Require(permit!.OwnerId == actor.CharacterId, 403, "owner_required", "Only the owner can transfer.");
            ApiFault.Require(body.BuyerId != actor.CharacterId && body.BuyerId != permit.CharacterId, 422, "invalid_buyer", "Choose another player.");
            await seasons.TargetAsync(season, body.BuyerId, true, ct);
            var now = time.GetUtcNow();
            ApiFault.Require(!await OpenTransfers(db, season, now).AnyAsync(x => x.PermitId == permitId, ct),
                409, "transfer_pending", "Cancel the outstanding offer before making a new one.");
            var row = new PermitTransferRow { CommunityId = season, PermitId = permitId, SellerId = actor.CharacterId,
                BuyerId = body.BuyerId, Price = price, ExpiresAt = now.AddDays(2) };
            db.PermitTransfers.Add(row);
            operation.SubjectCharacterId = permit.CharacterId;
            operation.Summary = "Offered a permit transfer to " + await NameAsync(body.BuyerId, ct) + ".";
            return row.Id;
        }, ct);

    public Task<IResult> DecideTransferAsync(HttpContext h, Guid season, Guid transferId, string decision, CancellationToken ct) =>
        RunAsync(h, season, null, "permit.transfer." + decision, async (model, actor, operation) =>
        {
            var row = await OpenTransfers(db, season, time.GetUtcNow()).SingleOrDefaultAsync(x => x.Id == transferId, ct);
            var permit = row == null ? null : await db.OwnershipPermits.SingleAsync(x => x.CommunityId == season && x.Id == row.PermitId, ct);
            ApiFault.Require(row != null && permit?.ReleasedAt == null && permit?.OwnerId == row.SellerId
                && (actor.CharacterId == row.SellerId || actor.CharacterId == row.BuyerId || actor.CharacterId == permit.CharacterId),
                404, "not_found", "Transfer unavailable.");
            operation.SubjectCharacterId = permit!.CharacterId;
            if (decision == "cancel")
            {
                row!.State = "cancelled";
                operation.Summary = "Closed a permit transfer offer.";
                return row.Id;
            }
            RequireEnabled(model);
            var seller = await seasons.TargetAsync(season, row!.SellerId, true, ct);
            var buyer = await seasons.TargetAsync(season, row.BuyerId, true, ct);
            if (decision == "approve")
            {
                ApiFault.Require(actor.CharacterId == permit.CharacterId && row.State == "pending", 403,
                    "transfer_consent_required", "Only the registered character can allow the transfer.");
                row.State = "approved";
                operation.Summary = "Approved a permit transfer.";
                return row.Id;
            }

            ApiFault.Require(actor.CharacterId == row.BuyerId && row.State == "approved", 403,
                "transfer_not_approved", "The buyer and the registered character must approve this offer.");
            if (row.Price > 0)
            {
                CurrencyAccounts.Apply(buyer, -row.Price);
                CurrencyAccounts.Apply(seller, row.Price);
                await settlement.CollectAsync(seller, "ownership.transfer", operation.Id, ct);
            }
            permit.OwnerId = row.BuyerId;
            permit.GroupId = null;
            row.State = "completed";
            operation.Summary = $"Transferred ownership to {row.BuyerId} for {Units(row.Price)} coins.";
            return row.Id;
        }, ct);
}
