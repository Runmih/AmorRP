using System.Globalization;
using AmorRP.Core.Items;
using AmorRP.Contracts.Trading;
using AmorRP.Server.Features.Inventory;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
namespace AmorRP.Server.Features.Trading;

public sealed partial class TradeService
{
    private async Task SetOfferAsync(TradeRow row, Guid actor, TradeOfferWrite body, CancellationToken ct, bool generated = false)
    {
        var community = await db.Seasons.SingleAsync(x => x.Id == row.CommunityId, ct);
        ApiFault.Require(body.CurrencyId == community.CurrencyId && AmorRP.Contracts.Currency.WholeUnits.TryNormalize(body.CurrencyAmount, out _, out _),
            422, "invalid_quantity", "Specify this season's currency and a nonnegative whole-unit amount.");
        ApiFault.Require(body.Items != null && (generated || body.Items.Length <= policy.Value.MaxTradeLinesPerSide)
            && body.Items.All(x => x.Quantity > 0) && body.Items.Select(x => x.HoldingId).Distinct().Count() == body.Items.Length,
            422, "invalid_offer", "Offer contains too many, repeated or invalid item lines.");
        AmorRP.Contracts.Currency.WholeUnits.TryNormalize(body.CurrencyAmount, out _, out var amount);
        var member = await db.Memberships.SingleAsync(x => x.CommunityId == row.CommunityId && x.CharacterId == actor, ct);
        var oldAmount = actor == row.InitiatorId ? row.InitiatorCurrency : row.RecipientCurrency;
        ApiFault.Require(amount <= AmorRP.Server.Features.Currency.CurrencyAccounts.Available(member) + oldAmount, 409, "insufficient_available_quantity", "Insufficient available currency.");
        member.Reserved = member.Reserved - oldAmount + amount; member.BalanceVersion++;
        if (actor == row.InitiatorId) row.InitiatorCurrency = amount; else row.RecipientCurrency = amount;
        var previous = await db.TradeLines.Where(x => x.CommunityId == row.CommunityId && x.TradeId == row.Id && x.CharacterId == actor).ToArrayAsync(ct);
        foreach (var old in previous)
        {
            var holding = await db.Holdings.SingleAsync(x => x.CommunityId == row.CommunityId && x.Id == old.HoldingId, ct);
            holding.Reserved -= old.Quantity; holding.Version++;
            if (!body.Items!.Any(x => x.HoldingId == old.HoldingId)) db.TradeLines.Remove(old);
        }
        foreach (var line in body.Items!)
        {
            var holding = await db.Holdings.SingleOrDefaultAsync(x => x.CommunityId == row.CommunityId && x.Id == line.HoldingId && x.CharacterId == actor && x.Quantity > 0, ct);
            ApiFault.Require(holding != null, 404, "not_found", "An offered item is no longer owned in this season.");
            ApiFault.Require(line.Quantity <= holding!.Quantity - holding.Reserved, 409, "insufficient_available_quantity", "Insufficient unreserved item quantity.");
            ApiFault.Require(!holding.ArmorPoints.HasValue || line.Quantity < holding.Quantity - holding.Reserved,
                409, "worn_armor", "Only intact pieces of Temp Armor can be offered in a trade.");
            holding.Reserved += line.Quantity; holding.Version++;
            var snapshot = previous.SingleOrDefault(x => x.HoldingId == line.HoldingId);
            if (snapshot == null) { snapshot = new TradeLineRow { CommunityId = row.CommunityId, TradeId = row.Id, CharacterId = actor, HoldingId = holding.Id }; db.TradeLines.Add(snapshot); }
            snapshot.Quantity = line.Quantity; snapshot.TypeId = holding.TypeId; snapshot.Name = holding.Name;
            if (CraftingTypes.IsStackable(holding.TypeId))
            {
                var recipe = await db.DefinitionRevisions.SingleAsync(x => x.CommunityId == row.CommunityId && x.DefinitionId == holding.DefinitionId && x.Revision == holding.DefinitionRevision, ct);
                snapshot.Description = recipe.Description; snapshot.UseMessage = recipe.UseMessage;
            }
            else snapshot.AuthorId = (await db.Letters.SingleAsync(x => x.CommunityId == row.CommunityId && x.Id == holding.LetterId, ct)).AuthorCharacterId;
        }
        await settlement.CollectAsync(member, "trade.offer", row.Id, ct);
        row.Revision++; row.InitiatorConfirmed = false; row.RecipientConfirmed = false; community.InventoryVersion++;
    }
    private async Task CompleteAsync(TradeRow row, CancellationToken ct)
    {
        var members = await db.Memberships.Where(x => x.CommunityId == row.CommunityId && (x.CharacterId == row.InitiatorId || x.CharacterId == row.RecipientId)).ToArrayAsync(ct);
        var a = members.Single(x => x.CharacterId == row.InitiatorId); var b = members.Single(x => x.CharacterId == row.RecipientId);
        long nextA, nextB;
        try { nextA = checked(a.Owned - row.InitiatorCurrency + row.RecipientCurrency); nextB = checked(b.Owned - row.RecipientCurrency + row.InitiatorCurrency); }
        catch (OverflowException) { throw new ApiFault(409, "balance_overflow", "A resulting balance would exceed the supported range. Change the offer."); }
        var lines = await db.TradeLines.Where(x => x.CommunityId == row.CommunityId && x.TradeId == row.Id).ToArrayAsync(ct);
        var holdings = (await db.Holdings.Where(x => x.CommunityId == row.CommunityId && (x.CharacterId == row.InitiatorId || x.CharacterId == row.RecipientId)).ToArrayAsync(ct)).ToList();
        var initiatorSlots = InventoryDelivery.CountCarried(holdings, row.InitiatorId);
        var recipientSlots = InventoryDelivery.CountCarried(holdings, row.RecipientId);
        await reservations.ReleaseAsync(row, ct);
        AmorRP.Server.Features.Currency.CurrencyAccounts.CompleteTrade(a, nextA);
        AmorRP.Server.Features.Currency.CurrencyAccounts.CompleteTrade(b, nextB);
        await settlement.CollectAsync(a, "trade.complete", row.Id, ct);
        await settlement.CollectAsync(b, "trade.complete", row.Id, ct);
        // Net outgoing first: full-inventory swaps and near-limit stack exchanges remain possible.
        foreach (var line in lines.Where(x => CraftingTypes.IsStackable(x.TypeId))) { var source = holdings.Single(x => x.Id == line.HoldingId); source.Quantity -= line.Quantity; source.Version++; }
        foreach (var line in lines)
        {
            var source = holdings.Single(x => x.Id == line.HoldingId);
            var recipient = line.CharacterId == row.InitiatorId ? row.RecipientId : row.InitiatorId;
            if (!CraftingTypes.IsStackable(source.TypeId))
            {
                source.CharacterId = recipient; source.Version++;
                (await db.Letters.SingleAsync(x => x.CommunityId == row.CommunityId && x.Id == source.LetterId, ct)).FirstTradedAt ??= time.GetUtcNow();
            }
            else await delivery.ReceiveAsync(holdings, recipient, source, line.Quantity, ct);
        }
        await delivery.RequireCapacityAsync(row.CommunityId, holdings, row.InitiatorId, initiatorSlots, ct);
        await delivery.RequireCapacityAsync(row.CommunityId, holdings, row.RecipientId, recipientSlots, ct);
        row.State = "completed"; row.EndReason = "Both participants completed final confirmation of this revision.";
    }
    private async Task<string> CompletionSummaryAsync(TradeRow row, CancellationToken ct)
    {
        if (row.SlaveId != null) return $"Personal ownership purchased in trade {row.Id} for base {row.SlavePrice} plus debt {row.SlaveDebt}.";
        var lines = await db.TradeLines.Where(x => x.CommunityId == row.CommunityId && x.TradeId == row.Id).ToArrayAsync(ct);
        string Items(Guid id) => string.Join(", ", lines.Where(x => x.CharacterId == id).Select(x => $"{x.Quantity} × {x.Name}"));
        return $"Trade completed: initiator sent {row.InitiatorCurrency.ToString(CultureInfo.InvariantCulture)} currency [{Items(row.InitiatorId)}]; recipient sent {row.RecipientCurrency.ToString(CultureInfo.InvariantCulture)} currency [{Items(row.RecipientId)}].";
    }
}
