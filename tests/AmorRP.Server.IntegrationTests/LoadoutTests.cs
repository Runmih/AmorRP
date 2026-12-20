using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Loadout_routes_shields_and_two_handed_weapons_and_consumes_only_the_equipped_potion()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var client = factory.CreateClient();
        await Login(client, "28422");
        var season = await Create(client);
        var root = $"/api/v2/seasons/{season.Id}";
        var categories = (await client.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items;
        var metal = Assert.Single(categories, category => category.AllowedTypeIds.Contains("shield")).Id;
        var shieldRecipe = await Command<Definition>(client, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("shield", "Shield", metal, "", true, new(1, ""), Gear: new("shield", null, 2)));
        var weaponRecipe = await Command<Definition>(client, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("weapon", "Greatsword", metal, "", true, new(1, ""), Gear: new("melee", "STR", 0, 2, 6, true)));
        async Task<Holding> Craft(Definition recipe, int quantity = 1) =>
            (await Command<ProductionResult>(client, HttpMethod.Post, root + "/inventory/potions",
                new PotionCreate(recipe.Id, recipe.Revision, quantity))).Holding;

        var shield = await Craft(shieldRecipe);
        var weapon = await Craft(weaponRecipe);
        var potion = await Craft(await Recipe(client, season, cost: 1), 2);
        var sheet = (await client.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        var gearPath = root + "/combat/equipment";
        async Task<CombatSheet> Equip(string slot, Holding holding) =>
            await Command<CombatSheet>(client, HttpMethod.Put, gearPath, new CombatEquip(sheet.Version, slot, holding.Id));

        var baseAc = sheet.ArmorClass;
        sheet = await Equip("offhand", shield);
        Assert.Equal(baseAc + 2, sheet.ArmorClass);
        Assert.Equal(shield.Id, sheet.OffHand!.HoldingId);
        sheet = await Equip("weapon", weapon);
        Assert.True(sheet.Weapon!.Gear.TwoHanded);
        Assert.Null(sheet.OffHand);
        Assert.Equal(baseAc, sheet.ArmorClass);
        using (var blocked = Request(HttpMethod.Put, gearPath, new CombatEquip(sheet.Version, "offhand", shield.Id)))
        using (var response = await client.SendAsync(blocked, ct)) Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        Assert.Empty(sheet.Potions!);
        using (var locked = Request(HttpMethod.Put, gearPath, new CombatEquip(sheet.Version, "potion1", potion.Id)))
        using (var response = await client.SendAsync(locked, ct)) Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var trainee = new SeasonClass(Guid.NewGuid(), "Trainee", "", [], PotionSlots: 1);
        var medic = new SeasonClass(Guid.NewGuid(), "Medic", "", [], PotionSlots: 10);
        var settings = new ClassPolicy(2, 1000, [trainee, medic]);
        var policyPath = root + "/classes/policy";
        using (var invalid = Request(HttpMethod.Put, policyPath,
            new ClassPolicyEdit(1, settings with { Classes = [medic with { PotionSlots = CombatEquip.MaximumPotionSlots + 1 }] })))
        using (var response = await client.SendAsync(invalid, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var policy = await Command<ClassSelection>(client, HttpMethod.Put, policyPath, new ClassPolicyEdit(1, settings));
        await Command<ClassSelection>(client, HttpMethod.Put, root + "/classes/selection",
            new ClassSelectionEdit(policy.PolicyVersion, policy.SelectionVersion, [trainee.Id, medic.Id], 0));
        sheet = (await client.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Equal(10, sheet.Potions!.Length);
        using (var locked = Request(HttpMethod.Put, gearPath, new CombatEquip(sheet.Version, "potion11", potion.Id)))
        using (var response = await client.SendAsync(locked, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        sheet = await Equip("potion1", potion);
        Assert.Equal(potion.Id, sheet.Potions![0]!.Id);
        sheet = await Equip("potion10", potion);
        Assert.Null(sheet.Potions![0]);
        Assert.Equal(potion.Id, sheet.Potions[9]!.Id);
        var usePath = root + $"/inventory/{potion.Id}/use";
        using (var stale = Request(HttpMethod.Post, usePath, new ConsumptionRequest(potion.Version, false, "", 0)))
        using (var response = await client.SendAsync(stale, ct)) Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var used = await Command<ConsumptionResult>(client, HttpMethod.Post, usePath, new ConsumptionRequest(potion.Version, false, "", 9));
        Assert.Equal(1, used.Holding.Available);
        var persisted = (await client.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Equal(1, persisted.Potions![9]!.Available);
        policy = await Command<ClassSelection>(client, HttpMethod.Put, policyPath,
            new ClassPolicyEdit(policy.PolicyVersion, settings with { Classes = [trainee, medic with { PotionSlots = 0 }] }));
        persisted = (await client.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Null(Assert.Single(persisted.Potions!));
        using (var removed = Request(HttpMethod.Post, usePath, new ConsumptionRequest(used.Holding.Version, false, "", 9)))
        using (var response = await client.SendAsync(removed, ct)) Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await Command<ClassSelection>(client, HttpMethod.Put, policyPath, new ClassPolicyEdit(policy.PolicyVersion, settings));
        persisted = (await client.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Equal(10, persisted.Potions!.Length);
        Assert.All(persisted.Potions, Assert.Null);
        Assert.Equal(1, (await CurrentHolding(client, season, potion.Id)).Available);
    }

    [Fact]
    public async Task Season_owner_can_publish_and_clear_a_valid_discord_invite()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "28423");
        var season = await Create(owner);
        var path = $"/api/v2/seasons/{season.Id}";
        string Etag() => AmorRP.Server.Infrastructure.Persistence.CommandStore.ETag("season", season.Id, season.Version);
        using (var invalid = Request(HttpMethod.Patch, path,
            new SeasonEdit(season.Name, season.Description, "https://discord.gg.example.com/abc"), etag: Etag()))
        using (var response = await owner.SendAsync(invalid, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        season = await Command<Season>(owner, HttpMethod.Patch, path,
            new SeasonEdit(season.Name, season.Description, "https://discord.com/invite/Test-Code"), Etag());
        Assert.Equal("https://discord.gg/Test-Code", season.DiscordInviteUrl);
        using var player = factory.CreateClient();
        await Login(player, "28424");
        Assert.Equal(season.DiscordInviteUrl, (await player.GetFromJsonAsync<Season>(path, ct))!.DiscordInviteUrl);
        using (var denied = Request(HttpMethod.Patch, path, new SeasonEdit(season.Name, season.Description, ""), etag: Etag()))
        using (var response = await player.SendAsync(denied, ct)) Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        season = await Command<Season>(owner, HttpMethod.Patch, path, new SeasonEdit(season.Name, season.Description, ""), Etag());
        Assert.Empty(season.DiscordInviteUrl);
    }
}
