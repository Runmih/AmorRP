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
using AmorRP.Server.Infrastructure.Persistence;
using Xunit;
using GroupProfile = AmorRP.Contracts.Groups.Group;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Private_reward_items_apply_their_revised_consumable_or_carried_effect()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "74200");
        var season = await Create(owner);
        using var player = factory.CreateClient();
        var actor = (await Login(player, "74201")).Character.Id;
        await Enroll(player, season);
        await ChangeCraftingLimits(owner, season, actor, new(Alchemy: 4));
        var root = $"/api/v2/seasons/{season.Id}";
        var categories = (await owner.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items;
        Guid Category(string type) => Assert.Single(categories, category => category.AllowedTypeIds.Contains(type)).Id;
        Task<StatusEffect> SaveEffect(StatusEffect effect) =>
            Command<StatusEffect>(owner, HttpMethod.Put, root + "/status-effects/" + effect.Id, effect);
        Task<Definition> Define(DefinitionWrite body) =>
            Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions", body);
        Task<Holding> Award(Definition definition, int quantity) =>
            Command<Holding>(owner, HttpMethod.Post, root + "/inventory/rewards", new ItemReward(actor, definition.Id, definition.Revision, quantity));
        Task<CombatRoll> Check() =>
            Command<CombatRoll>(player, HttpMethod.Post, root + "/combat/checks", new CombatCheck("STR"));
        Task<Holding> Discard(Holding holding) =>
            Command<Holding>(player, HttpMethod.Post, root + $"/inventory/{holding.Id}/discard", new DiscardRequest(holding.Quantity, holding.Version));

        var recovery = await SaveEffect(new(Guid.NewGuid(), 0, "Replenish supplies", 0, "recover", 3, null, null,
            Resource: "potion_points", AllowOverflow: true));
        var supplyDraft = new DefinitionWrite(CraftingTypes.RewardSupply, "Supply crate", Category(CraftingTypes.RewardSupply), "", true,
            new(1, ""), StatusEffect: recovery.Reference());
        using (var invalid = Request(HttpMethod.Post, root + "/item-definitions", supplyDraft with { AppliesWhileCarried = true }))
        using (var response = await owner.SendAsync(invalid, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using (var invalid = Request(HttpMethod.Post, root + "/item-definitions", supplyDraft with { StatusEffect = null }))
        using (var response = await owner.SendAsync(invalid, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var supply = await Define(supplyDraft);
        Assert.True(supply.Private);
        Assert.False(supply.CanCraft);
        Assert.False(supply.AppliesWhileCarried);
        Assert.DoesNotContain((await player.GetFromJsonAsync<DefinitionPage>(root + "/item-definitions", ct))!.Items, item => item.Id == supply.Id);
        using (var craft = Request(HttpMethod.Post, root + "/inventory/potions", new PotionCreate(supply.Id, supply.Revision, 1)))
        using (var response = await owner.SendAsync(craft, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var crate = await Award(supply, 1);
        var result = await Command<ConsumptionResult>(player, HttpMethod.Post, root + $"/inventory/{crate.Id}/use",
            new ConsumptionRequest(crate.Version, false, ""));
        Assert.Equal(0, result.Holding.Quantity);
        Assert.Equal(7, Assert.Single((await player.GetFromJsonAsync<Quotas>(root + "/quotas", ct))!.Items,
            quota => quota.Kind == "potion_points").Remaining);
        var heal = await SaveEffect(new(Guid.NewGuid(), 0, "Overflow healing", 0, "recover", 2, null, null,
            Resource: "hp", AllowOverflow: true));
        var healingSupply = await Define(supplyDraft with { Name = "Health supplies", StatusEffect = heal.Reference() });
        var healingCrate = await Award(healingSupply, 1);
        await Command<ConsumptionResult>(player, HttpMethod.Post, root + $"/inventory/{healingCrate.Id}/use",
            new ConsumptionRequest(healingCrate.Version, false, ""));
        var vitals = (await player.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Equal(vitals.MaxHitPoints + 2, vitals.HitPoints);

        var focus = await SaveEffect(new(Guid.NewGuid(), 0, "Focus", 30, "check", 2, "STR",
            new("Focused", "Carrying a charm.", 200001, 30, false)));
        var charmDraft = new DefinitionWrite(CraftingTypes.OtherItem, "Charm", Category(CraftingTypes.OtherItem), "", true,
            new(1, ""), StatusEffect: focus.Reference(), AppliesWhileCarried: true);
        var charm = await Define(charmDraft);
        var original = await Award(charm, 2);
        Assert.Equal(2, (await Check()).StatusModifier);
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        Assert.Equal(2, (await Check()).StatusModifier);
        Assert.Null(Assert.Single((await player.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active).ExpiresAt);
        using (var use = Request(HttpMethod.Post, root + $"/inventory/{original.Id}/use", new ConsumptionRequest(original.Version, false, "")))
        using (var response = await player.SendAsync(use, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        focus = await SaveEffect(focus with { Amount = 3 });
        var revised = await Command<Definition>(owner, HttpMethod.Patch, root + "/item-definitions/" + charm.Id,
            charmDraft with { StatusEffect = focus.Reference() }, CommandStore.ETag("definition", charm.Id, charm.Revision));
        Assert.Equal(3, (await Check()).StatusModifier);
        var newest = await Award(revised, 1);
        var sheet = (await player.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        var carried = Assert.Single(sheet.ActiveEffects!);
        Assert.True(carried.WhileCarried);
        Assert.Equal(3, carried.Amount);
        await Discard(newest);
        if (newest.Id != original.Id)
        {
            Assert.Equal(3, (await Check()).StatusModifier);
            await Discard((await player.GetFromJsonAsync<HoldingDetails>(root + $"/inventory/{original.Id}", ct))!.Holding);
        }
        Assert.Equal(0, (await Check()).StatusModifier);
        Assert.Empty((await player.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active);
    }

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

        var currencyStage = firstStage with { Rewards = [new(Guid.Empty, 1, CurrencyAmount: 25)] };
        saved = await Command<HuntingSettings>(gm, HttpMethod.Put, root + "/hunting",
            new HuntingSettingsEdit(saved.Version, new([currencyStage])));
        var ownBalancePath = root + $"/members/{id}/balances";
        var before = Assert.Single((await gm.GetFromJsonAsync<BalancePage>(ownBalancePath, ct))!.Items);
        var currencyKey = Guid.CreateVersion7(clock.GetUtcNow());
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var hunt = Request(HttpMethod.Post, root + "/hunting/runs", new HuntStart(saved.Version, 1), currencyKey);
            using var response = await gm.SendAsync(hunt, ct);
            response.EnsureSuccessStatusCode();
            var outcome = (await response.Content.ReadFromJsonAsync<CommandResult<HuntOutcome>>(ct))!.Result;
            Assert.Equal(25, Assert.Single(outcome.Rewards).CurrencyAmount);
            Assert.Equal(1, outcome.InjuredAtStage);
            Assert.Equal(2, outcome.Quota.Remaining);
        }
        var after = Assert.Single((await gm.GetFromJsonAsync<BalancePage>(ownBalancePath, ct))!.Items);
        Assert.Equal(long.Parse(before.Owned) + 25, long.Parse(after.Owned));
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
            var counts = await gm.GetFromJsonAsync<Dictionary<Guid, long>>(root + $"/inventory/rewards/{playerId}", ct);
            Assert.Equal(1L, counts![lesson.Id]);
            using var hiddenCounts = await player.GetAsync(root + $"/inventory/rewards/{playerId}", ct);
            Assert.Equal(HttpStatusCode.Forbidden, hiddenCounts.StatusCode);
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
