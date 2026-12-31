using System.Globalization;
using AmorRP.Contracts.Trading;
using AmorRP.Server.Features.Permits;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Trading;

public sealed partial class TradeService
{
    private async Task OfferSelfAsync(TradeRow row, MembershipRow subject, MembershipRow buyer, CancellationToken ct)
    {
        var season = await db.Seasons.SingleAsync(x => x.Id == row.CommunityId, ct);
        var revision = row.Revision;
        // Replace both drafts under the season lock. A failed quote rolls back the original reservations.
        var empty = new TradeOfferWrite(revision, season.CurrencyId, "0", []);
        await SetOfferAsync(row, subject.CharacterId, empty, ct);
        await SetOfferAsync(row, buyer.CharacterId, empty, ct);
        await db.SaveChangesAsync(ct);
        var terms = await ownership.TermsAsync(season, subject, ct);
        var lines = terms.Items.Select(h => new TradeLine(h.Id, PermitService.Offered(h))).ToArray();
        await SetOfferAsync(row, subject.CharacterId, empty with
        {
            CurrencyAmount = terms.Wealth.ToString(CultureInfo.InvariantCulture), Items = lines
        }, ct, generated: true);
        await SetOfferAsync(row, buyer.CharacterId, empty with
        {
            CurrencyAmount = Math.Max(0L, (long)terms.Total).ToString(CultureInfo.InvariantCulture)
        }, ct);
        row.SlaveId = subject.CharacterId;
        row.SlaveDebt = terms.Debt.ToString(CultureInfo.InvariantCulture);
        row.SlavePrice = terms.Price;
        row.Revision = revision + 1;
    }

    private async Task CompleteOwnershipAsync(TradeRow row, MembershipRow a, MembershipRow b, CancellationToken ct)
    {
        var season = await db.Seasons.SingleAsync(x => x.Id == row.CommunityId, ct);
        var first = row.SlaveId == a.CharacterId;
        var subject = first ? a : b;
        var buyer = first ? b : a;
        var lines = await db.TradeLines.Where(x => x.CommunityId == row.CommunityId && x.TradeId == row.Id)
            .ToDictionaryAsync(x => x.HoldingId, x => x.Quantity, ct);
        await reservations.ReleaseAsync(row, ct);
        var terms = await ownership.TermsAsync(season, subject, ct);
        ApiFault.Require(terms.Price == row.SlavePrice && terms.Debt.ToString(CultureInfo.InvariantCulture) == row.SlaveDebt
            && terms.Wealth == (first ? row.InitiatorCurrency : row.RecipientCurrency)
            && lines.Count == terms.Items.Length && terms.Items.All(h => lines.GetValueOrDefault(h.Id) == PermitService.Offered(h)),
            409, "trade_changed", "Assets, debt or price changed. Cancel and create a new offer.");
        await ownership.PurchaseAsync(season, buyer, subject, terms, row.Id, null, ct);
        row.State = "completed";
        row.EndReason = "Ownership transferred.";
    }
}
