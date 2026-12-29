using System.Security.Cryptography;
using System.Text.Json;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Combat;
using AmorRP.Server.Features.Combat;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Roleplay;

public sealed partial class PlaySessionService
{
    internal static SessionEncounter? Turns(PlaySessionRow room) =>
        room.Encounter == null ? null : JsonSerializer.Deserialize<SessionEncounter>(room.Encounter);

    internal static void Store(PlaySessionRow room, SessionEncounter state) =>
        room.Encounter = JsonSerializer.Serialize(state);

    internal static Task<PlaySessionRow[]> Battles(AmorDbContext context, Guid season, Guid actor, CancellationToken ct) =>
        (from room in context.PlaySessions
         join player in context.PlaySessionPlayers on new { room.SeasonId, SessionId = room.Id } equals new { player.SeasonId, player.SessionId }
         where room.SeasonId == season && room.Encounter != null && player.CharacterId == actor && player.JoinedAt.HasValue
         select room).ToArrayAsync(ct);

    internal static async Task<PlaySessionRow?> BattleFor(AmorDbContext context, Guid season, Guid actor, CancellationToken ct)
    {
        foreach (var room in await Battles(context, season, actor, ct))
            if (Turns(room)?.Order.Any(unit => unit.Player == actor) == true) return room;
        return null;
    }

    private async Task StartCombat(CommunityRow season, PlaySessionRow room, PlaySessionPlayerRow[] roster, CancellationToken ct)
    {
        var figures = ReadFigurines(room);
        ApiFault.Require(room.Encounter == null && figures.Length > 0, 409, "session_setup", "Place pawns before starting combat.");
        var vitals = await RosterVitals(season, roster, ct);
        var units = new List<SessionUnit>();
        foreach (var figure in figures)
        {
            int movement, dex = 0;
            if (figure.OwnerId is { } id)
            {
                ApiFault.Require(await BattleFor(db, season.Id, id, ct) == null, 409, "already_fighting", "A player is fighting in another session.");
                movement = vitals[id].Movement;
                dex = await combat.InitiativeModifier(season.Id, id, ct);
            }
            else movement = figure.Enemy!.Movement;
            units.Add(new(figure.Id, figure.OwnerId, RandomNumberGenerator.GetInt32(1, 21) + dex, movement));
        }
        var order = units.OrderByDescending(unit => unit.Initiative).ThenBy(unit => unit.Pawn).ToArray();
        var dead = await db.CombatSheets.Where(x => x.CommunityId == season.Id && x.DeadUntil != null)
            .Select(x => x.CharacterId).ToArrayAsync(ct);
        var first = Array.FindIndex(order, unit => unit.Player is { } id ? !dead.Contains(id) :
            figures.Single(f => f.Id == unit.Pawn).Enemy!.HitPoints > 0);
        ApiFault.Require(first >= 0, 409, "no_units", "No standing units.");
        Store(room, new(Guid.NewGuid(), order, first));
        var now = time.GetUtcNow();
        foreach (var actor in order.Select(u => u.Player).OfType<Guid>())
            await combat.PlayerClocks(season.Id, actor, true, false, now, ct);
        CombatService.EnemyClocks(room, null, now);
        await TriggerTile(db, combat, room, order[first].Pawn, now, ct);
    }

    private Task AdvanceTurn(PlaySessionRow room, SessionEncounter battle, CancellationToken ct) =>
        AdvanceTurn(db, combat, room, battle, time.GetUtcNow(), ct);

