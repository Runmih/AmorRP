using System.Text.Json;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;

namespace AmorRP.Server.Features.Roleplay;

public sealed partial class PlaySessionService
{
    private static bool IsFigurineAction(string action) =>
        action is "place_figurine" or "move_figurine" or "label_figurine" or "remove_figurine";

    internal static PlaySessionFigurine[] ReadFigurines(PlaySessionRow room) =>
        (JsonSerializer.Deserialize<PlaySessionFigurine[]>(room.Figurines) ?? [])
            .Select(figure => figure.OwnerId == null && figure.Enemy == null
                ? figure with { Enemy = new(figure.Label) } : figure).ToArray();

    private async Task RemoveOwnedFigurine(PlaySessionRow room, Guid owner, CancellationToken ct)
    {
        var figures = ReadFigurines(room);
        if (!figures.Any(figure => figure.OwnerId == owner)) return;
        room.Figurines = JsonSerializer.Serialize(figures.Where(figure => figure.OwnerId != owner).ToArray());
        if (Turns(room) is not { } battle) return;
        await RemoveTurnUnit(room, battle, figures.Single(f => f.OwnerId == owner).Id, ct);
    }

    private async Task RemoveTurnUnit(PlaySessionRow room, SessionEncounter battle, Guid pawn, CancellationToken ct)
    {
        if (battle.Current.Pawn == pawn)
        {
            await AdvanceTurn(room, battle, ct);
            if (Turns(room) is not { } next) return;
            battle = next;
        }
        var remaining = battle.Order.Where(unit => unit.Pawn != pawn).ToArray();
        Store(room, battle with { Order = remaining, Index = Array.FindIndex(remaining, unit => unit.Pawn == battle.Current.Pawn) });
    }

    private static void ChangeFigurine(PlaySessionRow room, Guid actor, PlaySessionEdit edit, EnemyDesign? design)
    {
        var change = edit.Figurine ?? throw new ApiFault(422, "invalid_figurine", "Choose a figurine.");
        if (edit.BoardVersion.HasValue && edit.Action is ("place_figurine" or "move_figurine"))
            ApiFault.Require(edit.BoardVersion == room.BoardVersion, 409, "session_board_changed", "The board changed. Try moving the pawn again.");
        var figures = ReadFigurines(room).ToList();
        var cellCount = room.GridSize * room.GridRows;
        var host = room.HostId == actor;
        if (edit.Action == "place_figurine")
        {
            ApiFault.Require(!change.Enemy || host, 403, "session_host_required", "Only the host can place an enemy.");
            Guid? owner = change.Enemy ? null : actor;
            ApiFault.Require(!owner.HasValue || figures.All(figure => figure.OwnerId != owner),
                409, "figurine_already_placed", "Your figurine is already on the board.");
            var index = RequireOpenSquare(cellCount, figures, change.Index);
            var label = RequireLabel(cellCount, figures, change.Label, change.Enemy);
            figures.Add(new(Guid.CreateVersion7(), index, owner, label, Enemy: design?.Stats ?? (change.Enemy ? new(label) : null), Design: design));
        }
        else
        {
            var index = figures.FindIndex(figure => figure.Id == change.Id);
            ApiFault.Require(index >= 0, 404, "figurine_not_found", "That figurine is no longer on the board.");
            var figure = figures[index];
            ApiFault.Require(host || figure.OwnerId == actor, 403, "figurine_control_required", "Only the host or figurine owner can change it.");
            ApiFault.Require(change.Version == figure.Version, 409, "figurine_changed", "The figurine changed. Refresh the board and try again.");

            if (edit.Action == "remove_figurine") figures.RemoveAt(index);
            else if (edit.Action == "move_figurine")
                figures[index] = figure with { Index = RequireOpenSquare(cellCount, figures, change.Index, figure.Id), Version = figure.Version + 1 };
            else
                figures[index] = figure with { Label = RequireLabel(cellCount, figures, change.Label, figure.OwnerId == null, figure.Id), Version = figure.Version + 1 };
        }

        room.Figurines = JsonSerializer.Serialize(figures);
    }

