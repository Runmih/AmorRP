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
        var stun = new StatusEffect(Guid.NewGuid(), 0, "Daze", 15, StatusEffect.Stun, 1, null, null);
        stun = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + stun.Id, stun);
        var spell = new CombatSkill(Guid.NewGuid(), "Shock", "", "spell", "magic", "selected", "automatic",
            "INT", 12, [new("damage", 1, 1), new("status", Status: stun.Reference())], 2, Range: 2, Radius: 1);
        var library = await Command<SkillLibrary>(host, HttpMethod.Put, root + "/combat/skills", new SkillLibrary(1, [spell]));
        var mage = new SeasonClass(Guid.NewGuid(), "Mage", "", [], [spell.Id]);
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
        var result = await Command<SkillResult>(host, HttpMethod.Post, uses, cast);
        Assert.Equal(2, result.Amount);
        var after = await View();
        Assert.Equal(view.AbilityPoints - 2, after.AbilityPoints);
        Assert.True(after.Encounter!.Acted);
        Assert.All(after.Figurines!.Where(p => p.Enemy != null), p => Assert.Equal(9, p.Enemy!.HitPoints));
        await Reject(uses, cast);
        await Reject(root + "/combat/checks", new CombatCheck("STR"));
        await Edit(new("move_figurine", room, Figurine: new(caster.Id, 8, Version: caster.Version), TurnId: turn.TurnId));
        Assert.Equal(1, (await View()).Encounter!.Moved);
        var end = new PlaySessionEdit("end_turn", room, TurnId: turn.TurnId);
        await Edit(end);
        var next = (await View()).Encounter!;
        Assert.Equal(id, next.Current.Player);
        Assert.Equal(turn.Round + 1, next.Round);
        Assert.Contains("A", next.Skipped);
        Assert.Contains("B", next.Skipped);
        Assert.False(next.Acted);
        Assert.Equal(0, next.Moved);
        await Reject(path + "/commands", end);
        await Edit(new("end_combat", room, TurnId: next.TurnId));
        Assert.Null((await View()).Encounter);
        await Command<StatusEffect>(host, HttpMethod.Post, root + $"/status-effects/{stun.Id}/self-test",
            etag: $"\"status-effect:{stun.Id:N}:{stun.Revision}\"");
        await Reject(root + "/combat/checks", new CombatCheck("STR"));
        clock.UtcNow = clock.UtcNow.AddSeconds(16);
        await Command<CombatRoll>(host, HttpMethod.Post, root + "/combat/checks", new CombatCheck("STR"));
    }
}
