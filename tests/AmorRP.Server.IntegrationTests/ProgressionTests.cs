using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Tomes_teach_once_and_ability_points_are_spent_once_and_restored_by_consumables()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "72601");
        using var reader = factory.CreateClient();
        var actor = (await Login(reader, "72602")).Character.Id;
        var season = await Create(owner);
        var root = $"/api/v2/seasons/{season.Id}";
        var combat = root + "/combat";
        var categories = (await owner.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items;
        var tomeCategory = Assert.Single(categories, category => category.AllowedTypeIds.Contains("tome")).Id;
        var skill = new CombatSkill(Guid.NewGuid(), "First Aid", "", "skill", "heal", "self", "automatic", "WIS", 10,
            [new("healing", 1, 1)], ApCost: 6);
        var library = await Command<SkillLibrary>(owner, HttpMethod.Put, combat + "/skills", new SkillLibrary(1, [skill]));
        var use = new SkillUse(skill.Id, library.Version, null);
        await Reject(reader, combat + "/skill-uses", use, HttpStatusCode.Forbidden);
        var write = new DefinitionWrite("tome", "First Aid Tome", tomeCategory, "", true, new(1, ""), TomeSkillId: skill.Id);
        var definition = await Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions", write);
        Assert.Equal(new TomeLesson(skill.Id, skill.Name), definition.Lesson);
        using (var remove = Request(HttpMethod.Put, combat + "/skills", library with { Skills = [] }))
        using (var rejected = await owner.SendAsync(remove, ct)) Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        var produced = await Command<ProductionResult>(reader, HttpMethod.Post, root + "/inventory/potions", new PotionCreate(definition.Id, definition.Revision, 2));
        Assert.Equal("letters", produced.Quota.Kind);
        var item = produced.Holding;
        var readPath = root + $"/inventory/{item.Id}/use";
        var learned = await Command<ConsumptionResult>(reader, HttpMethod.Post, readPath, new ConsumptionRequest(item.Version, false, ""));
        Assert.Equal(1, learned.Holding.Quantity);
        Assert.Equal("Learned First Aid", learned.StatusOutcome);
        await Reject(reader, readPath, new ConsumptionRequest(learned.Holding.Version, false, ""), HttpStatusCode.Conflict);
        Assert.Equal(1, (await reader.GetFromJsonAsync<HoldingDetails>(root + $"/inventory/{item.Id}", ct))!.Holding.Quantity);
        var sheet = (await reader.GetFromJsonAsync<CombatSheet>(combat, ct))!;
        var known = Assert.Single(sheet.Skills!);
        Assert.Equal(skill.Id, known.Id);
        Assert.Equal(6, known.ApCost);
        Assert.Equal(10, sheet.AbilityPoints);

        var key = Guid.CreateVersion7(clock.GetUtcNow());
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var request = Request(HttpMethod.Post, combat + "/skill-uses", use, key);
            using var response = await reader.SendAsync(request, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            if (attempt > 0) Assert.True(response.Headers.Contains("Idempotency-Replayed"));
        }
        await Reject(reader, combat + "/skill-uses", use, HttpStatusCode.Conflict);
        Assert.Equal(4, (await reader.GetFromJsonAsync<CombatSheet>(combat, ct))!.AbilityPoints);
        using (var remove = Request(HttpMethod.Put, combat + "/skills", library with { Skills = [] }))
        using (var rejected = await owner.SendAsync(remove, ct)) Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);

        var recover = new StatusEffect(Guid.NewGuid(), 0, "Energize", 0, "recover", 0, null, null, Resource: ProgressionRules.AbilityPoints, RestoreFull: true);
        recover = await Command<StatusEffect>(owner, HttpMethod.Put, root + "/status-effects/" + recover.Id, recover);
        var alchemy = Assert.Single(categories, category => category.AllowedTypeIds.Contains("potion")).Id;
        var potion = await Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("potion", "Energy potion", alchemy, "", true, new(1, "drinks an energy potion."), StatusEffect: recover.Reference()));
        await Enroll(reader, season);
        await GrantHome(owner, season, actor, "items.potion.create");
        var energy = (await Command<ProductionResult>(reader, HttpMethod.Post, root + "/inventory/potions", new PotionCreate(potion.Id, potion.Revision, 1))).Holding;
        var recovered = await Command<ConsumptionResult>(reader, HttpMethod.Post, root + $"/inventory/{energy.Id}/use", new ConsumptionRequest(energy.Version, false, ""));
        Assert.Equal("Restored 6 AP", recovered.StatusOutcome);
        Assert.Equal(10, (await reader.GetFromJsonAsync<CombatSheet>(combat, ct))!.AbilityPoints);
        Assert.Equal(actor, energy.CharacterId);

        async Task Reject(HttpClient client, string endpoint, object body, HttpStatusCode expected)
        {
            using var request = Request(HttpMethod.Post, endpoint, body);
            using var response = await client.SendAsync(request, ct);
            Assert.Equal(expected, response.StatusCode);
        }
    }

    [Fact]
    public async Task Permanent_upgrades_change_resources_once_and_active_modifiers_report_their_expiration()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        var actor = (await Login(owner, "72603")).Character.Id;
        var season = await Create(owner);
        var root = $"/api/v2/seasons/{season.Id}";
        var quotasPath = root + "/quotas";
        var before = (await owner.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        var quotas = (await owner.GetFromJsonAsync<Quotas>(quotasPath, ct))!;
        var alchemy = Assert.Single(quotas.Items, quota => quota.Kind == "potion_points");
        async Task<StatusEffect> Save(StatusEffect effect) =>
            await Command<StatusEffect>(owner, HttpMethod.Put, root + "/status-effects/" + effect.Id, effect);
        string TestPath(StatusEffect effect) => root + $"/status-effects/{effect.Id}/self-test";
        string Version(StatusEffect effect) => $"\"status-effect:{effect.Id:N}:{effect.Revision}\"";
        StatusEffect? hpUpgrade = null;
        foreach (var resource in new[] { "hp", "ap", "ac", "movement", "CON", "potion_points" })
        {
            var effect = await Save(new(Guid.NewGuid(), 0, "Training", 0, "upgrade", 2, null, null, Resource: resource));
            await Command<StatusEffect>(owner, HttpMethod.Post, TestPath(effect), etag: Version(effect));
            if (resource == "hp") hpUpgrade = effect;
        }
        using (var retry = Request(HttpMethod.Post, TestPath(hpUpgrade!), etag: Version(hpUpgrade!)))
        using (var denied = await owner.SendAsync(retry, ct)) Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        var upgraded = (await owner.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Equal(before.MaxHitPoints + 3, upgraded.MaxHitPoints);
        Assert.Equal(upgraded.MaxHitPoints, upgraded.HitPoints);
        Assert.Equal(before.MaxAbilityPoints + 2, upgraded.MaxAbilityPoints);
        Assert.Equal(upgraded.MaxAbilityPoints, upgraded.AbilityPoints);
        Assert.Equal(before.ArmorClass + 2, upgraded.ArmorClass);
        Assert.Equal(before.Movement + 2, upgraded.Movement);
        Assert.Equal(before.Scores[2] + 2, upgraded.Scores[2]);
        quotas = (await owner.GetFromJsonAsync<Quotas>(quotasPath, ct))!;
        Assert.Equal(alchemy.Limit + 2, Assert.Single(quotas.Items, quota => quota.Kind == "potion_points").Limit);

        await Command<CombatSheet>(owner, HttpMethod.Put, root + $"/combat/health/{actor}", new CombatHealthEdit(2));
        var healing = await Save(new(Guid.NewGuid(), 0, "Mend", 0, "recover", 3, null, null, Resource: "hp"));
        await Command<StatusEffect>(owner, HttpMethod.Post, TestPath(healing), etag: Version(healing));
        var buff = await Save(new(Guid.NewGuid(), 0, "Focus", 60, "check", 2, "CON", null));
        await Command<StatusEffect>(owner, HttpMethod.Post, TestPath(buff), etag: Version(buff));
        var after = (await owner.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Equal(5, after.HitPoints);
        var active = Assert.Single(after.ActiveEffects!);
        Assert.Equal(("Focus", "check", 2, "CON"), (active.Name, active.Kind, active.Amount, active.Ability));
        Assert.InRange(Math.Abs((active.ExpiresAt - clock.UtcNow.AddSeconds(60)).TotalMilliseconds), 0, 1);
        clock.UtcNow = clock.UtcNow.AddSeconds(61);
        Assert.Empty((await owner.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!.ActiveEffects!);
    }
}
