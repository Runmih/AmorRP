using System.Text.Json;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Combat;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;

namespace AmorRP.Server.Features.Roleplay;

public sealed partial class PlaySessionService
{
    internal static TerrainLibrary Terrain(CommunityRow season) => season.TerrainLibraryJson == null
        ? TerrainLibrary.Default : JsonSerializer.Deserialize<TerrainLibrary>(season.TerrainLibraryJson)!;

    internal static TerrainTile[] Palette(PlaySessionRow room, CommunityRow season) =>
        room.TerrainPalette == null ? Terrain(season).Tiles : JsonSerializer.Deserialize<TerrainTile[]>(room.TerrainPalette)!;

    internal static void ValidateTiles(TerrainTile[] tiles) =>
        ApiFault.Require(tiles is { Length: >= 8 and <= 32 } && tiles.All(t => t != null &&
            PlainText.Error(t.Name, 32) == null && t.Description != null &&
            PlainText.Error(t.Description, 160, required: false) == null &&
            t.Color is { Length: 6 } && t.Color.All(Uri.IsHexDigit) && TerrainLibrary.Icons.Contains(t.Icon)),
            422, "invalid_palette", "Check terrain names, descriptions, icons and colors.");

    private static void Paint(PlaySessionRow room, CommunityRow season, PlaySessionEdit edit)
    {
        ApiFault.Require(room.BoardVersion == edit.BoardVersion, 409, "session_board_changed", "Board changed. Repeat the stroke.");
        var colors = Palette(room, season).Length;
        var size = room.GridSize * room.GridRows;
        ApiFault.Require(edit.Paint is { Length: > 0 } stroke && stroke.Length <= size &&
            stroke.All(c => c != null && c.Index >= 0 && c.Index < size && c.Color >= 0 && c.Color < colors),
            422, "invalid_stroke", "Check painted cells.");
        var cells = (JsonSerializer.Deserialize<PlaySessionCell[]>(room.Board) ?? []).ToDictionary(c => c.Index);
        foreach (var cell in edit.Paint!)
        {
            var text = cells.GetValueOrDefault(cell.Index)?.Text ?? "";
            if (cell.Color == 0 && text.Length == 0) cells.Remove(cell.Index);
            else cells[cell.Index] = new(cell.Index, cell.Color, text);
        }
        room.Board = JsonSerializer.Serialize(cells.Values);
        room.BoardVersion++;
    }

    private static void RestoreEnemies(PlaySessionRow room, BoardTemplate map)
    {
        if (map.Enemies == null) return;
        var size = map.Layout.CellCount;
        var figures = new List<PlaySessionFigurine>();
        var players = ReadFigurines(room).Where(p => p.OwnerId.HasValue).ToArray();
        ApiFault.Require(map.Enemies.Length + players.Length <= size, 422, "map_full", "Leave room for the players.");
        foreach (var entry in map.Enemies)
        {
            ApiFault.Require(entry is { Stats: { MaxHitPoints: >= 1 and <= PlaySessionEdit.MaximumEnemyHitPoints,
                Movement: >= 0 and <= PlaySessionEdit.MaximumEnemyMovement, ArmorClass: >= 0 and <= PlaySessionEdit.MaximumEnemyArmorClass } }
                && PlainText.Error(entry.Stats.Name, PlaySessionEdit.MaximumEnemyName) == null &&
                (entry.Design == null || entry.Design is { Hit.IsValid: true, Damage.IsValid: true } && AttackPattern.Valid(entry.Design.Pattern)),
                422, "invalid_enemy", "Invalid encounter enemy.");
            var stats = entry!.Stats with { HitPoints = entry.Stats.MaxHitPoints };
            figures.Add(new(Guid.CreateVersion7(), RequireOpenSquare(size, figures, entry.Index), null,
                RequireLabel(size, figures, entry.Label, true), Enemy: stats,
                Design: entry.Design == null ? null : entry.Design with { Stats = stats }));
        }
        var used = figures.Select(p => p.Index).ToHashSet();
        foreach (var player in players.OrderBy(p => p.Index >= size || used.Contains(p.Index)))
        {
            var index = player.Index / room.GridSize * map.Layout.Columns + player.Index % room.GridSize;
            if (player.Index % room.GridSize >= map.Layout.Columns || index >= size || used.Contains(index))
                index = Enumerable.Range(0, size).First(i => !used.Contains(i));
            used.Add(index);
            figures.Add(player with { Index = index, Version = player.Version + 1 });
        }
        room.Figurines = JsonSerializer.Serialize(figures);
        room.Encounter = null;
    }
}
