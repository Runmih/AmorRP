using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Discord;
using AmorRP.Contracts.Seasons;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Official_discord_links_without_rewards_and_keeps_eligible_group_settings_at_activation()
    {
        var ct = TestContext.Current.CancellationToken;
        const string key = "disposable-integration-test-service-key";
        const string official = "1234567890123456", guild = "1234567890123457", user = "1234567890123458", channel = "1234567890123459";
        const string root = "/api/v2/integrations/discord";
        using var factory = SeasonFactory().WithWebHostBuilder(b => b.UseSetting("DiscordRewards:ServiceKey", key)
            .UseSetting("AMORRP_DISCORD_GUILD_ID", official));
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "90001");
        var season = await Draft(owner, "First");
        await Transition(owner, season);
        using var alt = factory.CreateClient();
        await Login(alt, "90102");
        using var bot = factory.CreateClient();
        bot.DefaultRequestHeaders.Add("X-AmorRP-Discord-Key", key);
        var path = $"/api/v2/seasons/{season.Id}/discord";
        var status = await owner.GetFromJsonAsync<DiscordPlayerState>(path, ct);
        Assert.True(status!.Available);
        Assert.False(status.WritingEnabled);
        Assert.Equal(official, status.OfficialGuildId);
        async Task Link(HttpClient player)
        {
            var code = await Command<DiscordCode>(player, HttpMethod.Post, path + "/link");
            using var link = await bot.PostAsJsonAsync(root + "/players/redeem", new DiscordRedeem(code.Code, official, user), ct);
            Assert.True(link.IsSuccessStatusCode, await link.Content.ReadAsStringAsync(ct));
        }
        await Link(owner);
        await Link(alt);
        Assert.False((await owner.GetFromJsonAsync<DiscordPlayerState>(path, ct))!.Linked);
        Assert.True((await alt.GetFromJsonAsync<DiscordPlayerState>(path, ct))!.Linked);
        var group = await TreasuryGroup(owner, season);
        var groupPath = TreasuryPath(season, group)[..^9];
        var groupCode = await Command<DiscordCode>(owner, HttpMethod.Post, groupPath + "/discord/link");
        using var connected = await bot.PostAsJsonAsync(root + "/guilds/redeem", new DiscordRedeem(groupCode.Code, guild, user), ct);
        Assert.Equal(HttpStatusCode.OK, connected.StatusCode);
        foreach (var id in new[] { guild, official })
        {
            using var response = await bot.PutAsJsonAsync(root + "/guilds/" + id + "/channels", new DiscordChannels([channel], null, false), ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        var next = await Command<Season>(owner, HttpMethod.Post, "/api/v2/seasons", new SeasonCreate("Next", "", "Coins", "C", 0, season.Id));
        await Transition(owner, season, false);
        Assert.Empty((await bot.GetFromJsonAsync<DiscordGuilds>(root + "/guilds", ct))!.Leave);
        await Transition(owner, next);
        var servers = await bot.GetFromJsonAsync<DiscordGuilds>(root + "/guilds", ct);
        Assert.Contains(official, servers!.Connected);
        Assert.Contains(guild, servers.Connected);
        Assert.Empty(servers.Leave);
        path = $"/api/v2/seasons/{next.Id}/discord";
        await Link(owner);
        await Command<DiscordRewardPolicy>(owner, HttpMethod.Put, path + "/policy", new DiscordRewardPolicy(Enabled: true));
        var post = new DiscordPost("1234567890123460", guild, channel, user, [], 100, new string('a', 64), clock.UtcNow);
        using var award = await bot.PostAsJsonAsync(root + "/posts", post, ct);
        Assert.Equal(10, (await award.Content.ReadFromJsonAsync<DiscordAward>(ct))!.Amount);
        await Transition(owner, await Draft(owner, "Fresh"));
        servers = await bot.GetFromJsonAsync<DiscordGuilds>(root + "/guilds", ct);
        Assert.Equal(official, Assert.Single(servers!.Connected));
        Assert.Equal(guild, Assert.Single(servers.Leave));
    }
}
