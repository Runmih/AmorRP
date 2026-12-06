using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Status_skills_apply_on_success_and_only_the_strongest_bonus_and_penalty_count()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "21920");
        var season = await Create(owner);
        using var target = factory.CreateClient();
        var targetId = (await Login(target, "21921")).Character.Id;
        await Enroll(target, season);
        var root = $"/api/v2/seasons/{season.Id}";
        var statusPath = root + "/status-effects";
        var abilities = new List<CombatSkill>();
        foreach (var (name, amount) in new[] { ("Inspired", 2), ("Blessed", 4), ("Shaken", -1), ("Cursed", -3) })
        {
            var id = Guid.NewGuid();
            var visual = name == "Inspired" ? new MoodleEffect("Inspired", "", 200001, 90, false) : null;
            var draft = new StatusEffect(id, 0, name, 90, "check", amount, "STR", visual);
            using (var request = Request(HttpMethod.Put, statusPath + "/" + id, draft))
            using (var denied = await target.SendAsync(request, ct)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            var effect = await Command<StatusEffect>(owner, HttpMethod.Put, statusPath + "/" + id, draft);
            abilities.Add(new(Guid.NewGuid(), name, "", "spell", "spark", "selected", "automatic", "WIS", 15,
                "status", 0, 0, null, effect.Reference()));
        }
        var listed = (await target.GetFromJsonAsync<StatusEffect[]>(statusPath, ct))!;
        Assert.Equal(4, listed.Length);
        var safeDc = abilities[0] with { Id = Guid.NewGuid(), Name = "Harmless spell", Resolution = "save", RollAbility = "CON", SaveDc = 1 };
        abilities.Add(safeDc);
        var skillLibrary = await Command<SkillLibrary>(owner, HttpMethod.Put, root + "/combat/skills", new SkillLibrary(1, abilities.ToArray()));
        var caster = new SeasonClass(Guid.NewGuid(), "Caster", "", [], abilities.Select(skill => skill.Id).ToArray());
        var policy = await Command<ClassSelection>(owner, HttpMethod.Put, root + "/classes/policy",
            new ClassPolicyEdit(1, new(1, 1000, [caster])));
        await Command<ClassSelection>(owner, HttpMethod.Put, root + "/classes/selection",
            new ClassSelectionEdit(policy.PolicyVersion, 1, [caster.Id], 0));
        var before = (await target.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        await Command<CombatSheet>(target, HttpMethod.Post, root + "/combat/stats",
            new CombatAllocation(before.Version, [0, 0, 2, 0, 0, 0]));
        var resisted = await Command<SkillResult>(owner, HttpMethod.Post, root + "/combat/skill-uses",
            new SkillUse(safeDc.Id, skillLibrary.Version, targetId));
        Assert.False(resisted.Applied);
        Assert.Null(resisted.AppliedStatus);
        foreach (var skill in abilities.Take(4))
        {
            var used = await Command<SkillResult>(owner, HttpMethod.Post, root + "/combat/skill-uses",
                new SkillUse(skill.Id, skillLibrary.Version, targetId));
            Assert.Equal(skill.Name, used.AppliedStatus);
            Assert.Equal(0, used.Amount);
        }

        var roll = await Command<CombatRoll>(target, HttpMethod.Post, root + "/combat/checks", new CombatCheck("STR"));
        Assert.Equal(1, roll.StatusModifier);
        Assert.Equal(roll.Die + roll.Modifier + 1, roll.Total);
        var other = await Command<CombatRoll>(target, HttpMethod.Post, root + "/combat/checks", new CombatCheck("DEX"));
        Assert.Equal(0, other.StatusModifier);
        var targetMoodle = Assert.Single((await target.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active);
        Assert.Equal("Inspired", targetMoodle.Effect.Name);
        Assert.Empty((await owner.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active);
    }

    [Fact]
    public async Task Status_migration_preserves_old_recipe_and_active_moodle_id_and_expiry()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var client = factory.CreateClient();
        var actor = (await Login(client, "21922")).Character.Id;
        var season = await Create(client);
        var recipe = await Recipe(client, season);
        var made = await Command<ProductionResult>(client, HttpMethod.Post, $"/api/v2/seasons/{season.Id}/inventory/potions",
            new PotionCreate(recipe.Id, recipe.Revision, 1));
        var grantId = Guid.NewGuid();
        var expires = DateTimeOffset.FromUnixTimeSeconds(clock.UtcNow.ToUnixTimeSeconds()).AddMinutes(3);
        const string oldPayload = """{"Name":"Old warmth","Description":"Warm","IconId":200001,"DurationSeconds":300,"Debuff":false}""";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AmorDbContext>();
        await db.GetService<IMigrator>().MigrateAsync("20261126151959_ClassSkillLibrary", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE definition_revisions SET "MoodleEffectJson" = {oldPayload} WHERE "DefinitionId" = {recipe.Id};
            INSERT INTO moodle_grants ("CommunityId", "CharacterId", "Id", "EffectJson", "ExpiresAt")
            VALUES ({season.Id}, {actor}, {grantId}, {oldPayload}, {expires});
            """, ct);
        await db.Database.MigrateAsync(ct);
        var root = $"/api/v2/seasons/{season.Id}";
        var status = Assert.Single((await client.GetFromJsonAsync<StatusEffect[]>(root + "/status-effects", ct))!);
        var definition = (await client.GetFromJsonAsync<Definition>(root + $"/item-definitions/{recipe.Id}", ct))!;
        Assert.Equal(status, definition.StatusEffect);
        Assert.Equal("display", status.Modifier);
        var active = Assert.Single((await client.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active);
        Assert.Equal(grantId, active.Id);
        Assert.Equal(expires, active.ExpiresAt);
        Assert.Equal(status.Moodle, active.Effect);
        var consumed = await Command<ConsumptionResult>(client, HttpMethod.Post, root + $"/inventory/{made.Holding.Id}/use",
            new ConsumptionRequest(made.Holding.Version, false, ""));
        Assert.Equal(status, consumed.AppliedStatus);
    }

    [Fact]
    public async Task Self_test_uses_the_saved_effect_and_stale_potions_keep_their_dose()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "21923");
        var season = await Create(owner);
        var root = $"/api/v2/seasons/{season.Id}";
        var id = Guid.NewGuid();
        var statusPath = root + "/status-effects/" + id;
        var first = await Command<StatusEffect>(owner, HttpMethod.Put, statusPath,
            new StatusEffect(id, 0, "Warmth", 120, "display", 0, null, new("Warmth", "", 200001, 120, false)));
        var baseRecipe = await Recipe(owner, season, cost: 1);
        var recipe = await Command<Definition>(owner, HttpMethod.Patch, root + $"/item-definitions/{baseRecipe.Id}",
            new DefinitionWrite("potion", "Warmth potion", baseRecipe.CategoryId, "", true, new(1, "drinks a warmth potion."),
                StatusEffect: first.Reference(), MaxStackSize: 2), $"\"definition:{baseRecipe.Id:N}:1\"");
        await Command<ProductionResult>(owner, HttpMethod.Post, root + "/inventory/potions", new PotionCreate(recipe.Id, recipe.Revision, 5));
        var inventory = (await owner.GetFromJsonAsync<HoldingPage>(root + "/inventory?typeId=potion", ct))!.Items;
        Assert.Equal(new[] { 1, 2, 2 }, inventory.Select(stack => stack.Quantity).Order());
        var usedFirst = await Command<ConsumptionResult>(owner, HttpMethod.Post, root + $"/inventory/{inventory[0].Id}/use",
            new ConsumptionRequest(inventory[0].Version, false, ""));
        Assert.Equal(first, usedFirst.AppliedStatus);
        var stack = inventory[1];
        var latest = await Command<StatusEffect>(owner, HttpMethod.Put, statusPath,
            first with { Moodle = first.Moodle! with { Name = "New warmth" } });
        var etag = $"\"status-effect:{id:N}:{latest.Revision}\"";
        using var player = factory.CreateClient();
        await Login(player, "21924");
        using (var denied = Request(HttpMethod.Post, statusPath + "/self-test", etag: etag))
        using (var result = await player.SendAsync(denied, ct)) Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
        using (var sameCharacter = Request(HttpMethod.Post, statusPath + "/self-test", etag: etag))
        using (var conflict = await owner.SendAsync(sameCharacter, ct)) Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        clock.UtcNow = clock.UtcNow.AddSeconds(first.DurationSeconds + 1);
        var test = await Command<StatusEffect>(owner, HttpMethod.Post, statusPath + "/self-test", etag: etag);
        Assert.Equal(latest, test);
        var grant = Assert.Single((await owner.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active);
        Assert.Equal(test.Moodle, grant.Effect);
        using var use = Request(HttpMethod.Post, root + $"/inventory/{stack.Id}/use", new ConsumptionRequest(stack.Version, false, ""));
        using var blocked = await owner.SendAsync(use, ct);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        var unchanged = (await owner.GetFromJsonAsync<HoldingDetails>(root + $"/inventory/{stack.Id}", ct))!.Holding;
        Assert.Equal(stack, unchanged);
        await Command<StatusEffect>(owner, HttpMethod.Delete, statusPath, etag: etag);
        Assert.Empty((await owner.GetFromJsonAsync<StatusEffect[]>(root + "/status-effects", ct))!);
        var pinned = (await owner.GetFromJsonAsync<Definition>(root + $"/item-definitions/{recipe.Id}", ct))!;
        Assert.Equal(first, pinned.StatusEffect);
    }
}
