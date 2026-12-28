using System.Text.Json;
using AmorRP.Contracts.Roleplay;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Features.Roleplay;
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
}
