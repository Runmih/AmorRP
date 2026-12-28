using AmorRP.Contracts.Seasons;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Seasons;

public sealed partial class SeasonResourceService
{
    public async Task<IResult> AvailabilityAsync(HttpContext http, Guid id, RpAvailability? input, PlayerPresence presence, CancellationToken ct)
    {
        var login = await sessions.GetAsync(http, ct);
        var (season, _) = await access.RequireAsync(id, login.CharacterId, ct);
        ApiFault.Require(season.SeasonState == "active", 409, "season_read_only", "Choose the active season.");
        if (input == null)
        {
            presence.Online(login.Id, id, out var current);
            return Results.Json(current ?? new RpAvailability(false));
        }
        ApiFault.Require(input.Valid(), 422, "invalid_availability", "Use up to 60 characters for location and 150 for your message.");
        var value = input.Available ? new(true, input.Location.Trim(), input.Message.Trim()) : new RpAvailability(false);
        presence.Touch(login.Id, id, value);
        return Results.Json(value);
    }

    public async Task<IResult> DirectoryAsync(HttpContext http, Guid id, PlayerPresence presence, CancellationToken ct)
    {
        var login = await sessions.GetAsync(http, ct);
        var (season, actor) = await access.RequireAsync(id, login.CharacterId, ct);
        var management = http.Request.Query["management"] == "true" &&
            (season.OwnerCharacterId == login.CharacterId || actor.Capabilities.Any(x => x is "season.moderate"
                or "permits.list.manage" or "combat.health" or "crafting.bonuses" or "members.gameplay.manage" or "currency.manage" or "gm.rewards" or "inventory.remove")
                || await access.IsAdministratorAsync(login.CharacterId, ct));
        var now = time.GetUtcNow();
        var cutoff = now.AddDays(-30);
        var people = await (from m in db.Memberships
            join c in db.Characters on m.CharacterId equals c.Id
            where m.CommunityId == id && m.Status == "active"
            select new { c.Id, c.DisplayName, c.HomeWorldName, m.Nickname, c.VerifiedAt }).ToArrayAsync(ct);
        var recent = (await db.Sessions.Where(s => s.LastUsedAt > cutoff)
            .Select(s => new { s.Id, s.CharacterId, s.Revoked, s.AccessExpiresAt }).ToArrayAsync(ct)).ToLookup(s => s.CharacterId);
        var result = new List<RpDirectoryEntry>();
        foreach (var person in people)
        {
            var inactive = person.VerifiedAt <= cutoff && !recent.Contains(person.Id);
            if (inactive && !management) continue;
            var state = inactive ? "inactive" : "offline";
            RpAvailability? details = null;
            foreach (var session in recent[person.Id])
            {
                if (session.Revoked || session.AccessExpiresAt <= now || !presence.Online(session.Id, id, out details)) continue;
                state = details == null ? "online" : "available";
                if (details != null) break;
            }
            var name = person.Nickname == null ? person.DisplayName : $"{person.Nickname} ({person.DisplayName})";
            result.Add(new(person.Id, name, person.HomeWorldName, state, details));
        }
        return Results.Json(result);
    }
}
