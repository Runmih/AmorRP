using System.Net;
using System.Net.Http.Json;
using AmorRP.Contracts.Auth;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Groups;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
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
    public async Task Editor_folders_share_recipe_placements_without_granting_edit_access()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        using var creator = factory.CreateClient();
        await Login(host, "65541");
        var creatorId = (await Login(creator, "65542")).Character.Id;
        var season = await Create(host);
        await GrantHome(host, season, creatorId, "items.potion.define");
        var recipe = await Recipe(host, season, cost: 1);
        var path = $"/api/v2/seasons/{season.Id}/editor-folders/alchemy";
        var folder = Guid.NewGuid();
        var created = await Command<EditorFolders>(host, HttpMethod.Put, path, new EditorFolderEdit(0, "create", folder, "Medicines"));
        var filed = await Command<EditorFolders>(host, HttpMethod.Put, path, new EditorFolderEdit(created.Version, "move", folder, ItemId: recipe.Id));
        var shared = $"/api/v2/seasons/{season.Id}/editor-folders/creator";
        var content = (await creator.GetFromJsonAsync<EditorFolders>(shared, ct))!;
        Assert.Contains(EditorFolders.CreatorKey("alchemy", recipe.Id), content.Placements.Keys);
        using (var edit = Request(HttpMethod.Put, shared, new EditorFolderEdit(content.Version, "create", Guid.NewGuid(), "Unauthorized")))
        using (var result = await creator.SendAsync(edit, ct)) Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
        var visible = (await creator.GetFromJsonAsync<EditorFolders>(path, ct))!;
        Assert.Equal("Medicines", Assert.Single(visible.Folders).Name);
        Assert.Equal(folder, visible.Placements[recipe.Id]);
        using (var request = Request(HttpMethod.Put, path, new EditorFolderEdit(visible.Version, "delete", folder)))
        using (var denied = await creator.SendAsync(request, ct)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var request = Request(HttpMethod.Put, path, new EditorFolderEdit(created.Version, "delete", folder)))
        using (var stale = await host.SendAsync(request, ct)) Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var removed = await Command<EditorFolders>(host, HttpMethod.Put, path, new EditorFolderEdit(filed.Version, "delete", folder));
        Assert.Empty(removed.Folders);
        Assert.Empty(removed.Placements);
        Assert.Equal(recipe.Id, (await creator.GetFromJsonAsync<Definition>($"/api/v2/seasons/{season.Id}/item-definitions/{recipe.Id}", ct))!.Id);
    }

    [Fact]
    public async Task Editor_folder_tree_preserves_contents_when_branches_are_moved_or_removed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        using var creator = factory.CreateClient();
        await Login(host, "65543");
        var creatorId = (await Login(creator, "65544")).Character.Id;
        var season = await Create(host);
        await GrantHome(host, season, creatorId, "items.potion.create");
        var recipe = await Recipe(host, season, cost: 1);
        var path = $"/api/v2/seasons/{season.Id}/editor-folders/alchemy";
        var combat = Guid.NewGuid();
        var supplies = Guid.NewGuid();
        var tonics = Guid.NewGuid();
        var recovery = Guid.NewGuid();
        var anotherRecovery = Guid.NewGuid();
        var tree = await Command<EditorFolders>(host, HttpMethod.Put, path, new EditorFolderEdit(0, "create", combat, "Combat"));

        async Task Edit(string action, Guid? folder, string? name = null, Guid? parent = null, Guid? item = null) =>
            tree = await Command<EditorFolders>(host, HttpMethod.Put, path, new EditorFolderEdit(tree.Version, action, folder, name, item, parent));
        await Edit("create", supplies, "Supplies");
        await Edit("create", tonics, "Tonics", combat);
        await Edit("create", recovery, "Recovery", tonics);
        await Edit("create", anotherRecovery, "Recovery", supplies);
        await Edit("move", tonics, item: recipe.Id);

        using (var request = Request(HttpMethod.Put, path, new EditorFolderEdit(tree.Version, "move-folder", combat, ParentId: recovery)))
        using (var rejected = await host.SendAsync(request, ct)) Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        await Edit("move-folder", tonics, parent: supplies);
        var shared = (await creator.GetFromJsonAsync<EditorFolders>(path, ct))!;
        Assert.Equal(supplies, Assert.Single(shared.Folders, folder => folder.Id == tonics).ParentId);
        Assert.Equal(tonics, Assert.Single(shared.Folders, folder => folder.Id == recovery).ParentId);
        Assert.Equal(tonics, shared.Placements[recipe.Id]);

        await Edit("delete", tonics);
        var promoted = Assert.Single(tree.Folders, folder => folder.Id == recovery);
        Assert.Equal(supplies, promoted.ParentId);
        Assert.Equal("Recovery (2)", promoted.Name);
        Assert.Equal(supplies, tree.Placements[recipe.Id]);
        await Edit("move-folder", recovery);
        Assert.Null(Assert.Single(tree.Folders, folder => folder.Id == recovery).ParentId);
        await Edit("move", null, item: recipe.Id);
        Assert.Empty(tree.Placements);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Proximity_effects_require_matching_session_reports_and_refresh_as_players_move(bool linked)
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        using var ally = factory.CreateClient();
        using var secondAlly = factory.CreateClient();
        var hostId = (await Login(host, "65531")).Character.Id;
        var allyId = (await Login(ally, "65532")).Character.Id;
        var secondId = (await Login(secondAlly, "65533")).Character.Id;
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var group = await Command<AmorRP.Contracts.Groups.Group>(host, HttpMethod.Post, root + "/groups", new GroupWrite("Pack", ""));
        await Command<Receipt>(ally, HttpMethod.Post, root + $"/groups/{group.Id}/join", new GroupJoin());
        await Command<Receipt>(secondAlly, HttpMethod.Post, root + $"/groups/{group.Id}/join", new GroupJoin());
        var pack = new StatusEffect(Guid.NewGuid(), 0, "Pack strength", 90, "check", 2, "STR",
            new("Pack strength", "Stay close.", 200001, 90, false),
            Proximity: new("pack", group.Id, null, 5, 2));
        pack = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + pack.Id, pack);
        var aura = new StatusEffect(Guid.NewGuid(), 0, "Miasma", 0, "check", -1, "CON", null,
            Proximity: new("aura", group.Id, null, 5, 1));
        await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + aura.Id, aura);
        var sprint = new StatusEffect(Guid.NewGuid(), 0, "Pack agility", 60, "stat", 4, "DEX", null,
            Proximity: new("pack", group.Id, null, 5, 2, OnUse: true));
        sprint = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + sprint.Id, sprint);
        var draft = new CombatSkill(Guid.NewGuid(), "Rally the pack", "", "skill", "spark", "self", "automatic", "DEX", 12,
            [new("status", Status: sprint.Reference())]);
        var rally = draft with { Id = Guid.NewGuid(), Name = "Gather", Effects = [new("status", Status: pack.Reference())] };
        var library = await Command<SkillLibrary>(host, HttpMethod.Put, root + "/combat/skills", new SkillLibrary(1, [draft, rally]));
        var scout = new SeasonClass(Guid.NewGuid(), "Scout", "", [], [draft.Id, rally.Id]);
        var policy = await Command<ClassSelection>(host, HttpMethod.Put, root + "/classes/policy", new ClassPolicyEdit(1, new(1, 0, [scout])));
        await Command<ClassSelection>(host, HttpMethod.Put, root + "/classes/selection", new ClassSelectionEdit(policy.PolicyVersion, 1, [scout.Id], 0));
        var bearer = new StatusEffect(Guid.NewGuid(), 0, "Torch bearer", 60, "stat", 4, "CHA",
            new("Torch bearer", "The torch guides you.", 200003, 60, false));
        bearer = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + bearer.Id, bearer);
        var delivery = new StatusProximity("aura", group.Id, null, 5, 1, OnUse: true, SelfEffect: bearer.Reference());
        var torchEffect = new StatusEffect(Guid.NewGuid(), 0, "Torchlight", 60, "stat", 4, "WIS",
            new("Torchlight", "There is a light nearby.", 200002, 60, false), Proximity: linked ? null : delivery);
        torchEffect = await Command<StatusEffect>(host, HttpMethod.Put, root + "/status-effects/" + torchEffect.Id, torchEffect);
        var torchLink = torchEffect.Reference() with { Delivery = linked ? delivery : null };
        var categories = (await host.GetFromJsonAsync<CategoryPage>(root + "/categories", ct))!.Items;
        var category = Assert.Single(categories, row => row.AllowedTypeIds.Contains("other")).Id;
        var torch = await Command<Definition>(host, HttpMethod.Post, root + "/item-definitions", new DefinitionWrite(
            "other", "Torch", category, "", true, new(1, ""), StatusEffect: torchLink, AppliesWhileCarried: true));
        var carried = await Command<Holding>(host, HttpMethod.Post, root + "/inventory/rewards", new ItemReward(allyId, torch.Id, torch.Revision, 1));
        async Task<MoodleGrant[]> Moodles(HttpClient client) =>
            (await client.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active;
        Assert.Empty(await Moodles(ally));
        await Command<StatusEffect>(host, HttpMethod.Post, root + $"/status-effects/{pack.Id}/self-test", etag: $"\"status-effect:{pack.Id:N}:{pack.Revision}\"");
        Assert.Equal("Stay close.\n\nBuff Power: 1", Assert.Single(await Moodles(host)).Effect.Description);
        var baseline = (await host.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        await Command<StatusEffect>(host, HttpMethod.Post, root + $"/status-effects/{sprint.Id}/self-test", etag: $"\"status-effect:{sprint.Id:N}:{sprint.Revision}\"");
        Assert.Equal(baseline.ArmorClass + 2, (await host.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!.ArmorClass);
        clock.UtcNow = clock.UtcNow.AddSeconds(31);
        Assert.Equal(baseline.ArmorClass, (await host.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!.ArmorClass);

        Task<Guid> Edit(HttpClient client, PlaySessionEdit change) =>
            Command<Guid>(client, HttpMethod.Post, root + "/play-session/commands", change);
        var room = await Edit(host, new("start", Title: "Auras"));
        await Edit(host, new("invite", room, allyId));
        await Edit(host, new("invite", room, secondId));
        await Edit(ally, new("accept", room));
        await Edit(secondAlly, new("accept", room));
        async Task Observe(HttpClient client, Guid sessionId, params PlaySessionDistance[] distances)
        {
            using var response = await client.PostAsJsonAsync(root + "/play-session/presence", new PlaySessionPresence(sessionId, distances), ct);
            response.EnsureSuccessStatusCode();
            Assert.True((await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!.ProximityEnabled);
        }
        Task<CombatRoll> Check(string ability) => Command<CombatRoll>(host, HttpMethod.Post, root + "/combat/checks", new CombatCheck(ability));
        Task<CombatRoll> CheckBearer() => Command<CombatRoll>(ally, HttpMethod.Post, root + "/combat/checks", new CombatCheck("CHA"));

        await Observe(host, room, new(allyId, 2), new(secondId, 4));
        Assert.Equal(0, (await Check("STR")).StatusModifier);
        await Observe(ally, room);
        Assert.Equal(1, (await CheckBearer()).Modifier);
        Assert.Equal("Torch bearer", Assert.Single(await Moodles(ally)).Effect.Name);
        Assert.Empty(await Moodles(host));
        await Observe(ally, room, new PlaySessionDistance(hostId, 3));
        Assert.Equal(0, (await Check("STR")).StatusModifier);
        await Command<SkillResult>(host, HttpMethod.Post, root + "/combat/skill-uses", new SkillUse(rally.Id, library.Version, null));
        Assert.Equal(2, (await Check("STR")).StatusModifier);
        Assert.Equal(0, (await Check("CON")).StatusModifier);
        Assert.Equal(-1, (await Check("DEX")).Modifier);
        Assert.Equal(1, (await Check("WIS")).Modifier);
        var firstPack = Assert.Single(await Moodles(host), grant => grant.Effect.Name == "Pack strength");
        Assert.Equal("Stay close.\n\nBuff Power: 1", firstPack.Effect.Description);
        Assert.Equal("There is a light nearby.", Assert.Single(await Moodles(host), grant => grant.Effect.Name == "Torchlight").Effect.Description);
        Assert.DoesNotContain(await Moodles(ally), grant => grant.Effect.Name == "Torchlight");
        await Command<SkillResult>(host, HttpMethod.Post, root + "/combat/skill-uses", new SkillUse(draft.Id, library.Version, null));
        Assert.Equal(1, (await Check("DEX")).Modifier);
        Assert.Equal(0, (await Check("DEX")).StatusModifier);
        await Command<Holding>(ally, HttpMethod.Post, root + $"/inventory/{carried.Id}/discard", new DiscardRequest(1, carried.Version));
        Assert.Equal(-1, (await Check("WIS")).Modifier);
        Assert.Equal(-1, (await CheckBearer()).Modifier);
        var consumable = await Command<Definition>(host, HttpMethod.Post, root + "/item-definitions", new DefinitionWrite(
            "other", "Torch potion", category, "", true, new(1, ""), StatusEffect: torchLink));
        var potion = await Command<Holding>(host, HttpMethod.Post, root + "/inventory/rewards", new ItemReward(allyId, consumable.Id, consumable.Revision, 1));
        await Command<ConsumptionResult>(ally, HttpMethod.Post, root + $"/inventory/{potion.Id}/use", new ConsumptionRequest(potion.Version, false, ""));
        Assert.Equal(1, (await Check("WIS")).Modifier);
        await Observe(secondAlly, Guid.NewGuid(), new PlaySessionDistance(hostId, 4));
        Assert.Equal(2, (await Check("STR")).StatusModifier);
        await Observe(secondAlly, room, new PlaySessionDistance(hostId, 4));
        Assert.Equal(4, (await Check("STR")).StatusModifier);
        var fullPack = Assert.Single(await Moodles(host), grant => grant.Effect.Name == "Pack strength");
        Assert.Equal(firstPack.Id, fullPack.Id);
        Assert.Equal("Stay close.\n\nBuff Power: 2", fullPack.Effect.Description);
        Assert.Equal(0, (await Check("CON")).StatusModifier);
        await Observe(ally, room, new PlaySessionDistance(hostId, 8));
        Assert.Equal(2, (await Check("STR")).StatusModifier);
        Assert.DoesNotContain(await Moodles(host), grant => grant.Effect.Name == "Torchlight");
        Assert.Equal(1, (await CheckBearer()).Modifier);
        clock.UtcNow = clock.UtcNow.AddSeconds(13);
        Assert.Equal(0, (await Check("STR")).StatusModifier);
        Assert.Equal(0, (await Check("CON")).StatusModifier);
        Assert.Equal(-1, (await Check("DEX")).Modifier);
        Assert.Equal(-1, (await Check("WIS")).Modifier);
        Assert.Empty(await Moodles(host));
        Assert.Empty(await Moodles(ally));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Passive_spells_follow_current_access_outside_sessions_and_cannot_be_cast(bool linked)
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory(); await Migrate(factory);
        using var owner = factory.CreateClient(); var first = (await Login(owner, "65535")).Character;
        using var ally = factory.CreateClient(); var second = (await Login(ally, "65536")).Character;
        var season = await Create(owner);
        var root = $"/api/v2/seasons/{season.Id}";
        var group = await Command<AmorRP.Contracts.Groups.Group>(owner, HttpMethod.Post, root + "/groups", new GroupWrite("Amor Maids", ""));
        await Command<Receipt>(ally, HttpMethod.Post, root + $"/groups/{group.Id}/join", new GroupJoin());
        var pack = new StatusEffect(Guid.NewGuid(), 0, "Maid company", 15, "check", 2, "CHA",
            new("Maid company", "Stay close.", 200001, 15, false), Proximity: new("pack", group.Id, null, 5, 2, OnUse: true));
        pack = await Command<StatusEffect>(owner, HttpMethod.Put, root + "/status-effects/" + pack.Id, pack);
        var constitution = pack with { Proximity = linked ? null : pack.Proximity, Id = Guid.NewGuid(), Revision = 0, Name = "Maid resilience", Modifier = "stat", Ability = "CON", Moodle = null };
        constitution = await Command<StatusEffect>(owner, HttpMethod.Put, root + "/status-effects/" + constitution.Id, constitution);
        var spell = new CombatSkill(Guid.NewGuid(), "Maid company", "", "spell", "spark", "self", "automatic", "CHA", 10,
            [new("status", Status: pack.Reference()), new("status", Status: constitution.Reference() with { Delivery = linked ? pack.Proximity : null })], AlwaysActive: true);
        var library = await Command<SkillLibrary>(owner, HttpMethod.Put, root + "/combat/skills", new SkillLibrary(1, [spell]));
        var senior = new SeasonClass(Guid.NewGuid(), "Senior maid", "", [], [spell.Id]);
        var junior = new SeasonClass(Guid.NewGuid(), "Junior maid", "", [], [spell.Id]);
        var classes = await Command<ClassSelection>(owner, HttpMethod.Put, root + "/classes/policy", new ClassPolicyEdit(1, new(1, 0, [senior, junior])));
        await Command<ClassSelection>(owner, HttpMethod.Put, root + "/classes/selection", new ClassSelectionEdit(classes.PolicyVersion, 1, [senior.Id], 0));
        await Command<ClassSelection>(ally, HttpMethod.Put, root + "/classes/selection", new ClassSelectionEdit(classes.PolicyVersion, 1, [junior.Id], 0));

        async Task<PlaySessionState> Observe(HttpClient client, Character peer, float distance, Guid? room = null)
        {
            using var response = await client.PostAsJsonAsync(root + "/play-session/presence",
                new PlaySessionPresence(room, room.HasValue ? [new(peer.Id, distance)] : [],
                    new(35, 128, [new(peer.DisplayName, peer.HomeWorldId, distance)])), ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!;
        }
        Task<CombatRoll> Check(HttpClient client) => Command<CombatRoll>(client, HttpMethod.Post, root + "/combat/checks", new CombatCheck("CHA"));
        async Task<MoodleGrant[]> Moodles(HttpClient client) =>
            (await client.GetFromJsonAsync<MoodleGrants>("/api/v2/me/moodle-effects", ct))!.Active;

        var initial = await Observe(owner, second, 2);
        Assert.True(initial.WorldProximityEnabled);
        Assert.Null(initial.Current);
        Assert.Equal(0, (await Check(owner)).StatusModifier);
        await Observe(ally, first, 2);
        Assert.Equal(2, (await Check(owner)).StatusModifier);
        Assert.Equal(2, (await Check(ally)).StatusModifier);
        var sheet = (await owner.GetFromJsonAsync<CombatSheet>(root + "/combat", ct))!;
        Assert.Empty(sheet.Skills!);
        Assert.Contains(sheet.ActiveEffects!, effect => effect.Kind == "stat" && effect.Ability == "CON" && effect.Amount == 2);
        Assert.Null(Assert.Single(await Moodles(owner)).ExpiresAt);
        using (var cast = Request(HttpMethod.Post, root + "/combat/skill-uses", new SkillUse(spell.Id, library.Version, null)))
        using (var denied = await owner.SendAsync(cast, ct)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        clock.UtcNow = clock.UtcNow.AddSeconds(16);
        await Observe(owner, second, 2); await Observe(ally, first, 2);
        Assert.Equal(2, (await Check(ally)).StatusModifier);
        await Observe(ally, first, 8);
        Assert.Equal(0, (await Check(owner)).StatusModifier);
        Assert.Empty(await Moodles(owner));
        await Observe(ally, first, 2);
        Assert.Equal(2, (await Check(owner)).StatusModifier);

        var room = await Command<Guid>(owner, HttpMethod.Post, root + "/play-session/commands", new PlaySessionEdit("start", Title: "Maid session"));
        await Command<Guid>(owner, HttpMethod.Post, root + "/play-session/commands", new PlaySessionEdit("invite", room, second.Id));
        await Command<Guid>(ally, HttpMethod.Post, root + "/play-session/commands", new PlaySessionEdit("accept", room));
        Assert.Empty((await Observe(owner, second, 2, room)).Current!.Skills!);
        await Observe(ally, first, 2, room);
        Assert.Equal(2, (await Check(owner)).StatusModifier);
        await Command<ClassSelection>(owner, HttpMethod.Put, root + "/classes/policy",
            new ClassPolicyEdit(classes.PolicyVersion, classes.Policy with { Classes = [senior, junior with { SkillIds = [] }] }));
        Assert.Equal(0, (await Check(ally)).StatusModifier);
        Assert.Empty(await Moodles(ally));
        Assert.Equal(2, (await Check(owner)).StatusModifier);
    }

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
        var design = await Command<Guid>(artist, HttpMethod.Post, path + "/designs", new BadgeCreate("Gold star", "For a friend", LogoBytes(512, 256)));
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
        {
            Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
            using var artwork = SkiaSharp.SKBitmap.Decode(await image.Content.ReadAsByteArrayAsync(ct));
            Assert.Equal(BadgeCreate.ArtworkEdge, artwork.Width);
            Assert.Equal(BadgeCreate.ArtworkEdge / 2, artwork.Height);
        }

        var editPath = path + $"/designs/{design}";
        var edit = new BadgeEdit("Silver star", "Updated description", badge.Version, LogoBytes(64, 64));
        using (var forbidden = Request(HttpMethod.Put, editPath, edit))
        using (var response = await recipient.SendAsync(forbidden, ct))
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var key = Guid.CreateVersion7(clock.GetUtcNow());
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var save = Request(HttpMethod.Put, editPath, edit, key);
            using var response = await artist.SendAsync(save, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<CommandResult<BadgeDesign>>(ct))!.Result;
            Assert.Equal(badge.Version + 1, result.Version);
        }
        using (var stale = Request(HttpMethod.Put, editPath, edit with { Title = "Stale draft" }))
        using (var response = await artist.SendAsync(stale, ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("badge_design_changed", await response.Content.ReadAsStringAsync(ct));
        }
        var textOnly = await Command<BadgeDesign>(artist, HttpMethod.Put, editPath, new BadgeEdit("Silver star", "Text only", badge.Version + 1));
        var updated = Assert.Single((await recipient.GetFromJsonAsync<BadgeCollection>(path + $"/collections/{target}", ct))!.Items);
        Assert.Equal(textOnly, updated);
        Assert.Equal(design, updated.Id);
        Assert.Equal("Silver star", updated.Title);
        Assert.Equal("Text only", updated.Text);
        using (var image = await recipient.GetAsync(editPath + "/image", ct))
        {
            image.EnsureSuccessStatusCode();
            using var artwork = SkiaSharp.SKBitmap.Decode(await image.Content.ReadAsByteArrayAsync(ct));
            Assert.Equal(64, artwork.Width);
            Assert.Equal(64, artwork.Height);
        }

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
        var policyPath = root + "/combat/policy";
        var combatPolicy = (await host.GetFromJsonAsync<CombatPolicy>(policyPath, ct))!;
        Assert.Equal(CombatPolicy.DefaultBaseMovement, combatPolicy.BaseMovement);
        await Command<CombatPolicy>(host, HttpMethod.Put, policyPath, combatPolicy with { BaseMovement = 7 });
        var scout = new SeasonClass(Guid.NewGuid(), "Scout", "", [], MovementModifier: 2);
        var armored = new SeasonClass(Guid.NewGuid(), "Armored", "", [], MovementModifier: -1);
        var classes = await Command<ClassSelection>(host, HttpMethod.Put, root + "/classes/policy",
            new ClassPolicyEdit(1, new(2, 0, [scout, armored])));
        await Command<ClassSelection>(guest, HttpMethod.Put, root + "/classes/selection",
            new ClassSelectionEdit(classes.PolicyVersion, 1, [scout.Id, armored.Id], 0));
        var guestSheet = await Command<CombatSheet>(host, HttpMethod.Put, root + $"/combat/health/{guestId}", new CombatHealthEdit(12));
        Assert.Equal(8, guestSheet.Movement);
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
        Assert.Null(Assert.Single((await Presence(host)).Current!.Players, row => row.Id == guestId).Vitals);
        Assert.Null((await Presence(other)).Current);
        await Edit(guest, new("accept", id));
        using (var unauthorized = Request(HttpMethod.Post, path + "/commands", new PlaySessionEdit("cell", id, Cell: new(0, 5, "Gate"), BoardVersion: 1)))
        using (var response = await guest.SendAsync(unauthorized, ct))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        await Edit(host, new("cell", id, Cell: new(0, 5, "Gate"), BoardVersion: 1));
        var guestView = (await Presence(guest)).Current!;
        Assert.Equal(new PlaySessionCell(0, 5, "Gate"), Assert.Single(guestView.Cells));
        Assert.NotNull(Assert.Single(guestView.Players, row => row.Id == guestId).Vitals);
        var teammate = Assert.Single(guestView.Players, row => row.Id == hostId);
        Assert.NotNull(teammate.Vitals);
        Assert.NotNull(teammate.ArmorClass);
        Assert.Equal(6, teammate.Scores!.Length);
        using (var forbidden = Request(HttpMethod.Put, root + $"/combat/health/{hostId}", new CombatHealthEdit(1)))
        using (var response = await guest.SendAsync(forbidden, ct))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await Command<CombatSheet>(host, HttpMethod.Put, root + $"/combat/health/{guestId}", new CombatHealthEdit(11));
        Assert.Equal(11, Assert.Single((await Presence(guest)).Current!.Players, row => row.Id == guestId).Vitals!.HitPoints);
        await Command<CombatRoll>(guest, HttpMethod.Post, root + "/combat/checks", new CombatCheck("DEX"));
        var hostView = (await Presence(host)).Current!;
        Assert.Equal("DEX check", Assert.Single(hostView.Rolls).Action);
        Assert.Equal(new CharacterVitals(11, CombatRules.StartingHitPoints, 8),
            Assert.Single(hostView.Players, row => row.Id == guestId).Vitals);
        Assert.Equal(new CharacterVitals(CombatRules.StartingHitPoints, CombatRules.StartingHitPoints, 7),
            Assert.Single(hostView.Players, row => row.Id == hostId).Vitals);
        Assert.Null((await Presence(other)).Current);

        clock.UtcNow = clock.UtcNow.AddSeconds(31);
        guestView = (await Presence(guest)).Current!;
        Assert.Equal(guestId, guestView.HostId);
        Assert.False(Assert.Single(guestView.Players, row => row.Id == hostId).Online);
        Assert.All(guestView.Players, row => Assert.NotNull(row.Vitals));
        Assert.Equal("Gate", Assert.Single(guestView.Cells).Text);
        await Presence(host);
        await Edit(guest, new("host", id, hostId));
        Assert.Equal(hostId, (await Presence(host)).Current!.HostId);
        await Edit(host, new("kick", id, guestId));
        Assert.Null((await Presence(guest)).Current);
    }
    [Fact]
    public async Task Sessions_enforce_membership_capacity_and_share_notes_and_rolls_only_with_the_intended_session()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        await Login(host, "65511");
        using var guest = factory.CreateClient();
        var guestId = (await Login(guest, "65512")).Character.Id;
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
        async Task Reject(HttpClient client, PlaySessionEdit edit, HttpStatusCode expected, string? errorCode = null)
        {
            using var request = Request(HttpMethod.Post, path + "/commands", edit);
            using var response = await client.SendAsync(request, ct);
            Assert.Equal(expected, response.StatusCode);
            if (errorCode != null)
                Assert.Contains(errorCode, await response.Content.ReadAsStringAsync(ct));
        }

        var shared = await Edit(host, new("start", Title: "Shared table"));
        var second = await Edit(host, new("start", Title: "Second table"));
        await Edit(host, new("select", shared));
        await Edit(host, new("invite", shared, guestId));
        await Edit(host, new("invite", second, guestId));

        Guid own = default;
        for (var i = 0; i < PlaySessionEdit.ActiveSessionLimit - 1; i++)
            own = await Edit(guest, new("start", Title: $"Guest table {i}"));
        Assert.Equal(2, (await Presence(guest)).Invites.Length);
        await Edit(guest, new("accept", shared));
        var active = await Presence(guest);
        Assert.Equal(shared, active.Current!.Id);
        Assert.Equal(PlaySessionEdit.ActiveSessionLimit, active.Sessions!.Length);
        Assert.Equal(shared, Assert.Single(active.Sessions!, room => !room.Hosted).Id);

        await Reject(guest, new("start", Title: "Over the limit"), HttpStatusCode.Conflict, "session_limit_reached");
        await Reject(guest, new("accept", second), HttpStatusCode.Conflict, "session_limit_reached");
        var third = await Edit(host, new("start", Title: "Third table"));
        await Reject(host, new("invite", third, guestId), HttpStatusCode.Conflict, "session_limit_reached");

        await Reject(guest, new("notes", shared, Notes: "Unauthorized", NotesVersion: 1), HttpStatusCode.Forbidden);
        await Edit(host, new("notes", shared, Notes: "Meet at the north gate.", NotesVersion: 1));
        await Reject(host, new("notes", shared, Notes: "Stale draft", NotesVersion: 1), HttpStatusCode.Conflict, "session_notes_changed");
        Assert.Equal("Meet at the north gate.", (await Presence(guest)).Current!.Notes);
        await Command<CombatRoll>(guest, HttpMethod.Post, root + "/combat/checks", new CombatCheck("DEX"));
        await Edit(guest, new("select", own));
        await Command<CombatRoll>(guest, HttpMethod.Post, root + "/combat/checks", new CombatCheck("STR"));
        Assert.Equal("STR check", Assert.Single((await Presence(guest)).Current!.Rolls).Action);
        await Edit(host, new("select", shared));
        Assert.Equal("DEX check", Assert.Single((await Presence(host)).Current!.Rolls).Action);

        await Edit(guest, new("leave", own));
        await Edit(guest, new("accept", second));
        Assert.Equal(second, (await Presence(guest)).Current!.Id);
    }

    [Fact]
    public async Task Session_enemy_actions_use_armor_class_and_host_notes_stay_with_their_author()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        var hostId = (await Login(host, "65521")).Character.Id;
        using var guest = factory.CreateClient();
        var guestId = (await Login(guest, "65522")).Character.Id;
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var endpoint = root + "/play-session/commands";
        var spell = new CombatSkill(Guid.NewGuid(), "Magic bolt", "", "spell", "magic", "selected", "attack", "INT", 12, [new("damage", 1, 1)]);
        var library = await Command<SkillLibrary>(host, HttpMethod.Put, root + "/combat/skills", new SkillLibrary(1, [spell]));
        var mage = new SeasonClass(Guid.NewGuid(), "Mage", "", [], [spell.Id]);
        var classes = await Command<ClassSelection>(host, HttpMethod.Put, root + "/classes/policy", new ClassPolicyEdit(1, new(1, 0, [mage])));
        await Command<ClassSelection>(guest, HttpMethod.Put, root + "/classes/selection", new ClassSelectionEdit(classes.PolicyVersion, 1, [mage.Id], 0));
        Task<Guid> Edit(HttpClient client, PlaySessionEdit edit) => Command<Guid>(client, HttpMethod.Post, endpoint, edit);
        async Task<PlaySessionView> View(HttpClient client)
        {
            using var response = await client.PostAsync(root + "/play-session/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }
        async Task Reject(HttpClient client, string path, object body, HttpStatusCode expected)
        {
            using var request = Request(HttpMethod.Post, path, body);
            using var response = await client.SendAsync(request, ct);
            Assert.Equal(expected, response.StatusCode);
        }

        var room = await Edit(host, new("start", Title: "Encounter"));
        await Edit(host, new("invite", room, guestId));
        await Edit(guest, new("accept", room));
        await Edit(host, new("notes", room, Notes: "The party enters.", NotesVersion: 1));
        await Edit(host, new("host_notes", room, Notes: "Secret passage", NotesVersion: 1));
        await Edit(guest, new("host_notes", room, Notes: "My notes", NotesVersion: 1));
        Assert.Equal(new PlaySessionNotes("My notes", 2), (await View(guest)).PrivateHostNotes);
        Assert.Equal("The party enters.", (await View(guest)).Notes);

        await Edit(host, new("place_figurine", room, Figurine: new(Index: 1, Label: "E1", Enemy: true)));
        await Edit(host, new("place_figurine", room, Figurine: new(Index: 2, Label: "E2", Enemy: true)));
        var view = await View(host);
        var attacker = Assert.Single(view.Figurines!, figure => figure.Label == "E1");
        var target = Assert.Single(view.Figurines!, figure => figure.Label == "E2");
        var stats = new PlaySessionEdit("enemy_stats", room, Figurine: new(Id: target.Id, Version: target.Version, Stats: new("Sentinel", 10, 10, 5, 30)));
        await Reject(guest, endpoint, stats, HttpStatusCode.Forbidden);
        await Edit(host, stats);
        await Reject(host, endpoint, stats, HttpStatusCode.Conflict);
        var miss = new PlaySessionEdit("enemy_attack", room, EnemyAttack: new(attacker.Id, new(1, 1, 28), new(1, 1, 2), EnemyId: target.Id));
        await Reject(guest, endpoint, miss, HttpStatusCode.Forbidden);
        await Edit(host, miss);
        view = await View(guest);
        Assert.Equal(10, Assert.Single(view.Figurines!, figure => figure.Id == target.Id).Enemy!.HitPoints);
        Assert.Contains("miss", Assert.Single(view.Rolls).Detail);
        await Edit(host, miss with { EnemyAttack = miss.EnemyAttack! with { ToHit = new(1, 1, 29) } });
        view = await View(guest);
        Assert.Equal(new PlaySessionEnemyStats("Sentinel", 7, 10, 5, 30), Assert.Single(view.Figurines!, figure => figure.Id == target.Id).Enemy);
        Assert.Contains(view.Rolls, roll => roll.Roll?.Total == 30 && roll.Detail.Contains("3 damage", StringComparison.Ordinal));

        var characterAttack = new CombatAttack(Guid.Empty, SessionId: room, EnemyId: target.Id);
        var result = await Command<CombatHit>(guest, HttpMethod.Post, root + "/combat/attacks", characterAttack);
        Assert.Equal(30, result.ArmorClass);
        Assert.Equal(CombatRules.Hits(result.Roll.Die, result.Roll.Total, 30), result.Hit);
        Assert.Equal(7 - result.Damage, Assert.Single((await View(host)).Figurines!, figure => figure.Id == target.Id).Enemy!.HitPoints);
        await Reject(guest, root + "/combat/attacks", characterAttack with { SessionId = Guid.NewGuid() }, HttpStatusCode.Forbidden);

        Assert.Equal(spell.Id, Assert.Single((await View(guest)).Skills!).Id);
        Assert.Empty((await View(host)).Skills!);
        var cast = await Command<SkillResult>(guest, HttpMethod.Post, root + "/combat/skill-uses",
            new SkillUse(spell.Id, library.Version, null, SessionId: room, EnemyId: target.Id));
        Assert.Equal(30, cast.Difficulty);
        Assert.Equal(CombatRules.Hits(cast.Roll!.Die, cast.Roll.Total, 30), cast.Applied);
        Assert.Equal(7 - result.Damage - cast.Amount, Assert.Single((await View(host)).Figurines!, figure => figure.Id == target.Id).Enemy!.HitPoints);

        await Edit(host, new("host", room, guestId));
        Assert.Equal(new PlaySessionNotes("Secret passage", 2), (await View(host)).PrivateHostNotes);
        Assert.Equal(new PlaySessionNotes("My notes", 2), (await View(guest)).PrivateHostNotes);
        await Edit(guest, new("host", room, hostId));
        Assert.Equal(new PlaySessionNotes("Secret passage", 2), (await View(host)).PrivateHostNotes);
    }

    [Fact]
    public async Task Session_code_brush_map_restore_and_close_are_host_controlled()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        await Login(host, "65531");
        using var guest = factory.CreateClient();
        await Login(guest, "65532");
        var season = await Create(host);
        var root = $"/api/v2/seasons/{season.Id}";
        var endpoint = root + "/play-session/commands";
        Task<Guid> Edit(HttpClient client, PlaySessionEdit edit) => Command<Guid>(client, HttpMethod.Post, endpoint, edit);
        async Task<PlaySessionView> View(HttpClient client)
        {
            using var response = await client.PostAsync(root + "/play-session/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }
        async Task Reject(HttpClient client, string path, object body, HttpStatusCode expected)
        {
            using var request = Request(HttpMethod.Post, path, body);
            using var response = await client.SendAsync(request, ct);
            Assert.Equal(expected, response.StatusCode);
        }

        var tiles = TerrainLibrary.Default;
        var palette = await Command<TerrainLibrary>(host, HttpMethod.Put, root + "/combat/terrain",
            tiles with { Tiles = [.. tiles.Tiles, new("Gate", "Door", "442200", "Locked")] });
        var room = await Edit(host, new("start", Title: "Ruins"));
        await Edit(host, new("code", room));
        var view = await View(host);
        var code = Assert.IsType<string>(view.InviteCode);
        Assert.Equal(6, code.Length);
        await Edit(guest, new("join_code", Title: code.ToLowerInvariant()));
        Assert.Null((await View(guest)).InviteCode);
        await Reject(guest, endpoint, new PlaySessionEdit("close", room), HttpStatusCode.Forbidden);
        await Edit(host, new("paint", room, BoardVersion: view.BoardVersion, Paint: [new(0, 8, ""), new(1, 2, "")]));
        view = await View(host);
        Assert.Equal(2, view.Cells.Length);
        var map = new BoardTemplate(view.Layout, view.Cells, Enumerable.Repeat("", 8).ToArray(), palette.Tiles,
            [new(4, "E1", new("Guard", 2, 12), null)], "Find the gate");
        await Edit(host, new("template", room, BoardVersion: view.BoardVersion, NotesVersion: view.NotesVersion, Template: map));
        view = await View(guest);
        Assert.Equal("Find the gate", view.Notes);
        Assert.Equal(12, Assert.Single(view.Figurines!).Enemy!.HitPoints);
        Assert.Equal("Gate", view.Palette![8].Name);
        await Edit(host, new("close", room));
        await Reject(guest, endpoint, new PlaySessionEdit("join_code", Title: code), HttpStatusCode.NotFound);
        await Reject(host, endpoint, new PlaySessionEdit("select", room), HttpStatusCode.NotFound);
    }

    [Fact]
    [Trait(PostgresDatabaseTemplate.EmptySchemaTrait, "true")]
    public async Task Rectangular_board_migration_preserves_the_row_count_and_cells_of_an_existing_square_board()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        await Login(host, "65521");
        var season = await Create(host);
        var path = $"/api/v2/seasons/{season.Id}/play-session/commands";
        var room = await Command<Guid>(host, HttpMethod.Post, path, new PlaySessionEdit("start", Title: "Old square board"));
        await Command<Guid>(host, HttpMethod.Post, path, new PlaySessionEdit("layout", room, BoardVersion: 1, Layout: new(12, 40)));
        await Command<Guid>(host, HttpMethod.Post, path, new PlaySessionEdit("cell", room, Cell: new(143, 4, "Corner"), BoardVersion: 2));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AmorDbContext>();
        await db.GetService<IMigrator>().MigrateAsync("20261219130228_SessionHostNotes", ct);
        await db.Database.MigrateAsync(ct);
        var restored = await db.PlaySessions.AsNoTracking().SingleAsync(ct);
        Assert.Equal((12, 12, 40), (restored.GridSize, restored.GridRows, restored.CellSize));
        Assert.Equal(new PlaySessionCell(143, 4, "Corner"), Assert.Single(System.Text.Json.JsonSerializer.Deserialize<PlaySessionCell[]>(restored.Board)!));
        await Command<Guid>(host, HttpMethod.Post, path, new PlaySessionEdit("layout", room, BoardVersion: restored.BoardVersion, Layout: new(12, 40, 13)));
        var rejected = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.GetService<IMigrator>().MigrateAsync("20261219130228_SessionHostNotes", ct));
        Assert.Contains("restore a matching backup", rejected.MessageText);
    }

    [Fact]
    public async Task Figurines_have_distinct_ownership_enforce_square_occupancy_and_preserve_terrain()
    {
        var ct = TestContext.Current.CancellationToken;
        using var factory = Factory();
        await Migrate(factory);
        using var host = factory.CreateClient();
        var hostId = (await Login(host, "65521")).Character.Id;
        using var guest = factory.CreateClient();
        var guestId = (await Login(guest, "65522")).Character.Id;
        var season = await Create(host);
        var path = $"/api/v2/seasons/{season.Id}/play-session";
        Task<Guid> Edit(HttpClient client, PlaySessionEdit edit) => Command<Guid>(client, HttpMethod.Post, path + "/commands", edit);
        async Task<PlaySessionView> View(HttpClient client)
        {
            using var response = await client.PostAsync(path + "/presence", null, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PlaySessionState>(ct))!.Current!;
        }

        async Task Reject(HttpClient client, PlaySessionEdit edit, HttpStatusCode expected)
        {
            using var request = Request(HttpMethod.Post, path + "/commands", edit);
            using var response = await client.SendAsync(request, ct);
            Assert.Equal(expected, response.StatusCode);
        }
        var room = await Edit(host, new("start", Title: "Figurines"));
        await Edit(host, new("invite", room, guestId));
        await Edit(guest, new("accept", room));
        await Edit(host, new("cell", room, Cell: new(3, 5, "Gate"), BoardVersion: 1));
        await Edit(host, new("place_figurine", room, Figurine: new(Index: 0, Label: "Lead")));
        await Edit(guest, new("place_figurine", room, Figurine: new(Index: 1, Label: "Scout")));
        await Reject(guest, new("place_figurine", room, Figurine: new(Index: 2, Enemy: true)), HttpStatusCode.Forbidden);
        await Edit(host, new("place_figurine", room, Figurine: new(Index: 2, Enemy: true)));
        var board = await View(guest);
        var lead = Assert.Single(board.Figurines!, item => item.OwnerId == hostId);
        var scout = Assert.Single(board.Figurines!, item => item.OwnerId == guestId);
        var enemy = Assert.Single(board.Figurines!, item => item.OwnerId == null);
        Assert.Equal("E1", enemy.Label);

        PlaySessionEdit Move(PlaySessionFigurine piece, int square) =>
            new("move_figurine", room, Figurine: new(piece.Id, square, Version: piece.Version));
        await Reject(guest, Move(lead, 4), HttpStatusCode.Forbidden);
        await Reject(guest, Move(enemy, 4), HttpStatusCode.Forbidden);
        await Reject(guest, Move(scout, 0), HttpStatusCode.Conflict);
        await Edit(guest, Move(scout, 3));
        await Reject(host, Move(scout, 4), HttpStatusCode.Conflict);

        board = await View(host);
        scout = Assert.Single(board.Figurines!, item => item.OwnerId == guestId);
        Assert.Equal(3, scout.Index);
        Assert.Equal("Gate", Assert.Single(board.Cells).Text);
        Assert.Equal(2, board.BoardVersion);
        await Edit(host, Move(scout, 4));
        await Edit(guest, new("label_figurine", room, Figurine: new(scout.Id, Label: "Wing", Version: scout.Version + 1)));
        Assert.Equal("Wing", Assert.Single((await View(host)).Figurines!, item => item.OwnerId == guestId).Label);
        board = await View(host);
        Assert.Equal((8, 8, 40), (board.Layout.Columns, board.Layout.RowCount, board.CellSize));
        await Edit(host, new("cell", room, Cell: new(46, 4, "Forest"), BoardVersion: board.BoardVersion));
        board = await View(host);
        var resize = new PlaySessionEdit("layout", room, BoardVersion: board.BoardVersion, Layout: new(12, 52, 6));
        await Reject(guest, resize, HttpStatusCode.Forbidden);
        await Edit(host, resize);
        var expanded = await View(guest);
        Assert.Equal((12, 6, 52), (expanded.Layout.Columns, expanded.Layout.RowCount, expanded.CellSize));
        Assert.Contains(expanded.Cells, cell => cell.Index == 66 && cell.Text == "Forest");
        lead = Assert.Single(expanded.Figurines!, pawn => pawn.OwnerId == hostId);
        await Reject(host, Move(lead, 71) with { BoardVersion = board.BoardVersion }, HttpStatusCode.Conflict);
        await Reject(host, Move(lead, 72) with { BoardVersion = expanded.BoardVersion }, HttpStatusCode.UnprocessableEntity);
        await Reject(host, new("cell", room, Cell: new(72, 4, "Outside"), BoardVersion: expanded.BoardVersion), HttpStatusCode.UnprocessableEntity);
        await Edit(host, Move(lead, 71) with { BoardVersion = expanded.BoardVersion });
        var shrink = new PlaySessionEdit("layout", room, BoardVersion: expanded.BoardVersion, Layout: new(8, 36));
        await Reject(host, shrink, HttpStatusCode.Conflict);
        var current = await View(host);
        lead = Assert.Single(current.Figurines!, pawn => pawn.OwnerId == hostId);
        Assert.Equal(71, lead.Index);
        await Edit(host, Move(lead, 14) with { BoardVersion = current.BoardVersion });
        await Edit(host, shrink);
        var restored = await View(guest);
        Assert.Equal((8, 8, 36), (restored.Layout.Columns, restored.Layout.RowCount, restored.CellSize));
        Assert.Contains(restored.Cells, cell => cell.Index == 46 && cell.Text == "Forest");
        Assert.Contains(restored.Figurines!, pawn => pawn.OwnerId == hostId && pawn.Index == 10);

        await Edit(host, new("layout", room, BoardVersion: restored.BoardVersion, Layout: new(8, 36, 12)));
        var taller = await View(host);
        await Edit(host, new("cell", room, Cell: new(95, 4, "Last row"), BoardVersion: taller.BoardVersion));
        taller = await View(host);
        await Reject(host, shrink with { BoardVersion = taller.BoardVersion }, HttpStatusCode.Conflict);
        Assert.Contains(taller.Cells, cell => cell.Index == 95);

        await Edit(host, new("kick", room, guestId));
        Assert.DoesNotContain((await View(host)).Figurines!, item => item.OwnerId == guestId);
    }

}
