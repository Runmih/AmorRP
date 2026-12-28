using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Roleplay;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Theory]
    [InlineData("skill", false)]
    [InlineData("spell", true)]
    public async Task Enemy_ability_requires_assignment_range_preview_and_turn(string kind, bool atTarget)
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        await Login(host, "61531");
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var path = root + "/play-session";
        var distance = atTarget ? 10 : 6;
        var ability = new CombatSkill(Guid.NewGuid(), "Breath", "", kind, "magic", "selected", "automatic",
            "INT", 12, [new("damage", 1, 1)], 2, Range: distance, Pattern: atTarget ? [112] : [22], PatternSize: 15, AnchorAtTarget: atTarget);
        var other = ability with { Id = Guid.NewGuid(), Name = "Secret" };
        var library = await Command<SkillLibrary>(host, HttpMethod.Put, root + "/combat/skills", new SkillLibrary(1, [ability, other]));
        var design = new EnemyDesign(Guid.NewGuid(), true, new("Wyrm"), new(1, 20, 5), new(1, 6, 1), SkillIds: [ability.Id]);
        await Command<EnemyLibrary>(host, HttpMethod.Put, root + "/combat/enemies", new EnemyLibrary(0, [design]));
        Task<Guid> Edit(PlaySessionEdit edit) => Command<Guid>(host, HttpMethod.Post, path + "/commands", edit);
        async Task<PlaySessionView> View()
        {
            using var response = await host.PostAsync(path + "/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }
        var room = await Edit(new("start", Title: "Trial"));
        await Edit(new("layout", room, BoardVersion: 1, Layout: new(12, 40)));
        await Edit(new("place_figurine", room, Figurine: new(Index: distance, Label: "P")));
        await Edit(new("place_figurine", room, Figurine: new(Index: 0, Enemy: true, DesignId: design.Id)));
        await Edit(new("begin_combat", room));
        var view = await View();
        if (view.Encounter!.Current.Player != null)
        {
            await Edit(new("end_turn", room, TurnId: view.Encounter.TurnId));
            view = await View();
        }
        Assert.Equal(ability.Id, Assert.Single(view.EnemySkills!).Id);
        var pawn = view.Figurines!.Single(p => p.Index == distance);
        var cast = new PlaySessionEnemyAttack(view.Encounter!.Current.Pawn, design.Hit, design.Damage,
            Center: distance, Preview: [pawn.Id], SkillId: ability.Id, LibraryVersion: library.Version);
        PlaySessionEdit Use(PlaySessionEnemyAttack request) => new("enemy_attack", room, EnemyAttack: request, TurnId: view.Encounter.TurnId);
        async Task Reject(PlaySessionEnemyAttack request, HttpStatusCode status = HttpStatusCode.Conflict)
        {
            using var req = Request(HttpMethod.Post, path + "/commands", Use(request));
            using var response = await host.SendAsync(req, ct);
            Assert.Equal(status, response.StatusCode);
        }
        await Reject(cast with { SkillId = other.Id });
        await Reject(cast with { Center = distance + 1 }, HttpStatusCode.UnprocessableEntity);
        await Reject(cast with { Preview = [] });
        await Edit(Use(cast));
        await Reject(cast);
        var after = await View();
        Assert.True(after.Encounter!.Acted);
        Assert.Equal(view.AbilityPoints, after.AbilityPoints);
        Assert.Equal(view.Players.Single().Vitals!.HitPoints - 1, after.Players.Single().Vitals!.HitPoints);
        Assert.Contains(after.Rolls, r => r.Roller == "Wyrm" && r.Action.Contains("Breath"));
    }
}