    internal static async Task AdvanceTurn(AmorDbContext db, CombatService service, PlaySessionRow room, SessionEncounter battle, DateTimeOffset now, CancellationToken ct)
    {
        var figures = ReadFigurines(room);
        var down = await db.CombatSheets.Where(s => s.CommunityId == room.SeasonId && s.DeadUntil != null)
            .Select(s => s.CharacterId).ToArrayAsync(ct);
        var standing = figures.Where(f => f.OwnerId is { } id ? !down.Contains(id) : f.Enemy!.HitPoints > 0)
            .Select(f => f.Id).ToHashSet();
        if (standing.Count == 0) room.Encounter = null;
        else
        {
            var starts = new List<Guid>();
            var next = battle.Advance(standing, figures, starts.Add);
            Store(room, next);
            foreach (var pawn in starts)
            {
                if (battle.Order.First(u => u.Pawn == pawn).Player is { } actor)
                    await service.PlayerClocks(room.SeasonId, actor, true, true, now, ct);
                else CombatService.EnemyClocks(room, pawn, now);
                if (Turns(room)?.Order.Any(u => u.Pawn == pawn) != true) continue;
                await TriggerTile(db, service, room, pawn, now, ct);
                var unit = Turns(room)?.Order.FirstOrDefault(x => x.Pawn == pawn);
                if (unit == null) continue;
                if (unit.TurnDamage is not { Length: > 0 } dots ||
                    ReadFigurines(room).FirstOrDefault(x => x.Id == pawn) is not { } figure) continue;
                var enemy = unit.Player == null ? new CombatService.SessionEnemy(room, figure, now) : null;
                foreach (var dot in dots)
                {
                    int lost;
                    if (enemy != null)
                    {
                        var before = enemy.Stats.HitPoints;
                        enemy.Damage(CombatService.RollEffect(dot));
                        lost = before - enemy.Stats.HitPoints;
                    }
                    else lost = await service.EffectDamageAsync(room.SeasonId, unit.Player!.Value, dot, ct);
                    await AppendRoll(db, room.SeasonId, room.Id, new(Guid.CreateVersion7(), figure.Label,
                        $"{dot.Name} · {lost} HP lost", null, "", now), ct);
                    if (enemy?.Stats.HitPoints == 0) break;
                }
                var updated = unit with { TurnDamage = dots.Where(d => d.Damage!.Turns > 1)
                    .Select(d => d with { Damage = d.Damage! with { Turns = d.Damage.Turns - 1 } }).ToArray() };

                var current = Turns(room)!;
                current.Order[Array.FindIndex(current.Order, x => x.Pawn == pawn)] = updated;
                Store(room, current);
                enemy?.Save();
            }
            if (Turns(room) is { } after && after.Current.Pawn != next.Current.Pawn)
            {
                // The active pawn died before acting. Resume immediately before its successor.
                await AdvanceTurn(db, service, room, after with { Index = (after.Index + after.Order.Length - 1) % after.Order.Length,
                    Round = after.Round - (after.Index == 0 ? 1 : 0) }, now, ct);
            }
            if (next.Skipped.Length > 0)
                await AppendRoll(db, room.SeasonId, room.Id, new(Guid.CreateVersion7(), next.Skipped,
                    "Skipped turn · Stunned", null, "", now), ct);
        }
    }

    internal static void CheckTurn(SessionEncounter battle, Guid? turnId, Guid? player, Guid? pawn = null)
    {
        ApiFault.Require(turnId == battle.TurnId, 409, "turn_changed", "Refresh the session. The turn changed.");
        ApiFault.Require(battle.Current.Player == player && (pawn == null || battle.Current.Pawn == pawn),
            409, "out_of_turn", "Wait for your turn.");
        ApiFault.Require(!battle.Acted, 409, "action_spent", "You already acted. Move or end your turn.");
    }

    private static void MoveInCombat(PlaySessionRow room, SessionEncounter battle, PlaySessionEdit edit)
    {
        var change = edit.Figurine;
        ApiFault.Require(edit.Action == "move_figurine" && change?.Id == battle.Current.Pawn &&
            edit.TurnId == battle.TurnId && change?.Index is >= 0 && change.Index < room.GridSize * room.GridRows,
            409, "turn_move", "Move only the current pawn. End combat to change the lineup.");
    }

    internal static void UpdateStun(PlaySessionRow room, Guid pawn, StatusEffect effect)
    {
        if (Turns(room) is not { } battle) return;
        var index = Array.FindIndex(battle.Order, unit => unit.Pawn == pawn);
        if (index < 0) return;
        var unit = battle.Order[index];
        if (effect.Modifier == "dot")
            battle.Order[index] = unit with { TurnDamage = [.. (unit.TurnDamage ?? []).Where(d => d.Id != effect.Id), effect] };
        else if (effect.Modifier == StatusEffect.Stun && effect.Amount >= unit.Stun)
            battle.Order[index] = unit with { Stun = effect.Amount, StunSource = effect.Id, StunIcon = effect.Moodle };
        else if (effect.Dispel is { } d)
        {
            bool Removes(Guid? id) => d.Kind == "debuffs" || d.Kind == "specific" && d.EffectId == id;
            if (Removes(unit.StunSource)) unit = unit with { Stun = 0, StunSource = null, StunIcon = null };
            battle.Order[index] = unit with { TurnDamage = unit.TurnDamage?.Where(dot => !Removes(dot.Id)).ToArray() };
        }
        else return;
        Store(room, battle);
    }
}
