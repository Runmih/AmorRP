using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Trading;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Thirty_item_slots_allow_merges_writing_and_full_inventory_swaps()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        var identity = await Login(owner, "65541");
        var season = await Create(owner);
        using var guest = factory.CreateClient();
        var guestIdentity = await Login(guest, "65542");
        await Enroll(guest, season);
        await GrantPotions(owner, season, guestIdentity.Character.Id);
        await ChangeCraftingLimits(owner, season, identity.Character.Id, new(Alchemy: 100));

        var root = $"/api/v2/seasons/{season.Id}";
        var inventory = root + "/inventory";
        Task<HoldingPage?> ReadBag(HttpClient client) => client.GetFromJsonAsync<HoldingPage>(inventory, ct);
        var categories = (await owner.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items;
        var potionCategory = Assert.Single(categories, x => x.AllowedTypeIds.Contains("potion")).Id;
        var bookCategory = Assert.Single(categories, x => x.Name == "Books").Id;
        Task<Definition> Define(string name, int? cap = null) => Command<Definition>(owner, HttpMethod.Post,
            root + "/item-definitions", new DefinitionWrite("potion", name, potionCategory, "A test potion.", true, new(1, "Drinks the potion."), MaxStackSize: cap));
        Task<ProductionResult> Craft(HttpClient client, Definition recipe, int quantity = 1) =>
            Command<ProductionResult>(client, HttpMethod.Post, inventory + "/potions", new PotionCreate(recipe.Id, recipe.Revision, quantity));

        var singles = await Define("Single-dose vial", 1);
        var blend = await Define("Stackable blend");
        var guestRecipe = await Define("Guest potion");
        var outgoing = (await Craft(owner, singles, InventorySlots.Capacity - 1)).Holding;
        var stack = (await Craft(owner, blend)).Holding;
        var merged = (await Craft(owner, blend)).Holding;
        Assert.Equal(stack.Id, merged.Id);
        Assert.Equal(2, merged.Quantity);
        var book = (await Command<ProductionResult>(owner, HttpMethod.Post, inventory + "/letters",
            new LetterCreate(bookCategory, "Field journal", "Notes", "book"))).Holding;
        Assert.Equal(InventorySlots.Capacity + 1, (await ReadBag(owner))!.Items.Length);

        using (var overflow = Request(HttpMethod.Post, inventory + "/potions", new PotionCreate(singles.Id, singles.Revision, 1)))
        using (var response = await owner.SendAsync(overflow, ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("inventory_full", await response.Content.ReadAsStringAsync(ct));
        }
        var quotas = (await owner.GetFromJsonAsync<Quotas>(root + "/quotas", ct))!;
        Assert.Equal(InventorySlots.Capacity + 1, Assert.Single(quotas.Items, x => x.Kind == "potion_points").Used);

        var incoming = (await Craft(guest, guestRecipe)).Holding;
        async Task<Trade> ConfirmGift(Holding? exchange)
        {
            var trade = await Command<Trade>(guest, HttpMethod.Post, root + "/trades", new TradeCreate(identity.Character.Id));
            trade = await TradeCommand(owner, season, trade, "accept");
            trade = await Offer(guest, season, trade, "0", new TradeLine(incoming.Id, 1));
            if (exchange != null) trade = await Offer(owner, season, trade, "0", new TradeLine(exchange.Id, 1));
            trade = await TradeCommand(guest, season, trade, "confirm");
            trade = await TradeCommand(owner, season, trade, "confirm");
            return await TradeCommand(guest, season, trade, "final-confirm");
        }
        var gift = await ConfirmGift(null);
        using (var overflow = Request(HttpMethod.Post, root + $"/trades/{gift.Id}/final-confirm", new TradeRevision(gift.Revision)))
        using (var response = await owner.SendAsync(overflow, ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("inventory_full", await response.Content.ReadAsStringAsync(ct));
        }
        await TradeCommand(owner, season, gift, "cancel");
        var swap = await ConfirmGift(outgoing);
        swap = await TradeCommand(owner, season, swap, "final-confirm");
        Assert.Equal("completed", swap.State);
        var items = (await ReadBag(owner))!.Items;
        Assert.Equal(InventorySlots.Capacity, items.Count(item => item.LetterId == null));
        Assert.Contains(items, item => item.DefinitionId == guestRecipe.Id);
        Assert.Contains(items, item => item.Id == book.Id);
    }
}
