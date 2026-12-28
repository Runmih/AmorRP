using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Contracts.Seasons;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Theory]
    [InlineData("Bow", false)]
    [InlineData("Dagger", true)]
    public async Task Session_dex_weapon_uses_sheet_accuracy_in_hit_and_log(string weapon, bool asGuest)
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        var id = (await Login(host, "61531")).Character.Id;
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var path = root + "/play-session";
        using var guest = factory.CreateClient();
        var attacker = asGuest ? guest : host;
        if (asGuest)
        {
            id = (await Login(guest, "61532")).Character.Id;
            var member = await Member(host, season, id);
            await Command<Member>(host, HttpMethod.Put, root + $"/members/{id}/capabilities",
                new MemberCapabilities(["items.blacksmith.create"]), member.Etag);
        }
        Task<Guid> Edit(PlaySessionEdit edit) => Command<Guid>(host, HttpMethod.Post, path + "/commands", edit);
        async Task<PlaySessionView> View(HttpClient client)
        {
            using var response = await client.PostAsync(path + "/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }
        var room = await Edit(new("start", Title: "Trials"));
        if (asGuest)
        {
            await Edit(new("invite", room, id));
            await Command<Guid>(guest, HttpMethod.Post, path + "/commands", new PlaySessionEdit("accept", room));
        }
        await Command<Guid>(attacker, HttpMethod.Post, path + "/commands",
            new PlaySessionEdit("place_figurine", room, Figurine: new(Index: 0, Label: "P")));
        await Edit(new("place_figurine", room, Figurine: new(Index: 1, Label: "A", Enemy: true)));
        await Edit(new("begin_combat", room));
        Assert.Equal(1, (await View(attacker)).Attack!.Accuracy);
        var category = Assert.Single((await host.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items,
            c => c.AllowedTypeIds.Contains("weapon"));
        var gear = await Command<Definition>(host, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("weapon", "Training " + weapon, category.Id, "", true, new(1, ""), Gear: new("melee", "DEX", 0, 2, 1, WeaponType: weapon)));
        var made = await Command<ProductionResult>(attacker, HttpMethod.Post, root + "/inventory/potions", new PotionCreate(gear.Id, gear.Revision, 1));
        await Command<CombatSheet>(attacker, HttpMethod.Put, root + "/combat/equipment", new CombatEquip(1, "weapon", made.Holding.Id));
        var training = new SeasonClass(Guid.NewGuid(), "Training", "", [], WeaponProficiencies: [weapon]);
        var classes = await Command<ClassSelection>(host, HttpMethod.Put, root + "/classes/policy", new ClassPolicyEdit(1, new(1, 0, [training])));
        await Command<ClassSelection>(attacker, HttpMethod.Put, root + "/classes/selection", new ClassSelectionEdit(classes.PolicyVersion, 1, [training.Id], 0));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AmorDbContext>();
        var sheet = await db.CombatSheets.SingleAsync(x => x.CharacterId == id, ct);
        sheet.PermanentScores = [0, 1, 0, 0, 0, 0];
        await db.SaveChangesAsync(ct);
        // Point buy stops at 15. One permanent point brings the final DEX to 16.
        Assert.Equal(1, (await View(attacker)).Attack!.Accuracy);
        var allocated = await Command<CombatSheet>(attacker, HttpMethod.Post, root + "/combat/stats",
            new CombatAllocation(sheet.Version, [0, 7, 0, 0, 0, 0]));
        Assert.Equal(16, allocated.Scores[1]);
        var profile = (await attacker.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!.Attack!;
        Assert.Equal(5, profile.Accuracy);
        var view = await View(attacker);
        if (view.Encounter!.Current.Player != id)
        {
            await Edit(new("end_turn", room, TurnId: view.Encounter.TurnId));
            view = await View(attacker);
        }
        Assert.Equal(profile, view.Attack);
        var enemy = view.Figurines!.Single(pawn => pawn.Enemy != null);
        var attack = new CombatAttack(Guid.Empty, SessionId: room, EnemyId: enemy.Id, TurnId: view.Encounter!.TurnId);
        var hit = await Command<CombatHit>(attacker, HttpMethod.Post, root + "/combat/attacks", attack);
        Assert.Equal("DEX", hit.Roll.Ability);
        Assert.Equal(5, hit.Roll.Total - hit.Roll.Die);
        var entry = Assert.Single((await View(host)).Rolls, r => r.Action.StartsWith("Training " + weapon, StringComparison.Ordinal));
        Assert.Equal(hit.Roll, entry.Roll);
        Assert.Contains($"Hit roll: {hit.Roll.Die} +5 = {hit.Roll.Total}", entry.Detail);
    }

    [Fact]
    public async Task Session_defeat_frees_cell_and_late_placement_preserves_turn()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        var id = (await Login(host, "61531")).Character.Id;
        var season = await Create(host);
        var path = $"/api/v2/seasons/{season.Id}/play-session";
        Task<Guid> Edit(PlaySessionEdit edit) => Command<Guid>(host, HttpMethod.Post, path + "/commands", edit);
        async Task<PlaySessionView> View()
        {
            using var response = await host.PostAsync(path + "/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }
        var room = await Edit(new("start", Title: "Reinforcements"));
        foreach (var index in new[] { 0, 1 })
            await Edit(new("place_figurine", room, Figurine: new(Index: index, Enemy: true)));
        await Edit(new("begin_combat", room));
        var before = await View();
        var turn = before.Encounter!;
        var target = before.Figurines!.Single(f => f.Id != turn.Current.Pawn);
        await Edit(new("enemy_attack", room, EnemyAttack: new(turn.Current.Pawn, new(1, 1, 40),
            new(1, 1, 19), EnemyId: target.Id), TurnId: turn.TurnId));
        var after = await View();
        Assert.Equal(turn.Current.Pawn, Assert.Single(after.Figurines!).Id);
        Assert.Equal(turn.Current, Assert.Single(after.Encounter!.Order));
        await Edit(new("place_figurine", room, Figurine: new(Index: target.Index)));
        var joined = (await View()).Encounter!;
        Assert.Contains(joined.Order, unit => unit.Player == id);
        Assert.Equal(turn.Current, joined.Current);
        Assert.Equal(turn.TurnId, joined.TurnId);
        Assert.True(joined.Acted);
    }

    [Fact]
    public async Task Death_save_requires_current_session_turn_and_advances_once()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        var id = (await Login(host, "61531")).Character.Id;
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var path = root + "/play-session";
        Task<Guid> Edit(PlaySessionEdit edit) => Command<Guid>(host, HttpMethod.Post, path + "/commands", edit);
        async Task<PlaySessionView> View()
        {
            using var response = await host.PostAsync(path + "/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }
        async Task Reject(string endpoint, object body, HttpStatusCode code = HttpStatusCode.Conflict)
        {
            using var req = Request(HttpMethod.Post, endpoint, body);
            using var response = await host.SendAsync(req, ct);
            Assert.Equal(code, response.StatusCode);
        }
        var room = await Edit(new("start", Title: "Trials"));
        await Edit(new("place_figurine", room, Figurine: new(Index: 0, Label: "P")));
        await Edit(new("place_figurine", room, Figurine: new(Index: 1, Label: "A", Enemy: true)));
        var sheet = await Command<CombatSheet>(host, HttpMethod.Put, root + "/combat/health/" + id, new CombatHealthEdit(0));
        await Edit(new("begin_combat", room));
        var turn = (await View()).Encounter!;
        if (turn.Current.Player != id) await Edit(new("end_turn", room, TurnId: turn.TurnId));
        sheet = (await host.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        var url = root + "/combat/death-saves";
        Assert.NotNull(sheet.Death!.TurnId);
        await Reject(url, new DeathSave(sheet.Version));
        var save = new DeathSave(sheet.Version, room, sheet.Death.TurnId);
        await Command<DeathResult>(host, HttpMethod.Post, url, save);
        var enemy = (await View()).Encounter!;
        Assert.Null(enemy.Current.Player);
        await Reject(url, save);
        var pass = new PlaySessionEdit("end_turn", room, TurnId: enemy.TurnId);
        await Edit(pass);
        await Reject(path + "/commands", pass);
        Assert.Single((await View()).Rolls, row => row.Roller == "A" && row.Action == "Skipped turn"
            && row.Detail == $"Round {enemy.Round}" && row.Roll == null);
    }

    [Fact]
    public async Task Encounter_limits_turns_checks_area_preview_and_skips_stunned_pawns()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        var id = (await Login(host, "61531")).Character.Id;
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var path = root + "/play-session";
        var stun = new StatusEffect(Guid.NewGuid(), 0, "Daze", 15, StatusEffect.Stun, 1, null, new("Daze", "", 200001, 15, true));
        stun = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + stun.Id, stun);
        var fire = new StatusEffect(Guid.NewGuid(), 0, "Flame", 0, "damage", 2, null, null, Damage: new(0, 6, 0));
        fire = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + fire.Id, fire);
        var burn = fire with { Id = Guid.NewGuid(), Revision = 0, Name = "Burn", Modifier = "dot", Moodle = new("Burn", "", 200002, 60, true), Damage = new(0, 6, 2) };
        burn = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + burn.Id, burn);
        var spell = new CombatSkill(Guid.NewGuid(), "Shock", "", "spell", "magic", "selected", "automatic",
            "INT", 12, [new("damage", 1, 1), new("status", Status: stun.Reference()), new("status", Status: burn.Reference())], 2, Range: 2, Pattern: [17, 10]);
        var category = Assert.Single((await host.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items,
            c => c.AllowedTypeIds.Contains("weapon"));
        var gear = await Command<Definition>(host, HttpMethod.Post, root + "/item-definitions",
            new DefinitionWrite("weapon", "Training bow", category.Id, "", true, new(1, ""), Gear: new("melee", "DEX", 0, 2, 1, WeaponType: "Bow", Range: 5, HitEffects: [fire.Reference()])));
        var made = await Command<ProductionResult>(host, HttpMethod.Post, root + "/inventory/potions", new PotionCreate(gear.Id, gear.Revision, 1));
        var equipped = await Command<CombatSheet>(host, HttpMethod.Put, root + "/combat/equipment", new CombatEquip(1, "weapon", made.Holding.Id));
        var snipe = spell with { Id = Guid.NewGuid(), Name = "Snipe", Kind = "skill", TriggerWeaponEffects = true, Pattern = null, Effects = [new("weapon", WeaponTypes: ["Bow"])] };
        var slash = snipe with { Id = Guid.NewGuid(), Name = "Slash", Effects = [new("weapon", WeaponTypes: ["Sword"])] };
        var library = await Command<SkillLibrary>(host, HttpMethod.Put, root + "/combat/skills", new SkillLibrary(1, [spell, snipe, slash]));
        var mage = new SeasonClass(Guid.NewGuid(), "Mage", "", [], [spell.Id, snipe.Id, slash.Id]);
        var classes = await Command<ClassSelection>(host, HttpMethod.Put, root + "/classes/policy", new ClassPolicyEdit(1, new(1, 0, [mage])));
        await Command<ClassSelection>(host, HttpMethod.Put, root + "/classes/selection", new ClassSelectionEdit(classes.PolicyVersion, 1, [mage.Id], 0));
        Task<Guid> Edit(PlaySessionEdit edit) => Command<Guid>(host, HttpMethod.Post, path + "/commands", edit);
        async Task<PlaySessionView> View()
        {
            using var response = await host.PostAsync(path + "/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }
        async Task Reject(string endpoint, object body, HttpStatusCode code = HttpStatusCode.Conflict)
        {
            using var req = Request(HttpMethod.Post, endpoint, body);
            using var response = await host.SendAsync(req, ct);
            Assert.Equal(code, response.StatusCode);
        }
        var room = await Edit(new("start", Title: "Trials"));
        await Edit(new("place_figurine", room, Figurine: new(Index: 0, Label: "P")));
        await Edit(new("place_figurine", room, Figurine: new(Index: 1, Label: "A", Enemy: true)));
        await Edit(new("place_figurine", room, Figurine: new(Index: 2, Label: "B", Enemy: true)));
        var card = await host.GetFromJsonAsync<Inspection>(root + "/combat/inspect/" + id, ct);
        Assert.Contains("Mage", card!.Classes);
        Assert.Contains("Weapon · Training bow", card.Gear);
        var design = new EnemyDesign(Guid.NewGuid(), true, new("Wyrm", 20, 20), new(1, 20, 5), new(1, 6, 1), [23, 24, 25]);
        var enemies = await Command<EnemyLibrary>(host, HttpMethod.Put, root + "/combat/enemies", new EnemyLibrary(0, [design]));
        Assert.Equal(1, enemies.Version);
        var board = await View();
        var labels = Enumerable.Repeat("", PlaySessionEdit.ColorCount).ToArray();
        labels[2] = "Lava";
        var template = new BoardTemplate(board.Layout, [new(4, 2, "Danger")], labels);
        var import = new PlaySessionEdit("template", room, BoardVersion: board.BoardVersion, Template: template);
        await Reject(path + "/commands", import with { Template = template with { Cells = [new(-1, 1, "")] } }, HttpStatusCode.UnprocessableEntity);
        await Edit(import);
        await Reject(path + "/commands", import);
        var restored = await View();
        Assert.Equal("Lava", restored.TerrainLabels![2]);
        Assert.Equal(template.Cells, restored.Cells);
        Assert.Equal(3, restored.Figurines!.Length);
        await Edit(new("begin_combat", room));
        var view = await View();
        Assert.Equal(3, view.Encounter!.Order.Length);
        for (var i = 0; i < 2 && view.Encounter!.Current.Player != id; i++)
        {
            await Edit(new("end_turn", room, TurnId: view.Encounter.TurnId));
            view = await View();
        }
        var turn = view.Encounter!;
        Assert.Equal(id, turn.Current.Player);
        var caster = view.Figurines!.Single(p => p.OwnerId == id);
        var targets = view.Figurines!.Where(p => p.Enemy != null).OrderBy(p => p.Index).Select(p => p.Id).ToArray();
        var cast = new SkillUse(spell.Id, library.Version, null, SessionId: room, TurnId: turn.TurnId, Center: 1, Preview: targets);
        var uses = root + "/combat/skill-uses";
        await Reject(uses, cast with { Center = 7 }, HttpStatusCode.UnprocessableEntity);
        await Reject(uses, cast with { Preview = [targets[0]] });
        await Reject(uses, cast with { Center = 8 });
        var result = await Command<SkillResult>(host, HttpMethod.Post, uses, cast);
        Assert.Equal(2, result.Amount);
        var after = await View();
        Assert.Equal(view.AbilityPoints - 2, after.AbilityPoints);
        Assert.True(after.Encounter!.Acted);
        Assert.All(after.Figurines!.Where(p => p.Enemy != null), p => Assert.Equal(9, p.Enemy!.HitPoints));
        await Reject(uses, cast);
        await Reject(root + "/combat/checks", new CombatCheck("STR"));
        await Edit(new("move_figurine", room, Figurine: new(caster.Id, 8, Version: caster.Version), TurnId: turn.TurnId));
        Assert.Equal(0, (await View()).Encounter!.Moved);
        var end = new PlaySessionEdit("end_turn", room, TurnId: turn.TurnId);
        await Edit(end);
        var next = (await View()).Encounter!;
        Assert.Equal(id, next.Current.Player);
        Assert.Equal(turn.Round + 1, next.Round);
        Assert.Contains("A", next.Skipped);
        Assert.Contains("B", next.Skipped);
        Assert.All((await View()).Figurines!.Where(p => p.Enemy != null), p => Assert.Equal(7, p.Enemy!.HitPoints));
        Assert.Equal(5, equipped.Attack!.Range);
        var log = (await View()).Rolls;
        Assert.Contains(log, row => row.Action == "Skipped turn · Stunned" && row.Roller == next.Skipped);
        Assert.DoesNotContain(log, row => row.Action == "Skipped turn" && row.Roller != "A" && row.Roller != "B");
        Assert.False(next.Acted);
        Assert.Equal(0, next.Moved);
        await Reject(path + "/commands", end);
        var shot = new SkillUse(snipe.Id, library.Version, null, SessionId: room, EnemyId: targets[0], TurnId: next.TurnId);
        await Reject(uses, shot with { SkillId = slash.Id });
        var hit = await Command<SkillResult>(host, HttpMethod.Post, uses, shot);
        Assert.Equal(2, hit.RolledEffect);
        Assert.Equal(4, (await View()).Figurines!.Single(p => p.Id == targets[0]).Enemy!.HitPoints);
        Assert.Equal(equipped.Attack!.AbilityModifier, hit.EffectModifier);
        await Edit(new("place_figurine", room, Figurine: new(Index: 6, Enemy: true, DesignId: design.Id)));
        var updated = await View();
        Assert.Equal(next.Current.Pawn, updated.Encounter!.Current.Pawn);
        Assert.Equal(4, updated.Encounter.Order.Length);
        var extra = updated.Figurines!.Single(p => p.Index == 6);
        Assert.Equal("Wyrm", extra.Enemy!.Name);
        Assert.Equal(design.Pattern, extra.Design!.Pattern);
        await Reject(path + "/commands", new PlaySessionEdit("enemy_stats", room, Figurine: new(Id: extra.Id, Version: extra.Version, Stats: new("Wolf", Movement: 9))));
        updated = await View();
        Assert.Equal(extra.Enemy.Movement, updated.Encounter!.Order.Single(u => u.Pawn == extra.Id).Movement);
        await Edit(new("remove_figurine", room, Figurine: new(Id: extra.Id, Version: updated.Figurines!.Single(p => p.Id == extra.Id).Version)));
        Assert.Equal(3, (await View()).Encounter!.Order.Length);
        async Task<MoodleGrant[]> Personal() =>
            (await host.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active;
        Assert.DoesNotContain(await Personal(), g => g.Effect.Name is "Daze" or "Burn");
        foreach (var status in new[] { stun, burn })
            await Command<StatusEffect>(host, HttpMethod.Post, root + $"/status-effects/{status.Id}/self-test",
                etag: $"\"status-effect:{status.Id:N}:{status.Revision}\"");
        var icons = (await View()).Moodles![id];
        Assert.Equal(1, Assert.Single(icons, icon => icon.Effect.Name == "Daze").Turns);
        Assert.Equal(2, Assert.Single(icons, icon => icon.Effect.Name == "Burn").Turns);
        var grants = await Personal();
        Assert.Null(Assert.Single(grants, g => g.Effect.Name == "Daze").ExpiresAt);
        Assert.Null(Assert.Single(grants, g => g.Effect.Name == "Burn").ExpiresAt);
        await Edit(new("end_combat", room, TurnId: next.TurnId));
        Assert.DoesNotContain(await Personal(), g => g.Effect.Name is "Daze" or "Burn");
        Assert.Null((await View()).Encounter);
        var area = new PlaySessionEnemyAttack(targets[0], new(1, 20, 0), new(1, 1, 0), Pattern: [23, 24, 25], Center: 8, Preview: [caster.Id]);
        await Reject(path + "/commands", new PlaySessionEdit("enemy_attack", room, EnemyAttack: area), HttpStatusCode.UnprocessableEntity);
        await Command<StatusEffect>(host, HttpMethod.Post, root + $"/status-effects/{stun.Id}/self-test",
            etag: $"\"status-effect:{stun.Id:N}:{stun.Revision}\"");
        await Reject(root + "/combat/checks", new CombatCheck("STR"));
        Assert.NotNull(Assert.Single(await Personal(), g => g.Effect.Name == "Daze").ExpiresAt);
        clock.UtcNow = clock.UtcNow.AddSeconds(16);
        Assert.DoesNotContain(await Personal(), g => g.Effect.Name == "Daze");
        await Command<CombatRoll>(host, HttpMethod.Post, root + "/combat/checks", new CombatCheck("STR"));
    }
}
