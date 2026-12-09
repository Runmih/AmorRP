using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Roleplay;
using Xunit;

namespace AmorRP.Server.IntegrationTests;

public sealed partial class FoundationTests
{
    [Fact]
    public async Task Badge_designs_stay_with_the_creator_while_gifts_and_collections_follow_the_active_season()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var owner = factory.CreateClient();
        await Login(owner, "65501");
        using var artist = factory.CreateClient();
        var creator = (await Login(artist, "65502")).Character.Id;
        using var recipient = factory.CreateClient();
        var target = (await Login(recipient, "65503")).Character.Id;
        var first = await Create(owner, "First");
        var path = $"/api/v2/seasons/{first.Id}/badges";
        var settings = (await artist.GetFromJsonAsync<BadgeSettings>(path + "/settings", ct))!;
        Assert.Equal(3, settings.Limit);
        Assert.False(settings.CanEdit);
        using (var denied = Request(HttpMethod.Put, path + "/settings", new BadgeLimitEdit(1, settings.Version)))
        using (var response = await artist.SendAsync(denied, ct))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        settings = await Command<BadgeSettings>(owner, HttpMethod.Put, path + "/settings", new BadgeLimitEdit(1, settings.Version));
        Assert.Equal(1, settings.Limit);
        var design = await Command<Guid>(artist, HttpMethod.Post, path + "/designs", new BadgeCreate("Gold star", "For a friend", LogoBytes(200, 100)));
        using (var hidden = await recipient.GetAsync(path + $"/designs/{design}/image", ct))
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using (var forged = Request(HttpMethod.Post, path + "/awards", new BadgeGive(design, target)))
        using (var response = await owner.SendAsync(forged, ct))
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await Command<Guid>(artist, HttpMethod.Post, path + "/awards", new BadgeGive(design, target));
        await Command<Guid>(artist, HttpMethod.Post, path + "/awards", new BadgeGive(design, target));
        var badge = Assert.Single((await recipient.GetFromJsonAsync<BadgeCollection>(path + $"/collections/{target}", ct))!.Items);
        Assert.Equal(creator, badge.CreatorId);
        Assert.Equal(design, badge.Id);
        using (var image = await recipient.GetAsync(path + $"/designs/{design}/image", ct))
            Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);

        var next = await Create(owner, "Second");
        var nextPath = $"/api/v2/seasons/{next.Id}/badges";
        Assert.Empty((await recipient.GetFromJsonAsync<BadgeCollection>(nextPath + $"/collections/{target}", ct))!.Items);
        Assert.Empty((await recipient.GetFromJsonAsync<BadgeCollection>(path + $"/collections/{target}", ct))!.Items);
        Assert.Equal(design, Assert.Single((await artist.GetFromJsonAsync<BadgeDesign[]>(nextPath + "/designs", ct))!).Id);
        using (var over = Request(HttpMethod.Post, nextPath + "/designs", new BadgeCreate("Another", "", LogoBytes(32, 32))))
        using (var response = await artist.SendAsync(over, ct))
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await Command<Guid>(artist, HttpMethod.Post, nextPath + "/awards", new BadgeGive(design, target));
        Assert.Equal(design, Assert.Single((await recipient.GetFromJsonAsync<BadgeCollection>(nextPath + $"/collections/{target}", ct))!.Items).Id);
    }

    [Fact]
    public async Task Session_shares_server_rolls_and_board_edits_and_transfers_host_when_presence_expires()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        var hostId = (await Login(host, "65511")).Character.Id;
        using var guest = factory.CreateClient();
        var guestId = (await Login(guest, "65512")).Character.Id;
        using var other = factory.CreateClient();
        await Login(other, "65513");
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var path = root + "/play-session";
        async Task<PlaySessionState> Presence(HttpClient client)
        {
            using var response = await client.PostAsync(path + "/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!;
        }
        Task<Guid> Edit(HttpClient client, PlaySessionEdit edit) => Command<Guid>(client, HttpMethod.Post, path + "/commands", edit);
        var id = await Edit(host, new("start", Title: "Table night"));
        await Edit(host, new("invite", id, guestId));
        Assert.Equal(id, Assert.Single((await Presence(guest)).Invites).Id);
        Assert.Null((await Presence(other)).Current);
        await Edit(guest, new("accept", id));
        using (var unauthorized = Request(HttpMethod.Post, path + "/commands", new PlaySessionEdit("cell", id, Cell: new(0, 5, "Gate"), BoardVersion: 1)))
        using (var response = await guest.SendAsync(unauthorized, ct))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        await Edit(host, new("cell", id, Cell: new(0, 5, "Gate"), BoardVersion: 1));
        var guestView = (await Presence(guest)).Current!;
        Assert.Equal(new PlaySessionCell(0, 5, "Gate"), Assert.Single(guestView.Cells));
        await Command<CombatRoll>(guest, HttpMethod.Post, root + "/combat/checks", new CombatCheck("DEX"));
        Assert.Equal("DEX check", Assert.Single((await Presence(host)).Current!.Rolls).Action);
        Assert.Null((await Presence(other)).Current);

        clock.UtcNow = clock.UtcNow.AddSeconds(31);
        guestView = (await Presence(guest)).Current!;
        Assert.Equal(guestId, guestView.HostId);
        Assert.False(Assert.Single(guestView.Players, row => row.Id == hostId).Online);
        Assert.Equal("Gate", Assert.Single(guestView.Cells).Text);
        await Presence(host);
        await Edit(guest, new("host", id, hostId));
        Assert.Equal(hostId, (await Presence(host)).Current!.HostId);
        await Edit(host, new("kick", id, guestId));
        Assert.Null((await Presence(guest)).Current);
    }
}