    internal static PlaySessionFigurine RequireEnemy(PlaySessionRow room, Guid id) =>
        ReadFigurines(room).FirstOrDefault(figure => figure.Id == id && figure.Enemy != null)
        ?? throw new ApiFault(404, "session_enemy_not_found", "That enemy is no longer on the board.");

    internal static void UpdateEnemy(PlaySessionRow room, PlaySessionFigurine figure)
    {
        var figures = ReadFigurines(room);
        if (figure.Enemy is { HitPoints: 0 })
        {
            room.Figurines = JsonSerializer.Serialize(figures.Where(f => f.Id != figure.Id).ToArray());
            if (Turns(room) is { } battle)
            {
                var remaining = battle.Order.Where(u => u.Pawn != figure.Id).ToArray();
                var index = Array.FindIndex(remaining, u => u.Pawn == battle.Current.Pawn);
                if (remaining.Length == 0) room.Encounter = null;
                else if (index >= 0) Store(room, battle with { Order = remaining, Index = index });
                else Store(room, battle with { Order = remaining, Index = battle.Index % remaining.Length,
                    TurnId = Guid.NewGuid(), Acted = false, PotionUsed = false, Moved = 0, Round = battle.Round + (battle.Index == remaining.Length ? 1 : 0) });
            }
            return;
        }
        room.Figurines = JsonSerializer.Serialize(figures.Select(existing => existing.Id == figure.Id
            ? figure with { Version = figure.Version + 1 } : existing).ToArray());
    }

    private static void ChangeEnemy(PlaySessionRow room, PlaySessionFigurineEdit? change)
    {
        var stats = change?.Stats;
        ApiFault.Require(change?.Id != null && stats is
            {
                Name.Length: <= PlaySessionEdit.MaximumEnemyName,
                MaxHitPoints: >= 1 and <= PlaySessionEdit.MaximumEnemyHitPoints,
                HitPoints: >= 0,
                ArmorClass: >= 0 and <= PlaySessionEdit.MaximumEnemyArmorClass,
                Movement: >= 0 and <= PlaySessionEdit.MaximumEnemyMovement
            } && stats.HitPoints <= stats.MaxHitPoints && PlainText.Error(stats.Name, PlaySessionEdit.MaximumEnemyName) == null,
            422, "invalid_enemy_stats", "Enter an enemy name, valid HP, movement and AC.");
        var enemy = RequireEnemy(room, change!.Id!.Value);
        ApiFault.Require(change.Version == enemy.Version, 409, "figurine_changed", "The enemy changed. Review its current stats before saving.");
        UpdateEnemy(room, enemy with { Enemy = stats! with { Name = stats!.Name.Trim() } });
    }

    private static int RequireOpenSquare(int cellCount, List<PlaySessionFigurine> figures, int? index, Guid? moving = null)
    {
        ApiFault.Require(index is >= 0 && index < cellCount,
            422, "invalid_board_cell", "Choose a square on the board.");
        ApiFault.Require(figures.All(figure => figure.Index != index || figure.Id == moving),
            409, "figurine_square_occupied", "That square already has a figurine.");
        return index!.Value;
    }

    private static string RequireLabel(int cellCount, List<PlaySessionFigurine> figures, string? label, bool enemy, Guid? editing = null)
    {
        var candidates = figures.Where(figure => figure.Id != editing && (figure.OwnerId == null) == enemy)
            .Select(figure => figure.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
        label = label?.Trim() ?? "";
        ApiFault.Require(PlainText.Error(label, PlaySessionEdit.MaximumFigurineLabel, required: false) == null && label.Length <= 20,
            422, "invalid_figurine_label", "Use up to five characters for the figurine label.");
        if (label.Length == 0)
        {
            var prefix = enemy ? "E" : "P";
            return Enumerable.Range(1, cellCount)
                .Select(number => prefix + number).First(label => !candidates.Contains(label));
        }
        ApiFault.Require(!candidates.Contains(label), 409, "figurine_label_in_use", "Choose a different label for this figurine.");
        return label;
    }
}
