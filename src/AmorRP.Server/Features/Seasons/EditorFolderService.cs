using System.Globalization;
using System.Text.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Catalog;
using AmorRP.Server.Features.Combat;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Seasons;

public sealed class EditorFolderService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, CommandStore commands)
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v2/seasons/{seasonId}/editor-folders/{list}", (HttpContext h, Guid seasonId, string list, EditorFolderService service, CancellationToken ct) =>
            service.ReadAsync(h, seasonId, list, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/editor-folders/{list}", (HttpContext h, Guid seasonId, string list, EditorFolderEdit body, EditorFolderService service, CancellationToken ct) =>
            service.EditAsync(h, seasonId, list, body, ct));
    }

    private static string? RecipePermission(string list) => list switch
    {
        "alchemy" => "items.potion.define",
        "cooking" => "items.cooking.define",
        "blacksmithing" => CraftingTypes.BlacksmithRecipePermission,
        _ => null
    };

    private static bool MayOrganize(CommunityRow season, MembershipRow member, string list) =>
        season.OwnerCharacterId == member.CharacterId ||
        SeasonCapabilities.MayOrganize(list, key => SeasonAccess.HasAction(season, member, key));

    private static bool ValidList(string list) => RecipePermission(list) != null || list is "shop" or "creator" or "effects" or "classes" or "terrain" or "enemies" or "abilities" or "tomes" or "other";

    private static Dictionary<string, EditorFolders> Lists(CommunityRow season) => season.EditorFoldersJson == null
        ? new(StringComparer.Ordinal)
        : JsonSerializer.Deserialize<Dictionary<string, EditorFolders>>(season.EditorFoldersJson)!;

    internal static void FileTerrain(CommunityRow season, int index, Guid folder)
    {
        var lists = Lists(season);
        var current = ReadList(lists, "terrain");
        RequireFolder(current.Folders.FirstOrDefault(f => f.Id == folder));
        current.Placements[AmorRP.Contracts.Roleplay.TerrainTile.FolderKey(index)] = folder;
        lists["terrain"] = current with { Version = current.Version + 1 };
        season.EditorFoldersJson = JsonSerializer.Serialize(lists);
    }

    private static EditorFolders ReadList(Dictionary<string, EditorFolders> lists, string list) =>
        lists.TryGetValue(list, out var folders) ? folders : list == "shop" ? EditorFolders.ShopDefaults() : list == "creator" ? EditorFolders.Combine(lists) : new(0, [], []);

    private async Task<IResult> ReadAsync(HttpContext h, Guid seasonId, string list, CancellationToken ct)
    {
        ApiFault.Require(ValidList(list), 404, "unknown_editor_list", "Choose an editor list.");
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, member) = await seasons.RequireAsync(seasonId, actor, ct);
        if (list == "creator")
        {
            ApiFault.Require(season.OwnerCharacterId == actor || SeasonCapabilities.Editors.Concat(
                ["other.edit", "tomes.edit", "items.potion.define", "items.cooking.define", CraftingTypes.BlacksmithRecipePermission])
                .Any(key => SeasonAccess.HasAction(season, member, key)), 403, "capability_required", "Missing creator access.");
            return Results.Json(ReadList(Lists(season), list));
        }
        if (RecipePermission(list) is { } capability)
            ApiFault.Require(SeasonAccess.HasAction(season, member, capability)
                || SeasonAccess.HasAction(season, member, CraftingTypes.CraftPermission(RecipeTypes(list)[0])),
                403, "capability_required", "This list requires crafting or recipe creation access.");
        else if (list is not ("tomes" or "enemies" or "classes"))
            ApiFault.Require(MayOrganize(season, member, list) || list == "other" && SeasonAccess.HasAction(season, member, "other.edit") || list == "abilities" &&
                (SeasonAccess.HasAction(season, member, "skills.edit") || SeasonAccess.HasAction(season, member, "spells.edit")),
                403, "capability_required", "Missing library access.");
        var folders = ReadList(Lists(season), list);
        if (list == "classes" && !MayOrganize(season, member, list))
        {
            var groups = (await GroupRecipes.Memberships(db, seasonId, actor).ToArrayAsync(ct)).ToHashSet();
            var allowed = SeasonClassService.Classes(season).Where(c => SeasonClassService.CanSelect(c, member, groups))
                .Select(c => c.Id).ToHashSet();
            folders = folders with { Placements = folders.Placements.Where(pair => allowed.Contains(pair.Key)).ToDictionary() };
        }
        else if (list is not ("terrain" or "enemies" or "abilities" or "classes" or "effects" or "other") && actor != season.OwnerCharacterId && folders.Placements.Count > 0)
        {
            var assigned = folders.Placements.Keys.ToArray();
            var groups = GroupRecipes.Memberships(db, seasonId, actor);
            var visible = (await db.Definitions.Where(row => row.CommunityId == seasonId && assigned.Contains(row.Id)
                && (!row.Private || member.LearnedRecipeIds.Contains(row.Id))
                && (row.GroupId == null || groups.Contains(row.GroupId.Value))).Select(row => row.Id).ToArrayAsync(ct)).ToHashSet();
            folders = folders with { Placements = folders.Placements.Where(pair => visible.Contains(pair.Key)).ToDictionary() };
        }
        return Results.Json(folders);
    }

    private async Task<IResult> EditAsync(HttpContext h, Guid seasonId, string list, EditorFolderEdit body, CancellationToken ct)
    {
        ApiFault.Require(ValidList(list), 404, "unknown_editor_list", "Choose an editor list.");
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + seasonId], ct);
        var (season, member) = await seasons.RequireAsync(seasonId, actor, ct);
        ApiFault.Require(MayOrganize(season, member, list), 403, "capability_required", "Missing folder permission.");
        var replay = await commands.ReplayAsync(h, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        var lists = Lists(season);
        var current = ReadList(lists, list);
        ApiFault.Require(body.Version == current.Version, 409, "editor_folders_changed", "Reload the shared folders before editing.");

        var folder = current.Folders.FirstOrDefault(row => row.Id == body.FolderId);
        if (body.Action is "create" or "rename")
        {
            ApiFault.Require(PlainText.Error(body.Name, EditorFolders.MaximumName) == null, 422, "invalid_folder_name", "Enter a folder name.");
            var name = body.Name!.Trim();
            if (body.Action == "create")
            {
                ApiFault.Require(folder == null && body.FolderId is { } id && id != Guid.Empty && current.Folders.Length < (list == "creator" ? EditorFolders.CreatorLimit : EditorFolders.MaximumFolders),
                    422, "invalid_editor_folder", "A new folder needs an unused ID and space in the list.");
                RequireParent(current, body.FolderId!.Value, body.ParentId);
                RequireUniqueName(current, body.FolderId.Value, body.ParentId, name);
                current = current with { Folders = [.. current.Folders, new(body.FolderId.Value, name, body.ParentId)] };
            }
            else
            {
                RequireFolder(folder);
                RequireUniqueName(current, folder!.Id, folder.ParentId, name);
                current = current with { Folders = current.Folders.Select(row => row.Id == folder!.Id ? row with { Name = name } : row).ToArray() };
            }
        }
        else if (body.Action == "delete")
        {
            RequireFolder(folder);
            current = RemoveFolder(current, folder!);
        }
        else if (body.Action == "move-folder")
        {
            RequireFolder(folder);
            RequireParent(current, folder!.Id, body.ParentId);
            RequireUniqueName(current, folder.Id, body.ParentId, folder.Name);
            current = current with { Folders = current.Folders.Select(row => row.Id == folder.Id ? row with { ParentId = body.ParentId } : row).ToArray() };
        }
        else if (body.Action == "move")
        {
            if (body.FolderId.HasValue) RequireFolder(folder);
            ApiFault.Require(body.ItemId.HasValue && await ContainsItemAsync(season, list, body.ItemId.Value, ct),
                422, "unknown_editor_item", "Choose a saved item from this list.");
            var item = body.ItemId!.Value;
            if (folder == null) current.Placements.Remove(item);
            else current.Placements[item] = folder.Id;
        }
        else throw new ApiFault(422, "invalid_folder_action", "Choose a supported folder action.");

        lists[list] = current with { Version = current.Version + 1 };
        season.EditorFoldersJson = JsonSerializer.Serialize(lists);
        var op = commands.New(h, scope, body, actor, seasonId, "editor_folders.edit");
        op.Summary = "Updated shared editor folders.";
        var response = await commands.SaveAsync(h, op, new CommandResult<EditorFolders>(op.Id, lists[list]), ct);
        await tx.CommitAsync(ct);
        return response;
    }

    private static void RequireFolder(EditorFolder? folder) =>
        ApiFault.Require(folder != null, 422, "unknown_editor_folder", "Choose a saved folder from this list.");

    private static void RequireParent(EditorFolders data, Guid folder, Guid? parent) =>
        ApiFault.Require(data.CanNest(folder, parent), 422, "invalid_folder_parent", "Choose a folder outside this branch.");

    private static void RequireUniqueName(EditorFolders data, Guid folder, Guid? parent, string name) =>
        ApiFault.Require(!data.Folders.Any(row => row.Id != folder && row.ParentId == parent
            && string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase)),
            409, "duplicate_folder_name", "That folder name is already used here.");

    private static EditorFolders RemoveFolder(EditorFolders data, EditorFolder removed)
    {
        var folders = data.Folders.Where(row => row.Id != removed.Id && row.ParentId != removed.Id).ToList();
        var names = folders.Where(row => row.ParentId == removed.ParentId).Select(row => row.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var child in data.Folders.Where(row => row.ParentId == removed.Id))
        {
            var name = child.Name;
            for (var number = 2; !names.Add(name); number++)
            {
                var suffix = $" ({number})";
                var text = new StringInfo(child.Name);
                name = text.SubstringByTextElements(0, Math.Min(text.LengthInTextElements, EditorFolders.MaximumName - suffix.Length)) + suffix;
            }
            folders.Add(child with { Name = name, ParentId = removed.ParentId });
        }
        var placements = data.Placements.Where(pair => pair.Value != removed.Id).ToDictionary();
        if (removed.ParentId is { } parent)
            foreach (var pair in data.Placements.Where(pair => pair.Value == removed.Id))
                placements.Add(pair.Key, parent);
        return data with { Folders = folders.ToArray(), Placements = placements };
    }

    private async Task<bool> ContainsItemAsync(CommunityRow season, string list, Guid id, CancellationToken ct)
    {
        if (list == "shop")
            return id == EditorFolders.ResetPotionKey || await db.ShopProducts.AnyAsync(
                x => x.CommunityId == season.Id && x.Id == id && !x.Deleted, ct);
        if (list == "creator")
        {
            foreach (var source in new[] { "classes", "terrain", "enemies", "abilities", "effects", "alchemy", "blacksmithing", "cooking", "tomes", "other" })
            {
                IEnumerable<Guid> ids;
                if (source == "classes") ids = SeasonClassService.Classes(season).Select(x => x.Id);
                else if (source == "terrain") ids = Enumerable.Range(1, PlaySessionService.Terrain(season).Tiles.Length - 1)
                    .Select(AmorRP.Contracts.Roleplay.TerrainTile.FolderKey);
                else if (source == "enemies") ids = CombatService.Enemies(season).Entries.Select(x => x.Id);
                else if (source == "abilities") ids = CombatService.Library(season).Skills.Select(x => x.Id);
                else if (source == "effects") ids = await db.StatusEffectRevisions.Where(x => x.CommunityId == season.Id)
                    .Select(x => x.Id).Distinct().ToArrayAsync(ct);
                else
                {
                    var allowedTypes = RecipeTypes(source);
                    ids = await db.Definitions.Where(x => x.CommunityId == season.Id && allowedTypes.Contains(x.TypeId))
                        .Select(x => x.Id).ToArrayAsync(ct);
                }
                if (ids.Any(key => EditorFolders.CreatorKey(source, key) == id)) return true;
            }
            return false;
        }
        if (list == "classes") return SeasonClassService.Classes(season).Any(row => row.Id == id);
        if (list == "terrain") return Enumerable.Range(1, PlaySessionService.Terrain(season).Tiles.Length - 1)
            .Any(i => AmorRP.Contracts.Roleplay.TerrainTile.FolderKey(i) == id);
        if (list == "enemies") return CombatService.Enemies(season).Entries.Any(e => e.Id == id);
        if (list == "abilities") return CombatService.Library(season).Skills.Any(row => row.Id == id);
        if (list == "effects") return await db.StatusEffectRevisions.AnyAsync(row => row.CommunityId == season.Id && row.Id == id, ct);
        var types = RecipeTypes(list);
        return await db.Definitions.AnyAsync(row => row.CommunityId == season.Id && row.Id == id && types.Contains(row.TypeId), ct);
    }

    private static string[] RecipeTypes(string list) => list switch
    {
        "alchemy" => CraftingTypes.Alchemy,
        "cooking" => CraftingTypes.Cooking,
        "blacksmithing" => CraftingTypes.Blacksmithing,
        "tomes" => [CraftingTypes.Tome],
        _ => CraftingTypes.RewardItems
    };
}
