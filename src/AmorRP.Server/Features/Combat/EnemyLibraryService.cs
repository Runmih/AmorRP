using System.Text.Json;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Core.Combat;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;

namespace AmorRP.Server.Features.Combat;

public sealed partial class CombatService
{
    private async Task<IResult> ReadTerrain(HttpContext h, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, editor) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Action(season, editor, "terrain.edit");
        return Results.Json(PlaySessionService.Terrain(season));
    }

    private Task<IResult> SaveTerrain(HttpContext h, Guid id, TerrainLibrary body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.terrain", async (season, member, op) =>
        {
            SeasonAccess.Action(season, member, "terrain.edit");
            var current = PlaySessionService.Terrain(season);
            ApiFault.Require(body.Version == current.Version && body.Tiles != null && body.Tiles.Length >= current.Tiles.Length,
                409, "terrain_changed", "Reload the current palette.");
            PlaySessionService.ValidateTiles(body.Tiles!);
            await ValidateTerrain(season.Id, body.Tiles!, ct);
            if (body.NewFolder is { } folder && body.Tiles!.Length == current.Tiles.Length + 1)
                EditorFolderService.FileTerrain(season, current.Tiles.Length, folder);
            var saved = body with { Version = current.Version + 1, NewFolder = null };
            season.TerrainLibraryJson = JsonSerializer.Serialize(saved);
            op.Summary = "Saved terrain library.";
            return saved;
        }, ct);

    internal static EnemyLibrary Enemies(CommunityRow season) => season.EnemyLibraryJson == null
        ? new(0, []) : JsonSerializer.Deserialize<EnemyLibrary>(season.EnemyLibraryJson)!;

    private async Task<IResult> ReadEnemies(HttpContext h, Guid seasonId, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, editor) = await seasons.RequireAsync(seasonId, actor, ct);
        var library = Enemies(season);
        return Results.Json(SeasonAccess.HasAction(season, editor, "enemies.edit") ? library :
            library with { Entries = library.Entries.Where(e => e.Enabled).ToArray() });
    }

    private Task<IResult> SaveEnemies(HttpContext h, Guid seasonId, EnemyLibrary body, CancellationToken ct) =>
        CommandAsync(h, seasonId, body, "combat.enemies", (season, member, op) =>
        {
            SeasonAccess.Action(season, member, "enemies.edit");
            ApiFault.Require(Enemies(season).Version == body.Version, 409, "library_changed", "Reload enemy designs before editing.");
            var available = Library(season).Skills.Where(s => !s.AlwaysActive).Select(s => s.Id).ToHashSet();
            ApiFault.Require(body.Entries is { Length: <= 256 } entries && entries.All(e =>
                e is { Enabled: _, Stats: { } stats, Hit.IsValid: true, Damage.IsValid: true } && e.Id != Guid.Empty &&
                PlainText.Error(stats.Name, PlaySessionEdit.MaximumEnemyName) == null &&
                stats.MaxHitPoints is >= 1 and <= PlaySessionEdit.MaximumEnemyHitPoints && stats.HitPoints == stats.MaxHitPoints &&
                stats.ArmorClass is >= 0 and <= PlaySessionEdit.MaximumEnemyArmorClass &&
                stats.Movement is >= 0 and <= PlaySessionEdit.MaximumEnemyMovement && AttackPattern.Valid(e.Pattern)
                && CombatRules.WeaponTypes.Contains(e.WeaponType)
                && (e.SkillIds == null || e.SkillIds.All(available.Contains) && e.SkillIds.Distinct().Count() == e.SkillIds.Length))
                && entries.DistinctBy(e => e.Id).Count() == entries.Length,
                422, "invalid_enemy", "Check enemy names, stats, dice and assigned abilities.");
            var saved = body with { Version = body.Version + 1 };
            season.EnemyLibraryJson = JsonSerializer.Serialize(saved);
            op.Summary = "Updated the enemy library.";
            return Task.FromResult(saved);
        }, ct);

    private async Task<IResult> Inspect(HttpContext h, Guid seasonId, Guid characterId, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, editor) = await seasons.RequireAsync(seasonId, actor, ct);
        var target = await seasons.TargetAsync(seasonId, characterId, true, ct);
        var sheet = await SheetAsync(seasonId, characterId, false, ct);
        var gear = new List<string>();
        foreach (var (id, type, label) in new[] { (sheet.WeaponId, "weapon", "Weapon"), (sheet.ArmorId, "armor", "Armor"), (sheet.OffHandId, "shield", "Off-hand") })
            if (await GearAsync(sheet, id, type, ct) is { } item) gear.Add($"{label} · {item.Name}");
        return Results.Json(new Inspection(SeasonClassService.Selected(season, target).Select(c => c.Name).ToArray(), gear.ToArray()));
    }
}
