using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Groups;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Permits;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using Xunit;
using GroupProfile = AmorRP.Contracts.Groups.Group;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Staged_hunts_keep_rewards_on_injury_and_charge_once()
    {
        var ct = TestContext.Current.CancellationToken;
        using var f = Factory(); await Migrate(f);
        using var gm = f.CreateClient(); var id = (await Login(gm, "74100")).Character.Id; var season = await Create(gm);
        var root = $"/api/v2/seasons/{season.Id}";
        await ChangeCraftingLimits(gm, season, id, new(Gathering: 8));
        var recipe = await Recipe(gm, season);
        var status = new StatusEffect(Guid.NewGuid(), 0, "Sprain", 300, "hunting-risk", 20, null, null);
        status = await Command<StatusEffect>(gm, HttpMethod.Put, root + "/status-effects/" + status.Id, status);
        var firstStage = new HuntingStage("Meadow", 1, 100, [new(recipe.Id, 5)], [new(3, [status.Reference()], 1)]);
        var secondStage = new HuntingStage("Deep woods", 2, 100, [new(recipe.Id, 1)], [new(2, [], 1)]);
        var policy = new HuntingPolicy([firstStage, secondStage]);
        var saved = await Command<HuntingSettings>(gm, HttpMethod.Put, root + "/hunting", new HuntingSettingsEdit(0, policy));
        var key = Guid.CreateVersion7(clock.GetUtcNow());
        for (var i = 0; i < 2; i++)
        {
            using var hunt = Request(HttpMethod.Post, root + "/hunting/runs", new HuntStart(saved.Version, 2), key);
            using var result = await gm.SendAsync(hunt, ct);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            var outcome = (await result.Content.ReadFromJsonAsync<CommandResult<HuntOutcome>>(ct))!.Result;
            Assert.Equal(1, outcome.InjuredAtStage);
            Assert.Equal(recipe.Id, Assert.Single(outcome.Rewards).DefinitionId);
            Assert.Equal(3, outcome.HpLost);
            Assert.Equal(new[] { "Sprain" }, outcome.Effects);
            Assert.Equal(6, outcome.Quota.Remaining);
        }
        saved = await Command<HuntingSettings>(gm, HttpMethod.Put, root + "/hunting",
            new HuntingSettingsEdit(saved.Version, new([firstStage with { InjuryChance = 0 }, secondStage with { InjuryChance = 30 }])));
        Assert.Equal(20m, saved.Routes[0].InjuryChance);
        Assert.Equal(60m, saved.Routes[1].InjuryChance);
        clock.UtcNow = clock.UtcNow.AddMinutes(6);
        var shortHunt = await Command<HuntOutcome>(gm, HttpMethod.Post, root + "/hunting/runs", new HuntStart(saved.Version, 1));
        Assert.Null(shortHunt.InjuredAtStage);
        Assert.Single(shortHunt.Rewards);
        Assert.Equal(5, shortHunt.Quota.Remaining);

        saved = await Command<HuntingSettings>(gm, HttpMethod.Put, root + "/hunting",
            new HuntingSettingsEdit(saved.Version, new([firstStage with { InjuryChance = 0 }, secondStage])));
        var longHunt = await Command<HuntOutcome>(gm, HttpMethod.Post, root + "/hunting/runs", new HuntStart(saved.Version, 2));
        Assert.Equal(2, longHunt.InjuredAtStage);
        Assert.Equal(2, longHunt.HpLost);
        Assert.Equal(2, longHunt.Rewards.Length);
        Assert.All(longHunt.Rewards, reward => Assert.Equal(recipe.Id, reward.DefinitionId));
        Assert.Equal(3, longHunt.Quota.Remaining);
        var holdings = (await gm.GetFromJsonAsync<HoldingPage>(root + "/inventory", ct))!;
        Assert.Equal(4, Assert.Single(holdings.Items, item => item.DefinitionId == recipe.Id).Quantity);
    }

    [Fact]
    public async Task Gm_can_award_private_tomes_and_tome_unlocks_stay_with_their_reader()
    {
        var ct = TestContext.Current.CancellationToken;
        using var f = Factory(); await Migrate(f);
        using var owner = f.CreateClient(); await Login(owner, "74110"); var season = await Create(owner);
        using var player = f.CreateClient(); var playerId = (await Login(player, "74111")).Character.Id; await Enroll(player, season);
        using var gm = f.CreateClient(); var gmId = (await Login(gm, "74112")).Character.Id; await Enroll(gm, season);
        await GrantHome(owner, season, gmId, ItemReward.Permission);
        await GrantPotions(owner, season, playerId);
        var root = $"/api/v2/seasons/{season.Id}";
        var group = await Command<GroupProfile>(owner, HttpMethod.Post, root + "/groups", new GroupWrite("Guild", ""));
        var guildClass = new SeasonClass(Guid.NewGuid(), "Guild Cook", "", ["items.cooking.create"], Visibility: "group", GroupId: group.Id);
        var privateClass = new SeasonClass(Guid.NewGuid(), "Warden", "", [], Visibility: "private");
        await Command<ClassSelection>(owner, HttpMethod.Put, root + "/classes/policy",
            new ClassPolicyEdit(1, new(2, 100, [guildClass, privateClass])));
        Assert.Empty((await player.GetFromJsonAsync<ClassSelection>(root + "/classes", ct))!.Policy.Classes);
        await Command<Receipt>(player, HttpMethod.Post, root + $"/groups/{group.Id}/join", new GroupJoin());

        var recipe = await Recipe(owner, season);
        var privateRecipe = await Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("potion", "Hidden potion", recipe.CategoryId, "", true, new(1, "drinks."), Private: true));
        var tomeCategory = (await owner.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items
            .Single(category => category.AllowedTypeIds.Contains(CraftingTypes.Tome)).Id;
        var craft = new PotionCreate(privateRecipe.Id, privateRecipe.Revision, 1);
        using (var request = Request(HttpMethod.Post, root + "/inventory/potions", craft))
        using (var denied = await player.SendAsync(request, ct)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var privateLesson = new DefinitionWrite(CraftingTypes.Tome, "Warden Tome", tomeCategory, "", true, new(1, ""),
            Private: true, TomeClassId: privateClass.Id);
        var tome = await Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions", privateLesson);
        var recipeTome = await Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions",
            privateLesson with { Name = "Potion Tome", TomeClassId = null, TomeRecipeId = privateRecipe.Id });
        using (var request = Request(HttpMethod.Post, root + "/inventory/rewards", new ItemReward(playerId, tome.Id, tome.Revision, 1)))
        using (var denied = await player.SendAsync(request, ct)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        foreach (var lesson in new[] { tome, recipeTome })
        {
            var reward = await Command<Holding>(gm, HttpMethod.Post, root + "/inventory/rewards", new ItemReward(playerId, lesson.Id, lesson.Revision, 1));
            await Command<ConsumptionResult>(player, HttpMethod.Post, root + $"/inventory/{reward.Id}/use", new ConsumptionRequest(reward.Version, false, ""));
        }
        var state = (await player.GetFromJsonAsync<ClassSelection>(root + "/classes", ct))!;
        Assert.Equal(2, state.Policy.Classes.Length);
        await Command<ClassSelection>(player, HttpMethod.Put, root + "/classes/selection",
            new ClassSelectionEdit(state.PolicyVersion, state.SelectionVersion, [guildClass.Id, privateClass.Id], 0));
        await Command<ProductionResult>(player, HttpMethod.Post, root + "/inventory/potions", craft);

        await Command<Receipt>(player, HttpMethod.Delete, root + $"/groups/{group.Id}/membership");
        var after = (await player.GetFromJsonAsync<ClassSelection>(root + "/classes", ct))!;
        Assert.Equal(privateClass.Id, Assert.Single(after.Selected));
        Assert.Equal(privateClass.Id, Assert.Single(after.Policy.Classes).Id);
        var moderatorItems = (await gm.GetFromJsonAsync<DefinitionPage>(root + "/item-definitions", ct))!.Items;
        Assert.False(Assert.Single(moderatorItems, item => item.Id == privateRecipe.Id).CanCraft);
    }

    [Fact]
    public async Task Private_permits_show_affordability_and_settle_without_a_second_player_request()
    {
        var ct = TestContext.Current.CancellationToken;
        using var f = Factory(); await Migrate(f);
        using var buyer = f.CreateClient(); var buyerId = (await Login(buyer, "74120")).Character.Id; var season = await Create(buyer);
        using var target = f.CreateClient(); var targetId = (await Login(target, "74121")).Character.Id; await Enroll(target, season);
        var group = await TreasuryGroup(buyer, season);
        var path = $"/api/v2/seasons/{season.Id}/permits";
        var purchasePath = path + "/private-purchases";
        var quotePath = purchasePath + $"?characterId={targetId}&groupId={group.Id}";
        await Command<PermitPolicy>(buyer, HttpMethod.Put, path + "/policy", new PermitPolicy("25", true));
        var quote = (await buyer.GetFromJsonAsync<PrivatePermitPrice>(quotePath, ct))!;
        Assert.Equal("25", quote.Total);
        Assert.False(quote.CanAfford);
        using (var request = Request(HttpMethod.Post, purchasePath, new PermitPurchase(targetId, group.Id, quote.Total)))
        using (var denied = await buyer.SendAsync(request, ct)) Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        await Fund(buyer, season, buyerId, "30");
        await TreasuryMove(buyer, season, group, "30");
        await Fund(buyer, season, targetId, "5");
        Assert.True((await buyer.GetFromJsonAsync<PrivatePermitPrice>(quotePath, ct))!.CanAfford);
        var permit = await Command<OwnershipPermit>(buyer, HttpMethod.Post, purchasePath, new PermitPurchase(targetId, group.Id, quote.Total));
        Assert.True(permit.Private);
        Assert.Equal(targetId, permit.CharacterId);
        Assert.Equal("0", (await OwnBalance(target, season)).Owned);
        Assert.Equal("5", (await OwnBalance(buyer, season)).Owned);
        Assert.True(Assert.Single((await target.GetFromJsonAsync<PermitShop>(path, ct))!.Permits).Private);
    }
}
