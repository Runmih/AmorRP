using AmorRP.Contracts.Seasons;

namespace AmorRP.Server.Features.Seasons;

public static class SeasonEndpoints
{
    public static void MapSeasonEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v2/seasons/{seasonId}/classes/{classId}/image", (HttpContext h, Guid seasonId, Guid classId, Guid asset, SeasonClassService s, CancellationToken ct) => s.ArtworkAsync(h, seasonId, classId, asset, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/classes/{classId}/image", (HttpContext h, Guid seasonId, Guid classId, SeasonClassService s, CancellationToken ct) => s.ChangeArtworkAsync(h, seasonId, classId, true, ct));
        app.MapDelete("/api/v2/seasons/{seasonId}/classes/{classId}/image", (HttpContext h, Guid seasonId, Guid classId, SeasonClassService s, CancellationToken ct) => s.ChangeArtworkAsync(h, seasonId, classId, false, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/classes", (HttpContext h, Guid seasonId, SeasonClassService s, CancellationToken ct) => s.ReadAsync(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/classes/policy", (HttpContext h, Guid seasonId, ClassPolicyEdit b, SeasonClassService s, CancellationToken ct) => s.PolicyAsync(h, seasonId, b, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/classes/selection", (HttpContext h, Guid seasonId, ClassSelectionEdit b, SeasonClassService s, CancellationToken ct) => s.SelectAsync(h, seasonId, b, ct));
        app.MapGet("/api/v2/seasons/context", (HttpContext h, SeasonService s, CancellationToken ct) => s.ContextAsync(h, ct));
        app.MapGet("/api/v2/seasons/creation-permissions", (HttpContext h, SeasonService s, CancellationToken ct) => s.CreationPermissionsAsync(h, ct));
        app.MapPut("/api/v2/seasons/creation-permissions/{characterId}", (HttpContext h, Guid characterId, SeasonCreationPermissionEdit b, SeasonService s, CancellationToken ct) => s.CreationPermissionAsync(h, characterId, b, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/activation", (HttpContext h, Guid seasonId, SeasonTransition b, SeasonService s, CancellationToken ct) => s.TransitionAsync(h, seasonId, b, true, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/archive", (HttpContext h, Guid seasonId, SeasonTransition b, SeasonService s, CancellationToken ct) => s.TransitionAsync(h, seasonId, b, false, ct));
    }
}
