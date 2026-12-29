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
    public async Task Terrain_separates_occupancy_start_and_manual_traps()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        using var guest = factory.CreateClient();
        await Login(host, "65511");
        var id = (await Login(guest, "65512")).Character.Id;
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var path = root + "/play-session";
        Task<StatusEffect> Save(StatusEffect e) => Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + e.Id, e);
        var gravity = await Save(new(Guid.NewGuid(), 0, "Gravity", 60, "stat", -2, "STR", new("Gravity", "", 200001, 60, true)));
        var wet = await Save(new(Guid.NewGuid(), 0, "Wet", 60, "display", 0, null, new("Wet", "", 200002, 60, true)));
        var fire = await Save(new(Guid.NewGuid(), 0, "Fire", 0, "damage", 1, null, null, Damage: new(0, 6, 0)));
        var folder = Guid.NewGuid();
        var folders = root + "/editor-folders/terrain";
        await Command<EditorFolders>(host, HttpMethod.Put, folders, new EditorFolderEdit(0, "create", folder, "Test"));
        var terrain = TerrainLibrary.Default with { Tiles = [.. TerrainLibrary.Default.Tiles, new("Grass", "Floor", "446633", "")], NewFolder = folder };
        terrain.Tiles[5] = terrain.Tiles[5] with { Mode = "automatic", Always = [gravity.Reference(), wet.Reference()], TurnStart = [fire.Reference()] };
        terrain.Tiles[6] = terrain.Tiles[6] with { Mode = "trap", Hidden = true, Damage = new(1, 1, 2), Manual = [gravity.Reference(), fire.Reference(), wet.Reference()] };
        {
            var rejected = terrain with { Tiles = [.. terrain.Tiles] };
            rejected.Tiles[5] = terrain.Tiles[5] with { TurnStart = [wet.Reference()] };
            using var requestInvalid = Request(HttpMethod.Put, root + "/combat/terrain", rejected);
            using var responseInvalid = await host.SendAsync(requestInvalid, ct);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, responseInvalid.StatusCode);
            Assert.Contains("invalid_effect", await responseInvalid.Content.ReadAsStringAsync(ct));
        }
        await Command<TerrainLibrary>(host, HttpMethod.Put, root + "/combat/terrain", terrain);
        var tree = await host.GetFromJsonAsync<EditorFolders>(folders, ct);
        Assert.Equal(folder, tree!.Placements[TerrainTile.FolderKey(8)]);
        var creator = root + "/editor-folders/creator";
        var imported = (await host.GetFromJsonAsync<EditorFolders>(creator, ct))!;
        var tile = EditorFolders.CreatorKey("terrain", TerrainTile.FolderKey(8));
        var effectKey = EditorFolders.CreatorKey("effects", gravity.Id);
        var branch = imported.Placements[tile];
        Assert.Equal("Test", imported.Folders.Single(f => f.Id == branch).Name);
        var mixed = await Command<EditorFolders>(host, HttpMethod.Put, creator,
            new EditorFolderEdit(imported.Version, "move", branch, ItemId: effectKey));
        Assert.Equal(branch, mixed.Placements[tile]);
        Assert.Equal(branch, mixed.Placements[effectKey]);
        Assert.NotEqual(tile, EditorFolders.CreatorKey("classes", TerrainTile.FolderKey(8)));
        using (var creatorDenied = await guest.GetAsync(creator, ct)) Assert.Equal(HttpStatusCode.Forbidden, creatorDenied.StatusCode);
        using (var command = Request(HttpMethod.Put, creator, new EditorFolderEdit(mixed.Version, "delete", branch)))
        using (var creatorDenied = await guest.SendAsync(command, ct)) Assert.Equal(HttpStatusCode.Forbidden, creatorDenied.StatusCode);
        var original = (await host.GetFromJsonAsync<EditorFolders>(folders, ct))!;
        Assert.Equal(folder, Assert.Single(original.Placements).Value);
        Task<Guid> Edit(HttpClient client, PlaySessionEdit edit) => Command<Guid>(client, HttpMethod.Post, path + "/commands", edit);
        async Task<PlaySessionView> View(HttpClient client)
        {
            using var response = await client.PostAsync(path + "/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }
        async Task<CombatSheet> Sheet() => (await guest.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        async Task<MoodleGrant[]> Personal(HttpClient client) =>
            (await client.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active;
        var room = await Edit(host, new("start", Title: "Trial"));
        await Edit(host, new("invite", room, id));
        await Edit(guest, new("accept", room));
        await Edit(host, new("paint", room, BoardVersion: 1, Paint: [new(0, 5, ""), new(1, 6, "")]));
        var hp = (await Sheet()).HitPoints;
        await Edit(guest, new("place_figurine", room, Figurine: new(Index: 0, Label: "P")));
        Assert.Contains((await Sheet()).ActiveEffects!, e => e.Name == "Gravity");
        Assert.Equal(hp, (await Sheet()).HitPoints);
        Assert.Contains((await View(host)).Moodles![id], x => x.Effect.Name == "Gravity");
        Assert.Contains((await View(host)).Moodles![id], x => x.Effect.Name == "Wet");
        var standing = await Personal(guest);
        var board = (await View(host)).Moodles![id];
        Assert.Equal(board.Select(x => (x.Effect, x.ExpiresAt)).OrderBy(x => x.Effect.Name),
            standing.Select(x => (x.Effect, x.ExpiresAt)).OrderBy(x => x.Effect.Name));
        var wetGrant = Assert.Single(standing, g => g.Effect.Name == "Wet");
        Assert.Null(wetGrant.ExpiresAt);
        Assert.Contains(standing, g => g.Effect.Name == "Gravity");
        Assert.DoesNotContain(await Personal(host), g => g.Effect.Name == "Wet");
        var hidden = await View(guest);
        Assert.DoesNotContain(hidden.Cells, c => c.Index == 1);
        Assert.DoesNotContain(hidden.Palette!, t => t.Mode == "trap");
        await Edit(host, new("begin_combat", room));
        Assert.Contains(wetGrant, await Personal(guest));
        Assert.Equal(hp - 1, (await Sheet()).HitPoints);
        var view = await View(host);
        await Edit(guest, new("end_turn", room, TurnId: view.Encounter!.TurnId));
        Assert.Equal(hp - 2, (await Sheet()).HitPoints);
        view = await View(host);
        var pawn = Assert.Single(view.Figurines!);
        await Edit(guest, new("move_figurine", room, Figurine: new(pawn.Id, 1, Version: pawn.Version), TurnId: view.Encounter!.TurnId));
        Assert.DoesNotContain((await Sheet()).ActiveEffects!, e => e.Name == "Gravity");
        Assert.DoesNotContain((await View(host)).Moodles?.GetValueOrDefault(id) ?? [], x => x.Effect.Name == "Wet");
        Assert.Equal(hp - 2, (await Sheet()).HitPoints);
        Assert.DoesNotContain(await Personal(guest), g => g.Effect.Name is "Wet" or "Gravity");
        async Task Trap(string command) => await Edit(host, new("trap", room, BoardVersion: (await View(host)).BoardVersion,
            Trap: new(1, command, pawn.Id)));
        using var request = Request(HttpMethod.Post, path + "/commands", new PlaySessionEdit("trap", room, BoardVersion: view.BoardVersion, Trap: new(1, "roll")));
        using var denied = await guest.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await Trap("reveal");
        Assert.Contains((await View(guest)).Cells, c => c.Index == 1);
        await Trap("hide");
        Assert.DoesNotContain((await View(guest)).Cells, c => c.Index == 1);
        await Trap("roll");
        Assert.Equal(3, (await View(host)).Cells.Single(c => c.Index == 1).LastRoll);
        await Trap("half");
        Assert.Equal(hp - 3, (await Sheet()).HitPoints);
        await Trap("full");
        Assert.Equal(hp - 6, (await Sheet()).HitPoints);
        await Trap("effects");
        Assert.Equal(hp - 7, (await Sheet()).HitPoints);
        var applied = await Personal(guest);
        var timedWet = Assert.Single(applied, g => g.Effect.Name == "Wet");
        Assert.Equal(wet.Moodle, timedWet.Effect);
        Assert.Equal(clock.UtcNow.AddSeconds(wet.DurationSeconds).ToUnixTimeMilliseconds(),
            timedWet.ExpiresAt!.Value.ToUnixTimeMilliseconds());
        Assert.Contains((await View(host)).Moodles![id], icon => icon.Effect == timedWet.Effect && icon.ExpiresAt == timedWet.ExpiresAt);
        var trapped = Assert.Single(applied, g => g.Effect.Name == "Gravity");
        Assert.NotNull(trapped.ExpiresAt);
        Assert.DoesNotContain(await Personal(host), g => g.Effect.Name is "Gravity" or "Wet");
        Assert.Contains((await View(host)).Moodles![id], icon => icon.Effect == trapped.Effect && icon.ExpiresAt == trapped.ExpiresAt);
        view = await View(guest);
        Assert.False(view.Encounter!.Acted);
        Assert.Contains(view.Rolls, r => r.Action.Contains("Rolled"));
        clock.UtcNow = clock.UtcNow.AddSeconds(wet.DurationSeconds + 1);
        Assert.DoesNotContain(await Personal(guest), g => g.Effect.Name == "Wet");
        Assert.DoesNotContain((await View(host)).Moodles?.GetValueOrDefault(id) ?? [], icon => icon.Effect.Name == "Wet");
    }
}
