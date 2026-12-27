using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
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
    [Trait(PostgresDatabaseTemplate.EmptySchemaTrait, "true")]
    public async Task Temp_armor_migration_adds_a_category_and_preserves_existing_blacksmithing()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory(); await Migrate(factory);
        using var owner = factory.CreateClient(); await Login(owner, "66400");
        var season = await Create(owner);
        var path = $"/api/v2/seasons/{season.Id}/categories";
        var category = Assert.Single((await owner.GetFromJsonAsync<CategoryPage>(path, ct))!.Items,
            row => row.Name == "Blacksmithing");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AmorDbContext>();
            await db.GetService<IMigrator>().MigrateAsync("20261221194447_SeasonWorldGuide", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM categories WHERE "CommunityId" = {season.Id} AND 'temp-armor' = ANY("AllowedTypeIds")
                """, ct);
        }
        await Migrate(factory);
        var updated = (await owner.GetFromJsonAsync<Category>(path + $"/{category.Id}", ct))!;
        Assert.Equal(category.AllowedTypeIds, updated.AllowedTypeIds);
        Assert.Equal(category.Version, updated.Version);
        var armor = Assert.Single((await owner.GetFromJsonAsync<CategoryPage>(path, ct))!.Items,
            row => row.AllowedTypeIds.Contains(CraftingTypes.TempArmor));
        Assert.Equal("Temp Armor", armor.Name);
    }

    [Fact]
    public async Task Temp_armor_only_spends_one_piece_per_hit_and_spell_armor_stacks_with_it()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory(); await Migrate(factory);
        using var host = factory.CreateClient(); await Login(host, "66401");
        using var player = factory.CreateClient(); var playerId = (await Login(player, "66402")).Character.Id;
        var season = await Create(host);
        var path = $"/api/v2/seasons/{season.Id}";
        var category = Assert.Single((await host.GetFromJsonAsync<CategoryPage>(path + "/categories", ct))!.Items,
            row => row.AllowedTypeIds.Contains(CraftingTypes.TempArmor));
        var recipe = await Command<Definition>(host, HttpMethod.Post, path + "/item-definitions",
            new DefinitionWrite(CraftingTypes.TempArmor, "Reinforcement", category.Id, "", true, new(1, ""),
                Gear: new(CraftingTypes.TempArmor, null, 2), MaxStackSize: 2));
        var ward = await SaveEffect(host, path, new(Guid.NewGuid(), 0, "Ward", 90, StatusEffect.ArmorHp, 3, null, null));
        var spell = StatusSpell("Protect", ward);
        var library = await Command<SkillLibrary>(host, HttpMethod.Put, path + "/combat/skills", new SkillLibrary(1, [spell]));
        var knight = new SeasonClass(Guid.NewGuid(), "Knight", "", [CraftingTypes.BlacksmithPermission], [spell.Id]);
        var policy = await Command<ClassSelection>(host, HttpMethod.Put, path + "/classes/policy", new ClassPolicyEdit(1, new(1, 0, [knight])));
        await Command<ClassSelection>(player, HttpMethod.Put, path + "/classes/selection", new ClassSelectionEdit(policy.PolicyVersion, 1, [knight.Id], 0));
        await ChangeCraftingLimits(host, season, playerId, new(Blacksmithing: 5));
        var stack = (await Command<ProductionResult>(player, HttpMethod.Post, path + "/inventory/potions",
            new PotionCreate(recipe.Id, recipe.Revision, 3))).Holding;
        Assert.Equal(2, stack.Quantity);
        Assert.Equal(2, (await player.GetFromJsonAsync<HoldingPage>(path + "/inventory", ct))!.Items.Length);
        await Command<CombatSheet>(host, HttpMethod.Put, path + $"/combat/health/{playerId}", new CombatHealthEdit(10));

        async Task<CombatSheet> Sheet() => (await player.GetFromJsonAsync<CombatSheet>(path + "/combat", ct))!;
        async Task<CombatSheet> Equip(Guid? item) => await Command<CombatSheet>(player, HttpMethod.Put, path + "/combat/equipment",
            new CombatEquip((await Sheet()).Version, CraftingTypes.TempArmor, item));
        var startingAc = (await Sheet()).ArmorClass;
        Assert.Equal(startingAc, (await Equip(stack.Id)).ArmorClass);
        var room = await Encounter(host, player, path, playerId, ct);
        Task<Guid> Hit(int damage) => SessionEdit(host, path, new("enemy_attack", room.Id,
            EnemyAttack: new(room.EnemyId, new(1, 1, 40), new(1, 1, damage - 1), PlayerId: playerId)));

        await Hit(4);
        var first = await Sheet();
        Assert.Equal(8, first.HitPoints);
        Assert.Equal(1, first.TempArmorQuantity);
        Assert.Equal(2, first.Protection!.Points);

        await Command<SkillResult>(player, HttpMethod.Post, path + "/combat/skill-uses", new SkillUse(spell.Id, library.Version, null));
        Assert.Equal(5, (await Sheet()).Protection!.Points);
        await Hit(4);
        var layered = await Sheet();
        Assert.Equal(8, layered.HitPoints);
        Assert.Equal(1, layered.Protection!.ItemPoints);
        Assert.Equal(0, layered.Protection.SpellPoints);
        Assert.Null((await Equip(null)).Protection);
        Assert.Equal(1, (await Equip(stack.Id)).Protection!.Points);

        await Hit(4);
        var broken = await Sheet();
        Assert.Equal(5, broken.HitPoints);
        Assert.Null(broken.TempArmor);
        Assert.Null(broken.Protection);
        Assert.Equal(1, Assert.Single((await player.GetFromJsonAsync<HoldingPage>(path + "/inventory", ct))!.Items).Quantity);
    }

    [Fact]
    public async Task On_kill_buff_runs_saved_effects_once_on_a_finishing_blow()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory(); await Migrate(factory);
        using var host = factory.CreateClient(); await Login(host, "66411");
        using var player = factory.CreateClient(); var playerId = (await Login(player, "66412")).Character.Id;
        var season = await Create(host);
        var path = $"/api/v2/seasons/{season.Id}";
        var recovery = await SaveEffect(host, path, new(Guid.NewGuid(), 0, "Heal", 0, "recover", 2, null, null, Resource: "hp"));
        var ward = await SaveEffect(host, path, new(Guid.NewGuid(), 0, "Ward", 90, StatusEffect.ArmorHp, 3, null, null));
        var trigger = await SaveEffect(host, path, new(Guid.NewGuid(), 0, "Victory", 90, StatusEffect.KillTrigger, 0, null, null,
            OnKill: [recovery.Reference(), ward.Reference()]));
        using (var nested = Request(HttpMethod.Put, path + $"/status-effects/{trigger.Id}", trigger with { OnKill = [trigger.Reference()] }))
        using (var response = await host.SendAsync(nested, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var buff = StatusSpell("Ready", trigger);
        var attack = new CombatSkill(Guid.NewGuid(), "Strike", "", "skill", "strike", "selected", "automatic", "STR", 10, [new("damage", 1, 1)]);
        var library = await Command<SkillLibrary>(host, HttpMethod.Put, path + "/combat/skills", new SkillLibrary(1, [buff, attack]));
        var knight = new SeasonClass(Guid.NewGuid(), "Knight", "", [], [buff.Id, attack.Id]);
        var policy = await Command<ClassSelection>(host, HttpMethod.Put, path + "/classes/policy", new ClassPolicyEdit(1, new(1, 0, [knight])));
        await Command<ClassSelection>(player, HttpMethod.Put, path + "/classes/selection", new ClassSelectionEdit(policy.PolicyVersion, 1, [knight.Id], 0));
        await Command<CombatSheet>(host, HttpMethod.Put, path + $"/combat/health/{playerId}", new CombatHealthEdit(10));
        var room = await Encounter(host, player, path, playerId, ct, enemyHp: 2);
        var skills = path + "/combat/skill-uses";
        await Command<SkillResult>(player, HttpMethod.Post, skills, new SkillUse(buff.Id, library.Version, null));
        var strike = new SkillUse(attack.Id, library.Version, null, SessionId: room.Id, EnemyId: room.EnemyId);
        var first = await Command<SkillResult>(player, HttpMethod.Post, skills, strike);
        Assert.Equal(1, first.RemainingHp);
        Assert.Null((await player.GetFromJsonAsync<CombatSheet>(path + "/combat", ct))!.Protection);

        var key = Guid.CreateVersion7(clock.GetUtcNow());
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var request = Request(HttpMethod.Post, skills, strike, key);
            using var response = await player.SendAsync(request, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(attempt == 1, response.Headers.Contains("Idempotency-Replayed"));
        }
        var after = (await player.GetFromJsonAsync<CombatSheet>(path + "/combat", ct))!;
        Assert.Equal(12, after.HitPoints);
        Assert.Equal(3, after.Protection!.SpellPoints);
        using var presence = await host.PostAsync(path + "/play-session/presence", null, ct);
        presence.EnsureSuccessStatusCode();
        var board = (await presence.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        Assert.DoesNotContain(board.Figurines!, f => f.Id == room.EnemyId);
    }

    private Task<StatusEffect> SaveEffect(HttpClient client, string path, StatusEffect effect) =>
        Command<StatusEffect>(client, HttpMethod.Put, path + $"/status-effects/{effect.Id}", effect);

    private static CombatSkill StatusSpell(string name, StatusEffect effect) =>
        new(Guid.NewGuid(), name, "", "spell", "magic", "self", "automatic", "INT", 10, [new("status", Status: effect.Reference())]);

    private Task<Guid> SessionEdit(HttpClient client, string path, PlaySessionEdit edit) =>
        Command<Guid>(client, HttpMethod.Post, path + "/play-session/commands", edit);

    private async Task<(Guid Id, Guid EnemyId)> Encounter(HttpClient host, HttpClient guest, string path, Guid guestId,
        CancellationToken ct, int enemyHp = 20)
    {
        var id = await SessionEdit(host, path, new("start", Title: "Reinforcement test"));
        await SessionEdit(host, path, new("invite", id, guestId));
        await SessionEdit(guest, path, new("accept", id));
        await SessionEdit(host, path, new("place_figurine", id, Figurine: new(Index: 1, Label: "E1", Enemy: true)));
        using var response = await host.PostAsync(path + "/play-session/presence", null, ct);
        response.EnsureSuccessStatusCode();
        var enemy = Assert.Single((await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!.Figurines!);
        await SessionEdit(host, path, new("enemy_stats", id, Figurine: new(Id: enemy.Id, Version: enemy.Version,
            Stats: new("Test attacker", enemyHp, enemyHp, 5, 10))));
        return (id, enemy.Id);
    }
}
