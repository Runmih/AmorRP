using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Availability_is_opt_in_temporary_and_inactivity_is_management_only()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "54201");
        var root = $"/api/v2/seasons/{(await Create(owner)).Id}";
        using var other = factory.CreateClient();
        var id = (await Login(other, "54202", configureCrafting: false)).Character.Id;
        async Task<RpDirectoryEntry?> Read(bool management = false) =>
            (await owner.GetFromJsonAsync<RpDirectoryEntry[]>(root + "/directory" + (management ? "?management=true" : ""), ct))!
                .SingleOrDefault(x => x.Id == id);
        async Task Update(RpAvailability value, HttpStatusCode code = HttpStatusCode.OK)
        {
            using var res = await other.PostAsJsonAsync(root + "/availability", value, ct);
            Assert.Equal(code, res.StatusCode);
        }

        await Update(new(true, new string('a', 61)), HttpStatusCode.UnprocessableEntity);
        await Update(new(true, "", new string('b', 151)), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("online", (await Read())!.State);
        await Update(new(true));
        Assert.Equal("available", (await Read())!.State);
        await Update(new(false));
        Assert.Null((await Read())!.Availability);
        var info = new RpAvailability(true, "Amor Café", "Upstairs\nCome say hello.");
        await Update(info);
        Assert.Equal(info, (await Read())!.Availability);
        Assert.Equal(info, await other.GetFromJsonAsync<RpAvailability>(root + "/availability", ct));
        Assert.False((await owner.GetFromJsonAsync<RpAvailability>(root + "/availability", ct))!.Available);
        clock.UtcNow = clock.UtcNow.AddSeconds(46);
        Assert.Equal("offline", (await Read())!.State);
        Assert.Null((await Read())!.Availability);
        using var reconnect = await other.GetAsync(root + "/directory", ct);
        reconnect.EnsureSuccessStatusCode();
        Assert.Equal("online", (await Read())!.State);
        Assert.Null((await Read())!.Availability);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AmorDbContext>();
        var old = clock.UtcNow.AddDays(-30);
        await db.Characters.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.VerifiedAt, old), ct);
        await db.Sessions.Where(c => c.CharacterId == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, old), ct);
        Assert.Null(await Read());
        Assert.Equal("inactive", (await Read(true))!.State);
        using var back = await other.GetAsync(root + "/directory", ct);
        back.EnsureSuccessStatusCode();
        Assert.Equal("online", (await Read())!.State);
    }
}
