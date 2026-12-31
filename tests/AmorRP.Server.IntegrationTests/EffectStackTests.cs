using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Server.Features.Combat;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Duration_stacks_pause_tick_and_resume_after_leaving_without_duplicate_damage()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        await Login(host, "65519");
        var root = $"/api/v2/seasons/{(await Create(host)).Id}";
        var path = root + "/play-session";
        Task<Guid> Edit(PlaySessionEdit edit) => Command<Guid>(host, HttpMethod.Post, path + "/commands", edit);
        async Task<CombatSheet> Sheet() => (await host.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        async Task<MoodleGrant[]> Icons() => (await host.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active;
        async Task Tick()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CombatService>().TickEffects(ct);
        }
        async Task Apply(StatusEffect effect)
        {
            await Command<StatusEffect>(host, HttpMethod.Post, root + $"/status-effects/{effect.Id}/self-test",
                etag: $"\"status-effect:{effect.Id:N}:{effect.Revision}\"");
        }
        var poison = new StatusEffect(Guid.NewGuid(), 0, "Poison", 60, "dot", 1, null,
            new("Poison", "", 200002, 60, true), Damage: new(0, 6, 3), Stacks: new(3, 5, 1, true, "refresh"));
        poison = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + poison.Id, poison);
        var buff = new StatusEffect(Guid.NewGuid(), 0, "Might", 60, "stat", 2, "STR", null, Stacks: new(2, 4, 2, true, "extend"));
        buff = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + buff.Id, buff);
        var hp = (await Sheet()).HitPoints;
        await Apply(buff);
        await Apply(buff);
        Assert.Equal(4, Assert.Single((await Sheet()).ActiveEffects!, e => e.Name == "Might").Amount);
        var diceOnly = poison with { Id = Guid.NewGuid(), Revision = 0, Name = "Weak Poison", Amount = 0,
            Damage = new(1, 3, 3), Moodle = new("Weak Poison", "", 217001, 60, true) };
        diceOnly = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + diceOnly.Id, diceOnly);
        Assert.Equal(0, diceOnly.Amount);
        await Apply(diceOnly);
        Assert.Equal(3, Assert.Single(await Icons()).Stacks);
        await Command<StatusEffect>(host, HttpMethod.Delete, root + $"/status-effects/{diceOnly.Id}/self-test",
            etag: $"\"status-effect:{diceOnly.Id:N}:{diceOnly.Revision}\"");
        Assert.Empty(await Icons());
        Assert.Contains((await Sheet()).ActiveEffects!, e => e.Name == "Might");
        await Apply(poison);
        var room = await Edit(new("start", Title: "Test"));
        await Edit(new("place_figurine", room, Figurine: new(Index: 0, Label: "P")));
        await Edit(new("begin_combat", room));
        clock.UtcNow = clock.UtcNow.AddMinutes(4);
        await Tick();
        Assert.Equal(hp, (await Sheet()).HitPoints);
        Assert.Null(Assert.Single(await Icons()).ExpiresAt);
        using var response = await host.PostAsync(path + "/presence", null, ct);
        var battle = (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!.Encounter!;
        await Edit(new("end_turn", room, TurnId: battle.TurnId));
        Assert.Equal(hp - 1, (await Sheet()).HitPoints);
        Assert.Equal(2, Assert.Single(await Icons()).Stacks);
        Assert.Contains("Remaining: 2", Assert.Single(await Icons()).Effect.Description);
        await Edit(new("leave", room));
        Assert.NotNull(Assert.Single(await Icons()).ExpiresAt);
        clock.UtcNow = clock.UtcNow.AddSeconds(121);
        await Tick();
        await Tick();
        Assert.Equal(hp - 3, (await Sheet()).HitPoints);
        Assert.Empty(await Icons());
    }
}
