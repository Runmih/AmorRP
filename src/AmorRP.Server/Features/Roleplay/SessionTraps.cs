using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AmorRP.Contracts.Roleplay;
using AmorRP.Server.Features.Combat;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;

namespace AmorRP.Server.Features.Roleplay;

public sealed partial class PlaySessionService
{
    // Outside combat, only the selected joined session supplies terrain effects.
    internal static Task<PlaySessionRow?> SelectedTerrainRoom(AmorDbContext db, Guid season, Guid character, CancellationToken ct) =>
        (from r in db.PlaySessions
         join p in db.PlaySessionPlayers on new { r.SeasonId, SessionId = r.Id } equals new { p.SeasonId, p.SessionId }
         where r.SeasonId == season && p.CharacterId == character && p.Selected && p.JoinedAt != null
         select r).FirstOrDefaultAsync(ct);

    internal static TerrainTile? Underfoot(PlaySessionRow room, CommunityRow season, int index)
    {
        var cell = JsonSerializer.Deserialize<PlaySessionCell[]>(room.Board)?.FirstOrDefault(c => c.Index == index);
        return cell is { Color: > 0 } ? Palette(room, season).ElementAtOrDefault(cell.Color) : null;
    }

    private static PlaySessionCell[] VisibleBoard(PlaySessionRow room, TerrainTile[] palette, bool host)
    {
        var cells = JsonSerializer.Deserialize<PlaySessionCell[]>(room.Board) ?? [];
        if (host) return cells;
        return cells.Where(c => palette.ElementAtOrDefault(c.Color) is not { Mode: "trap" } tile || (c.Revealed ?? !tile.Hidden))
            .Select(c => c with { LastRoll = null, Revealed = null }).ToArray();
    }

    private static async Task TriggerTile(AmorDbContext db, CombatService service, PlaySessionRow room, Guid pawnId,
        DateTimeOffset now, CancellationToken ct)
    {
        var pawn = ReadFigurines(room).FirstOrDefault(p => p.Id == pawnId);
        if (pawn?.OwnerId == null) return;
        var season = (await db.Seasons.FindAsync([room.SeasonId], ct))!;
        if (Underfoot(room, season, pawn.Index) is not { Mode: "automatic", TurnStart: { Length: > 0 } links } tile) return;
        var detail = await service.TerrainImpact(season, room, pawn, 0, links, now, ct);
        await AppendRoll(db, season.Id, room.Id, new(Guid.CreateVersion7(), tile.Name, $"Turn start → {pawn.Label}", null, detail, now), ct);
    }

    private async Task UseTrap(CommunityRow season, PlaySessionRow room, PlaySessionEdit edit, DateTimeOffset now, CancellationToken ct)
    {
        ApiFault.Require(edit.BoardVersion == room.BoardVersion && edit.Trap != null, 409, "board_changed", "Review the trap again.");
        var request = edit.Trap!;
        var cells = JsonSerializer.Deserialize<PlaySessionCell[]>(room.Board)!;
        var slot = Array.FindIndex(cells, c => c.Index == request.Index);
        if (slot < 0 || Underfoot(room, season, request.Index) is not { Mode: "trap" } tile)
            throw new ApiFault(422, "invalid_trap", "Choose a placed trap.");
        var cell = cells[slot];
        switch (request.Command)
        {
            case "hide":
            case "reveal":
                cells[slot] = cell with { Revealed = request.Command == "reveal" };
                break;
            case "roll" when tile.Damage is { } dice:
                var rolls = Enumerable.Range(0, dice.Count).Select(_ => RandomNumberGenerator.GetInt32(1, dice.Sides + 1)).ToArray();
                var total = Math.Max(0, rolls.Sum() + dice.Bonus);
                cells[slot] = cell with { LastRoll = total };
                await AppendRoll(db, season.Id, room.Id, new(Guid.CreateVersion7(), tile.Name, $"Rolled {dice} = {total}", null,
                    string.Join(" + ", rolls) + $" {dice.Bonus:+0;-0;''}", now), ct);
                break;
            case "full":
            case "half":
            case "effects":
                var pawn = ReadFigurines(room).FirstOrDefault(p => p.Id == request.Pawn);
                ApiFault.Require(pawn != null && (request.Command == "effects" ? tile.Manual?.Length > 0 :
                    tile.Damage != null && cell.LastRoll.HasValue), 422, "invalid_target", "Choose a target and roll damage first.");
                if (pawn!.OwnerId is { } owner && await BattleFor(db, season.Id, owner, ct) is { } other)
                    ApiFault.Require(other.Id == room.Id, 409, "already_fighting", "Player is fighting in another session.");
                var damage = request.Command == "effects" ? 0 : cell.LastRoll!.Value / (request.Command == "half" ? 2 : 1);
                var detail = await combat.TerrainImpact(season, room, pawn, damage,
                    request.Command == "effects" || request.Effects ? tile.Manual ?? [] : [], now, ct);
                var label = request.Command == "effects" ? "Effects" : $"{request.Command} damage ({damage})";
                await AppendRoll(db, season.Id, room.Id, new(Guid.CreateVersion7(), tile.Name, $"{label} → {pawn.Label}", null, detail, now), ct);
                break;
            default: throw new ApiFault(422, "invalid_trap", "Choose a supported trap action.");
        }
        room.Board = JsonSerializer.Serialize(cells);
        room.BoardVersion++;
    }
}
