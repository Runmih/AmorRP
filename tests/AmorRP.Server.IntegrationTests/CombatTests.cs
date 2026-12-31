using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Combat;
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
    public async Task Resurrection_consumes_only_on_a_dead_target_and_timer_also_revives()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "21720");
        var season = await Create(owner);
        using var target = factory.CreateClient();
        var actor = (await Login(target, "21721")).Character.Id;
        var root = $"/api/v2/seasons/{season.Id}";
        var category = (await Recipe(owner, season)).CategoryId;
        var effect = new StatusEffect(Guid.NewGuid(), 0, "Revive", 0, StatusEffect.Resurrection, 0, null, null);
        var saved = await Command<StatusEffect>(owner, HttpMethod.Put, root + "/status-effects/" + effect.Id, effect);
        var write = new DefinitionWrite("potion", "Phoenix", category, "", true, new(1, "uses a phoenix potion.", "other"), StatusEffect: saved.Reference());
        var definition = await Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions", write);
        var item = (await Command<ProductionResult>(owner, HttpMethod.Post, root + "/inventory/potions",
            new PotionCreate(definition.Id, definition.Revision, 1))).Holding;
        var url = root + $"/inventory/{item.Id}/use";
        var use = new ConsumptionRequest(item.Version, false, "", RecipientId: actor);
        using (var req = Request(HttpMethod.Post, url, use))
        using (var response = await owner.SendAsync(req, ct)) Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await Command<CombatSheet>(owner, HttpMethod.Put, root + "/combat/health/" + actor, new CombatHealthEdit(0));
        foreach (var early in new[] { true, false })
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AmorDbContext>();
            var row = await db.CombatSheets.SingleAsync(x => x.CharacterId == actor, ct);
            row.HitPoints = row.AbilityPoints = 0;
            row.DeadUntil = clock.UtcNow.AddHours(early ? 1 : -1);
            await db.SaveChangesAsync(ct);
            await db.Entry(row).ReloadAsync(ct);
            const string feed = "/api/v2/me/moodle-effects";
            var before = (await target.GetFromJsonAsync<MoodleGrants>(feed, ct))!;
            if (early) Assert.Equal(row.DeadUntil, Assert.Single(before.Active).ExpiresAt);
            else Assert.Empty(before.Active);
            if (early) await Command<ConsumptionResult>(owner, HttpMethod.Post, url, use);
            else await scope.ServiceProvider.GetRequiredService<AmorRP.Server.Features.Combat.CombatService>().ReviveExpired(ct);
            var sheet = (await target.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
            var after = (await target.GetFromJsonAsync<MoodleGrants>(feed, ct))!;
            Assert.Empty(after.Active);
            if (early) Assert.Contains(Assert.Single(before.Active).Id, after.Remove);
            Assert.Null(sheet.Death);
            Assert.Equal(sheet.MaxHitPoints, sheet.HitPoints);
            Assert.Equal(sheet.MaxAbilityPoints, sheet.AbilityPoints);
        }
    }

    [Fact]
    public async Task Death_saves_stack_weakness_without_a_dc_cap_and_resolve_within_five_rolls()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        var actor = (await Login(owner, "21710")).Character.Id;
        var path = $"/api/v2/seasons/{(await Create(owner)).Id}/combat";
        var health = path + "/health/" + actor;
        var policy = (await owner.GetFromJsonAsync<CombatPolicy>(path + "/policy", ct))!;
        await Command<CombatPolicy>(owner, HttpMethod.Put, path + "/policy", policy with { Death = new(10, 8) });
        for (int i = 0; i < 2; i++)
        {
            await Command<CombatSheet>(owner, HttpMethod.Put, health, new CombatHealthEdit(0));
            await Command<CombatSheet>(owner, HttpMethod.Put, health, new CombatHealthEdit(1));
        }
        var sheet = await Command<CombatSheet>(owner, HttpMethod.Put, health, new CombatHealthEdit(0));
        Assert.Equal(26, sheet.Death!.Dc);
        var failures = 0;
        for (int i = 0; i < 5; i++)
        {
            var roll = await Command<DeathResult>(owner, HttpMethod.Post, path + "/death-saves", new DeathSave(sheet.Version));
            sheet = roll.Sheet;
            Assert.Equal(26, roll.Dc);
            if (roll.Die == 20)
            {
                Assert.Equal(1, sheet.HitPoints);
                Assert.Equal(34, sheet.Death!.Dc);
                return;
            }
            failures += roll.Die == 1 ? 2 : 1;
            Assert.Equal(failures, roll.Failures);
            Assert.Equal(failures >= 3, sheet.Death!.DeadUntil.HasValue);
            if (failures >= 3) return;
        }
        Assert.Fail("Death saves did not resolve.");
    }

    [Fact]
    public async Task Potion_points_follow_recipe_updates_and_reset_preserves_the_earned_budget()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        var ownerId = (await Login(owner, "21710")).Character.Id;
        var season = await Create(owner);
        var root = $"/api/v2/seasons/{season.Id}";
        var combat = root + "/combat";
        var policy = (await owner.GetFromJsonAsync<CombatPolicy>(combat + "/policy", ct))!;
        await Command<CombatPolicy>(owner, HttpMethod.Put, combat + "/policy", policy with { StatPoints = 4 });
        var initial = (await owner.GetFromJsonAsync<CombatSheet>(combat, ct))!;
        Assert.Equal(4, initial.AvailablePoints);
        var allocated = await Command<CombatSheet>(owner, HttpMethod.Post, combat + "/stats",
            new CombatAllocation(initial.Version, [4, 0, 0, 0, 0, 0]));
        Assert.Equal(12, allocated.Scores[0]);
        using (var req = Request(HttpMethod.Post, combat + "/stats", new CombatAllocation(allocated.Version, [-4, 4, 0, 0, 0, 0])))
        using (var response = await owner.SendAsync(req, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        var category = (await Recipe(owner, season)).CategoryId;
        var training = new StatusEffect(Guid.NewGuid(), 0, "Training", 0, "upgrade", 2, null, null, Resource: ProgressionRules.PointBuy);
        var firstEffect = await Command<StatusEffect>(owner, HttpMethod.Put, root + "/status-effects/" + training.Id, training);
        var write = new DefinitionWrite("potion", "Stat Potion", category, "", true, new(1, "drinks a training potion."), StatusEffect: firstEffect.Reference());
        var definition = await Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions", write);
        var item = (await Command<ProductionResult>(owner, HttpMethod.Post, root + "/inventory/potions",
            new PotionCreate(definition.Id, definition.Revision, 1))).Holding;
        var revisedEffect = await Command<StatusEffect>(owner, HttpMethod.Put, root + "/status-effects/" + training.Id, firstEffect with { Amount = 7 });
        await Command<Definition>(owner, HttpMethod.Patch, root + "/item-definitions/" + definition.Id,
            write with { StatusEffect = revisedEffect.Reference() }, $"\"definition:{definition.Id:N}:{definition.Revision}\"");
        var revised = (await owner.GetFromJsonAsync<HoldingDetails>(root + $"/inventory/{item.Id}", ct))!.Holding;
        Assert.True(revised.Version > item.Version);
        await Command<ConsumptionResult>(owner, HttpMethod.Post, root + $"/inventory/{item.Id}/use", new ConsumptionRequest(revised.Version, false, ""));
        var trained = (await owner.GetFromJsonAsync<CombatSheet>(combat, ct))!;
        Assert.Equal(7, trained.AvailablePoints);
        Assert.Equal(7, trained.BonusPoints);

        var shop = root + "/shop/reset-potion";
        var listing = (await owner.GetFromJsonAsync<ResetPotionProduct>(shop, ct))!;
        var folders = root + "/editor-folders/shop";
        var tree = (await owner.GetFromJsonAsync<EditorFolders>(folders, ct))!;
        Assert.Contains(tree.Folders, f => f.Id == tree.Placements[EditorFolders.ResetPotionKey] && f.Name == "Character");
        await Command<EditorFolders>(owner, HttpMethod.Put, folders, new EditorFolderEdit(tree.Version, "create", Guid.NewGuid(), "Season specials"));
        var hidden = await Command<ResetPotionProduct>(owner, HttpMethod.Put, shop,
            new ResetPotionSettings(listing.Version, 30, 1, "Rebirth", "Reset stats", false));
        Assert.False(hidden.Listed);
        Assert.Equal(hidden, await owner.GetFromJsonAsync<ResetPotionProduct>(shop, ct));
        using (var req = Request(HttpMethod.Post, shop + "/purchases", new ResetPotionBuy(hidden.Version)))
        using (var response = await owner.SendAsync(req, ct)) Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var configured = await Command<ResetPotionProduct>(owner, HttpMethod.Put, shop,
            new ResetPotionSettings(hidden.Version, 30, 1, Listed: true));
        Assert.Equal("Rebirth", configured.Name);
        Assert.Equal("Reset stats", configured.Description);
        await Fund(owner, season, ownerId, "100");
        await Command<ResetPotionProduct>(owner, HttpMethod.Post, shop + "/purchases", new ResetPotionBuy(configured.Version));
        using (var req = Request(HttpMethod.Post, shop + "/purchases", new ResetPotionBuy(configured.Version)))
        using (var response = await owner.SendAsync(req, ct)) Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var reset = await Command<CombatSheet>(owner, HttpMethod.Post, combat + "/reset");
        Assert.All(reset.Scores, score => Assert.Equal(8, score));
        Assert.Equal(11, reset.AvailablePoints);
        Assert.Equal(0, reset.ResetPotions);
        Assert.Equal("70", (await OwnBalance(owner, season)).Owned);
    }

    [Fact]
    public async Task Point_buy_validates_escalating_costs_and_updates_hp_from_constitution()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        var id = (await Login(owner, "21730")).Character.Id;
        var season = await Create(owner);
        var path = $"/api/v2/seasons/{season.Id}/combat";
        var initial = (await owner.GetFromJsonAsync<CombatSheet>(path, ct))!;
        Assert.Equal(27, initial.AvailablePoints);
        Assert.Equal(19, initial.HitPoints);
        var injured = await Command<CombatSheet>(owner, HttpMethod.Put, path + "/health/" + id, new CombatHealthEdit(15));
        var built = await Command<CombatSheet>(owner, HttpMethod.Post, path + "/stats",
            new CombatAllocation(injured.Version, [7, 7, 7, 0, 0, 0]));
        Assert.Equal(0, built.AvailablePoints);
        Assert.Equal(22, built.MaxHitPoints);
        Assert.Equal(18, built.HitPoints);
        using var request = Request(HttpMethod.Post, path + "/stats", new CombatAllocation(built.Version, [1, 0, 0, 0, 0, 0]));
        using var denied = await owner.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        var restored = await Command<CombatSheet>(owner, HttpMethod.Put, path + "/health/" + id, new CombatHealthEdit(0, RestoreFull: true));
        Assert.Equal(22, restored.HitPoints);
    }

    [Fact]
    [Trait(PostgresDatabaseTemplate.EmptySchemaTrait, "true")]
    public async Task Point_buy_migration_preserves_purchased_scores_wounds_and_weapon_revisions()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        var id = (await Login(owner, "21731")).Character.Id;
        var season = await Create(owner);
        var root = $"/api/v2/seasons/{season.Id}";
        var category = Assert.Single((await owner.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items,
            item => item.AllowedTypeIds.Contains("weapon"));
        var recipe = await Command<Definition>(owner, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("weapon", "Old staff", category.Id, "", true, new(1, ""), Gear: new("melee", "DEX", 0, 1, 9)));
        var item = (await Command<ProductionResult>(owner, HttpMethod.Post, root + "/inventory/potions",
            new PotionCreate(recipe.Id, recipe.Revision, 1))).Holding;
        await Command<CombatSheet>(owner, HttpMethod.Put, root + "/combat/equipment", new CombatEquip(1, "weapon", item.Id));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AmorDbContext>();
        await db.GetService<IMigrator>().MigrateAsync("20261124201520_CombatAndCharacterProgression", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE combat_sheets SET "Allocated" = ARRAY[6,0,4,0,0,0], "HitPoints" = 13
            WHERE "CommunityId" = {season.Id} AND "CharacterId" = {id}
            """, ct);
        const string oldGear = """{"Form":"staff","Ability":"DEX","Value":5}""";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE definition_revisions SET "GearJson" = {oldGear} WHERE "DefinitionId" = {recipe.Id}
            """, ct);
        await db.Database.MigrateAsync(ct);

        var upgraded = (await owner.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Equal(new[] { 16, 8, 14, 8, 8, 8 }, upgraded.Scores);
        Assert.Equal(22, upgraded.MaxHitPoints);
        Assert.Equal(15, upgraded.HitPoints);
        Assert.Equal(new CombatGear("melee", "DEX", 0, 1, 9), upgraded.Weapon!.Gear);
    }

    [Fact]
    public async Task Combat_uses_equipped_weapon_and_armor_and_downing_is_server_owned()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var attacker = factory.CreateClient();
        var attackerId = (await Login(attacker, "21720")).Character.Id;
        var season = await Create(attacker);
        var root = $"/api/v2/seasons/{season.Id}";
        var path = root + "/combat";
        var downed = new MoodleEffect("Downed", "Needs recovery.", 200001, 90, true);
        var policy = (await attacker.GetFromJsonAsync<CombatPolicy>(path + "/policy", ct))!;
        await Command<CombatPolicy>(attacker, HttpMethod.Put, path + "/policy", policy with { DownedEffect = downed });
        var category = Assert.Single((await attacker.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items,
            c => c.AllowedTypeIds.Contains("weapon"));
        var gear = await Command<Definition>(attacker, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("weapon", "Practice sword", category.Id, "", true, new(1, ""), Gear: new("melee", "WIS", 0, 1, 6, WeaponType: "Sword")));
        var made = await Command<ProductionResult>(attacker, HttpMethod.Post, root + "/inventory/potions",
            new PotionCreate(gear.Id, gear.Revision, 1));
        Assert.Equal(CombatRules.BlacksmithingQuota, made.Quota.Kind);
        var equipped = await Command<CombatSheet>(attacker, HttpMethod.Put, path + "/equipment", new CombatEquip(1, "weapon", made.Holding.Id));
        Assert.Equal("WIS", equipped.Weapon!.Gear.Ability);
        Assert.Equal(0, Assert.IsType<CombatAttackProfile>(equipped.Attack).Proficiency);
        var swordsman = new SeasonClass(Guid.NewGuid(), "Swordsman", "", [], WeaponProficiencies: ["Sword", "Axe"]);
        var policyForClasses = await Command<ClassSelection>(attacker, HttpMethod.Put, root + "/classes/policy",
            new ClassPolicyEdit(1, new(1, 1000, [swordsman])));
        await Command<ClassSelection>(attacker, HttpMethod.Put, root + "/classes/selection",
            new ClassSelectionEdit(policyForClasses.PolicyVersion, 1, [swordsman.Id], 0));
        var trainedSheet = (await attacker.GetFromJsonAsync<CombatSheet>(path, ct))!;
        var weaponProfile = Assert.IsType<CombatAttackProfile>(trainedSheet.Attack);
        Assert.Equal("Practice sword", weaponProfile.Weapon);
        Assert.Equal("WIS", weaponProfile.Ability);
        Assert.Equal(1, weaponProfile.Accuracy);
        Assert.Equal(-1, weaponProfile.DamageBonus);
        Assert.Equal((1, 6), (weaponProfile.DamageDiceCount, weaponProfile.DamageDiceSides));

        using var target = factory.CreateClient();
        var targetId = (await Login(target, "21721")).Character.Id;
        var row = await Member(attacker, season, targetId);
        await Command<Member>(attacker, HttpMethod.Put, root + $"/members/{targetId}/capabilities",
            new MemberCapabilities(["items.blacksmith.create"], CombatAllowed: false), row.Etag);
        var armor = await Command<Definition>(attacker, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("armor", "Practice armor", category.Id, "", true, new(1, ""), Gear: new("armor", null, 13)));
        var suit = (await Command<ProductionResult>(target, HttpMethod.Post, root + "/inventory/potions",
            new PotionCreate(armor.Id, armor.Revision, 1))).Holding;
        await Command<CombatSheet>(target, HttpMethod.Put, path + "/equipment", new CombatEquip(1, "armor", suit.Id));
        var attackKey = Guid.CreateVersion7(clock.UtcNow);
        using var original = Request(HttpMethod.Post, path + "/attacks", new CombatAttack(targetId), attackKey);
        using var applied = await attacker.SendAsync(original, ct);
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        var attack = (await applied.Content.ReadFromJsonAsync<CommandResult<CombatHit>>(ct))!.Result;
        using var retry = Request(HttpMethod.Post, path + "/attacks", new CombatAttack(targetId), attackKey);
        using var replay = await attacker.SendAsync(retry, ct);
        Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        Assert.Equal(attack, (await replay.Content.ReadFromJsonAsync<CommandResult<CombatHit>>(ct))!.Result);
        Assert.Equal(attack.RemainingHp, (await target.GetFromJsonAsync<CombatSheet>(path, ct))!.HitPoints);
        Assert.Equal(12, attack.ArmorClass);
        Assert.Equal(2, attack.Roll.Proficiency);
        Assert.Equal(weaponProfile.Accuracy, attack.Roll.Total - attack.Roll.Die);
        Assert.Equal(CombatRules.Hits(attack.Roll.Die, attack.Roll.Total, attack.ArmorClass), attack.Hit);
        Assert.Equal(CombatRules.StartingHitPoints - attack.Damage, attack.RemainingHp);
        if (attack.Hit)
        {
            Assert.Equal(attack.Critical ? 2 : 1, attack.DamageDiceCount);
            Assert.Equal(6, attack.DamageDiceSides);
            Assert.InRange(attack.RolledDamage, attack.DamageDiceCount, attack.DamageDiceCount * 6);
            Assert.Equal(CombatRules.Damage(attack.RolledDamage, attack.Roll.Modifier), attack.Damage);
        }
        using (var req = Request(HttpMethod.Post, path + "/attacks", new CombatAttack(attackerId)))
        using (var denied = await target.SendAsync(req, ct)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var trained = await Command<CombatSheet>(attacker, HttpMethod.Post, path + "/stats",
            new CombatAllocation(trainedSheet.Version, [6, 0, 0, 0, 0, 0]));
        var unequipped = await Command<CombatSheet>(attacker, HttpMethod.Put, path + "/equipment", new CombatEquip(trained.Version, "weapon", null));
        Assert.Null(unequipped.Weapon);
        var unarmed = Assert.IsType<CombatAttackProfile>(unequipped.Attack);
        Assert.Equal(CombatRules.UnarmedName, unarmed.Weapon);
        Assert.Equal("STR", unarmed.Ability);
        Assert.Equal(4, unarmed.Accuracy);
        Assert.Equal(3, unarmed.DamageBonus);
        var strike = await Command<CombatHit>(attacker, HttpMethod.Post, path + "/attacks", new CombatAttack(targetId));
        Assert.Equal(unarmed.Weapon, strike.Weapon);
        Assert.Equal(unarmed.Accuracy, strike.Roll.Total - strike.Roll.Die);
        Assert.Equal(0, strike.DamageDiceCount);
        Assert.Equal(strike.Hit ? 3 : 0, strike.Damage);
        Assert.Equal(attack.RemainingHp - strike.Damage, strike.RemainingHp);

        await Command<CombatSheet>(attacker, HttpMethod.Put, path + "/health/" + targetId, new CombatHealthEdit(0));
        var granted = Assert.Single((await target.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active);
        Assert.Equal(downed, granted.Effect);
        await Command<CombatSheet>(attacker, HttpMethod.Put, path + "/health/" + targetId, new CombatHealthEdit(0, RestoreFull: true));
        var cleared = (await target.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!;
        Assert.Contains(granted.Id, cleared.Remove);
        var weakness = Assert.Single(cleared.Active);
        Assert.Equal("Weakness", weakness.Effect.Name);
        var current = (await attacker.GetFromJsonAsync<CombatPolicy>(path + "/policy", ct))!;
        var rules = current.Death! with { WeaknessEffect = new("Exhausted", "Take care.", 200002, 90, true) };
        var edited = await Command<CombatPolicy>(attacker, HttpMethod.Put, path + "/policy", current with { Death = rules });
        var refreshed = Assert.Single((await target.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active);
        Assert.Equal(weakness.Id, refreshed.Id);
        Assert.Equal(weakness.ExpiresAt, refreshed.ExpiresAt);
        Assert.Equal("Exhausted", refreshed.Effect.Name);
        Assert.Equal("Take care.\n\nDeath save DC +2", refreshed.Effect.Description);
        await Command<CombatPolicy>(attacker, HttpMethod.Put, path + "/policy", edited with { Death = rules with { ShowWeakness = false } });
        var hidden = (await target.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!;
        Assert.Empty(hidden.Active);
        Assert.Contains(weakness.Id, hidden.Remove);
        await Command<CombatSheet>(attacker, HttpMethod.Put, path + "/health/" + attackerId, new CombatHealthEdit(0));
        using var downedAttack = Request(HttpMethod.Post, path + "/attacks", new CombatAttack(targetId));
        using var deniedDowned = await attacker.SendAsync(downedAttack, ct);
        Assert.Equal(HttpStatusCode.Conflict, deniedDowned.StatusCode);
    }
}
