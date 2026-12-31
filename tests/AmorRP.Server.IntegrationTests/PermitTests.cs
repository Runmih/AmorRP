using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using AmorRP.Contracts.Trading;
using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Groups;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Permits;
using Xunit;
using GroupProfile = AmorRP.Contracts.Groups.Group;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Personal_ownership_migration_assigns_group_owner_and_unlocks_billing()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        using var subject = factory.CreateClient();
        var ownerId = (await Login(owner, "21815")).Character.Id;
        var season = await Create(owner);
        var group = await TreasuryGroup(owner, season);
        var id = (await Login(subject, "21816")).Character.Id;
        await Enroll(subject, season);
        await TrustBilling(subject, season, group);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AmorDbContext>();
        await db.GetService<IMigrator>().MigrateAsync("20261231200336_ShopPresentation", ct);
        var sale = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO permit_offers ("CommunityId","Id","CharacterId","BuyerId","GroupId","Private","Status","ExpiresAt")
            VALUES ({season.Id},{sale},{id},{ownerId},{group.Id},false,'completed',now());
            INSERT INTO ownership_permits ("CommunityId","Id","CharacterId","GroupId","RegisteredAt")
            VALUES ({season.Id},{sale},{id},{group.Id},now());
            UPDATE group_trusts SET "PermitLocked" = true WHERE "CommunityId" = {season.Id} AND "CharacterId" = {id};
            """, ct);
        await db.Database.MigrateAsync(ct);
        var record = await db.OwnershipPermits.SingleAsync(x => x.Id == sale, ct);
        Assert.Equal(ownerId, record.OwnerId);
        Assert.Null(record.ReleasedAt);
        var trust = await db.GroupTrusts.SingleAsync(x => x.GroupId == group.Id && x.CharacterId == id, ct);
        Assert.False(trust.PermitLocked || trust.Trusted);
    }

    [Fact]
    public async Task Player_can_withdraw_and_relist_and_purchase_moves_available_currency_to_player()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        using var subject = factory.CreateClient();
        var ownerId = (await Login(owner, "21810")).Character.Id;
        var season = await Create(owner);

        var id = (await Login(subject, "21811")).Character.Id;
        await Enroll(subject, season);
        var path = $"/api/v2/seasons/{season.Id}/permits";
        await Command<PermitPolicy>(owner, HttpMethod.Put, path + "/policy", new PermitPolicy("20", true));
        await Fund(owner, season, ownerId, "30");

        await Fund(owner, season, id, "8");
        using (var request = Request(HttpMethod.Post, path + "/listings", new PermitListingEdit(ownerId)))
        using (var denied = await subject.SendAsync(request, ct)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var offer = await Command<PermitListing>(subject, HttpMethod.Post, path + "/listings", new PermitListingEdit(id));
        Assert.Equal("8", offer.Wealth);
        await Command<PermitListing>(subject, HttpMethod.Put, path + "/listings/mine", new PermitListingConsent(false), offer.Etag);
        Assert.Empty((await owner.GetFromJsonAsync<PermitShop>(path, ct))!.Listings);
        await Command<PermitListing>(subject, HttpMethod.Post, path + "/listings", new PermitListingEdit(id));
        await Command<PermitPolicy>(owner, HttpMethod.Put, path + "/policy", new PermitPolicy("20", true, "listings"));
        Assert.Empty((await owner.GetFromJsonAsync<PermitShop>(path, ct))!.Listings);
        var next = await Command<PermitListing>(subject, HttpMethod.Post, path + "/listings", new PermitListingEdit(id));
        await Command<OwnershipPermit>(owner, HttpMethod.Post, path + "/purchases", new PermitPurchase(id, null, next.Total), next.Etag);
        Assert.Equal("0", (await OwnBalance(subject, season)).Owned);
        Assert.Equal("18", (await OwnBalance(owner, season)).Owned);
    }

    [Fact]
    public async Task Moderator_listing_is_immediately_buyable_and_settles_debt_once()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        var ownerId = (await Login(owner, "21300")).Character.Id;
        var season = await Create(owner);
        var buyerGroup = await TreasuryGroup(owner, season, "Purchasing group");
        var creditor = await TreasuryGroup(owner, season, "Creditor group");
        var path = $"/api/v2/seasons/{season.Id}/permits";
        await Fund(owner, season, ownerId, "70");

        await Command<PermitPolicy>(owner, HttpMethod.Put, path + "/policy", new PermitPolicy("20", true));
        await DebtPolicy(owner, season, true);
        var effect = new MoodleEffect("Registered", "Permit is active.", 200001, 30, true);
        await Command<OwnershipEffectPolicy>(owner, HttpMethod.Put, $"/api/v2/seasons/{season.Id}/ownership-effect",
            new OwnershipEffectPolicy(1, effect));

        using var subject = factory.CreateClient();
        var subjectId = (await Login(subject, "21301")).Character.Id;
        await Enroll(subject, season);
        await TrustBilling(subject, season, creditor);
        await Charge(owner, season, creditor, subjectId, "15");
        var listing = await Command<PermitListing>(owner, HttpMethod.Post, path + "/listings", new PermitListingEdit(subjectId));
        var purchasePath = path + "/purchases";
        var purchase = new PermitPurchase(subjectId, null, "35");
        Assert.Equal("listed", listing.Status);
        Assert.Equal("35", listing.Total);
        Assert.Equal(listing, Assert.Single((await owner.GetFromJsonAsync<PermitShop>(path, ct))!.Listings));
        using (var req = Request(HttpMethod.Post, purchasePath, purchase, etag: "\"outdated\""))
        using (var denied = await owner.SendAsync(req, ct))
            Assert.Equal(HttpStatusCode.PreconditionFailed, denied.StatusCode);
        using (var req = Request(HttpMethod.Post, purchasePath, purchase with { ExpectedTotal = "20" }, etag: listing.Etag))
        using (var denied = await owner.SendAsync(req, ct))
            Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        var key = Guid.CreateVersion7(clock.UtcNow);
        using var buyRequest = Request(HttpMethod.Post, purchasePath, purchase, key, listing.Etag);
        using var competingRequest = Request(HttpMethod.Post, purchasePath, purchase, etag: listing.Etag);
        var results = await Task.WhenAll(owner.SendAsync(buyRequest, ct), owner.SendAsync(competingRequest, ct));
        using var bought = Assert.Single(results, x => x.IsSuccessStatusCode);
        using var lost = Assert.Single(results, x => x.StatusCode == HttpStatusCode.Conflict);
        var permit = (await bought.Content.ReadFromJsonAsync<CommandResult<OwnershipPermit>>(ct))!.Result;
        var winningKey = results[0].IsSuccessStatusCode ? key : Guid.Parse(competingRequest.Headers.GetValues("Idempotency-Key").Single());
        using (var req = Request(HttpMethod.Post, purchasePath, purchase, winningKey, listing.Etag))
        using (var replay = await owner.SendAsync(req, ct))
        {
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
            Assert.Equal(permit, (await replay.Content.ReadFromJsonAsync<CommandResult<OwnershipPermit>>(ct))!.Result);
        }
        var shop = (await owner.GetFromJsonAsync<PermitShop>(path, ct))!;
        Assert.Empty(shop.Listings);
        Assert.Equal(permit.Id, Assert.Single(shop.Permits).Id);
        Assert.Equal(subjectId, permit.CharacterId);
        const string effectsPath = "/api/v2/me/moodle-effects";
        var granted = Assert.Single((await subject.GetFromJsonAsync<MoodleGrants>(effectsPath, ct))!.Active);
        Assert.Equal(effect, granted.Effect);
        Assert.Null(granted.ExpiresAt);
        Assert.Empty((await owner.GetFromJsonAsync<MoodleGrants>(effectsPath, ct))!.Active);
        var groupPath = TreasuryPath(season, buyerGroup)[..^9];
        var group = (await subject.GetFromJsonAsync<GroupProfile>(groupPath, ct))!;
        Assert.False(group.BillingTrustLocked || group.IsTrusted);
        Assert.Equal("35", (await OwnBalance(owner, season)).Owned);
        Assert.Equal("15", (await owner.GetFromJsonAsync<TreasuryBalance>(TreasuryPath(season, creditor), ct))!.Owned);
        Assert.Equal("0", (await subject.GetFromJsonAsync<BillPage>($"/api/v2/seasons/{season.Id}/bills/mine", ct))!.TotalOutstanding);
        await Command<OwnershipPermit>(owner, HttpMethod.Delete, path + "/" + permit.Id);
        Assert.False((await subject.GetFromJsonAsync<GroupProfile>(groupPath, ct))!.BillingTrustLocked);
        var after = (await subject.GetFromJsonAsync<MoodleGrants>(effectsPath, ct))!;
        Assert.Empty(after.Active);
        Assert.Equal(granted.Id, Assert.Single(after.Remove));
    }
    [Fact]
    public async Task Private_permit_accepts_and_settles_once_with_the_authorized_price()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var buyer = factory.CreateClient();
        var buyerId = (await Login(buyer, "21310")).Character.Id;
        var season = await Create(buyer);

        var path = $"/api/v2/seasons/{season.Id}/permits";
        await Fund(buyer, season, buyerId, "60");

        await Command<PermitPolicy>(buyer, HttpMethod.Put, path + "/policy", new PermitPolicy("20", true));
        using var subject = factory.CreateClient();
        var subjectId = (await Login(subject, "21311")).Character.Id;
        await Enroll(subject, season);
        await Fund(buyer, season, subjectId, "8");
        var books = (await subject.GetFromJsonAsync<CategoryPage>($"/api/v2/seasons/{season.Id}/categories", ct))!.Items.Single(x => x.Name == "Books");
        var letter = (await Command<ProductionResult>(subject, HttpMethod.Post, $"/api/v2/seasons/{season.Id}/inventory/letters", new LetterCreate(books.Id, "Test", "Private", "note"))).Holding;
        var trades = $"/api/v2/seasons/{season.Id}/trades";
        var trade = await Command<Trade>(buyer, HttpMethod.Post, trades, new TradeCreate(subjectId));
        trade = await TradeCommand(subject, season, trade, "accept");
        var url = $"{trades}/{trade.Id}/offers/mine";
        trade = await Command<Trade>(subject, HttpMethod.Put, url, new TradeOfferWrite(trade.Revision, season.Currency.Id, "0", [], true));
        Assert.Equal(subjectId, trade.SlaveId);
        Assert.Equal(letter.Id, Assert.Single(trade.Recipient.Items).HoldingId);
        Assert.Equal("12", trade.Initiator.CurrencyAmount);
        Assert.Equal("8", trade.Recipient.CurrencyAmount);
        foreach (var self in new[] { true, false })
        {
            using var req = Request(HttpMethod.Put, url, new TradeOfferWrite(trade.Revision, season.Currency.Id, "1", [], self));
            using var denied = await buyer.SendAsync(req, ct);
            Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        }
        trade = await TradeCommand(subject, season, trade, "confirm");
        trade = await TradeCommand(buyer, season, trade, "confirm");
        trade = await TradeCommand(buyer, season, trade, "final-confirm");
        await Command<PermitPolicy>(buyer, HttpMethod.Put, path + "/policy", new PermitPolicy("21", true));
        using (var req = Request(HttpMethod.Post, $"{trades}/{trade.Id}/final-confirm", new TradeRevision(trade.Revision)))
        using (var stale = await subject.SendAsync(req, ct))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        await Command<PermitPolicy>(buyer, HttpMethod.Put, path + "/policy", new PermitPolicy("20", true));
        trade = await TradeCommand(subject, season, trade, "final-confirm");
        Assert.Equal("completed", trade.State);
        Assert.Equal("48", (await OwnBalance(buyer, season)).Owned);
        Assert.Equal(1, (await CurrentHolding(buyer, season, letter.Id)).Quantity);
        Assert.Equal("0", (await OwnBalance(subject, season)).Owned);
        var owned = Assert.Single((await buyer.GetFromJsonAsync<PermitShop>(path, ct))!.Permits);
        Assert.True(owned.Private);
        Assert.Equal(buyerId, owned.OwnerId);
        await Command<PermitPolicy>(buyer, HttpMethod.Put, path + "/policy", new PermitPolicy("20", false));
        Assert.Single((await buyer.GetFromJsonAsync<PermitShop>(path, ct))!.Permits);
        await Command<PermitPolicy>(buyer, HttpMethod.Put, path + "/policy", new PermitPolicy("20", false, "ownership"));
        Assert.Empty((await buyer.GetFromJsonAsync<PermitShop>(path, ct))!.Permits);
    }
}
