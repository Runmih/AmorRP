using System.Text.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Combat;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Roleplay;

public sealed partial class PlaySessionService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, CommandStore commands,
    TimeProvider time, CombatService combat, SessionProximity proximity, Moodles.MoodleService moodles)
{
    private const int PlayerLimit = PlaySessionPresence.MaximumParticipants;
    private const int RollLimit = 100;
    private static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(30);

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/v2/seasons/{seasonId}/play-session/presence", (HttpContext h, Guid seasonId, PlaySessionPresence? body,
            PlaySessionService service, CancellationToken ct) => service.Presence(h, seasonId, body, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/play-session/commands", (HttpContext h, Guid seasonId, PlaySessionEdit body, PlaySessionService service, CancellationToken ct) => service.Edit(h, seasonId, body, ct));
    }

    private IQueryable<PlaySessionPlayerRow> Memberships(Guid seasonId, Guid actor) =>
        db.PlaySessionPlayers.Where(player => player.SeasonId == seasonId && player.CharacterId == actor);

    private IQueryable<PlaySessionPlayerRow> Players(Guid seasonId, Guid sessionId) =>
        db.PlaySessionPlayers.Where(player => player.SeasonId == seasonId && player.SessionId == sessionId);

    private static bool Online(PlaySessionPlayerRow player, DateTimeOffset now) =>
        player.JoinedAt.HasValue && player.SeenAt > now - OfflineAfter;

    private static void ElectHost(PlaySessionRow room, IEnumerable<PlaySessionPlayerRow> players, DateTimeOffset now)
    {
        var online = players.Where(player => Online(player, now)).OrderBy(player => player.JoinedAt).ThenBy(player => player.CharacterId).ToArray();
        if (!online.Any(player => player.CharacterId == room.HostId))
            room.HostId = online.FirstOrDefault()?.CharacterId;
    }

    private async Task<IResult> Presence(HttpContext h, Guid seasonId, PlaySessionPresence? body, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, member) = await seasons.RequireAsync(seasonId, actor, ct);
        if (season.SeasonState != "active") return Results.Json(new PlaySessionState(null, [], []));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, ["season:" + seasonId], ct);
        await db.Entry(season).ReloadAsync(ct);
        if (season.SeasonState != "active") return Results.Json(new PlaySessionState(null, [], []));
        var seats = await Memberships(seasonId, actor).Where(row => row.JoinedAt.HasValue)
            .OrderByDescending(row => row.JoinedAt).ThenBy(row => row.SessionId).ToArrayAsync(ct);
        var active = seats.FirstOrDefault(row => row.Selected) ?? seats.FirstOrDefault();
        if (active != null) active.Selected = true;

        var now = time.GetUtcNow();
        var ids = seats.Select(row => row.SessionId).ToArray();
        var rooms = await db.PlaySessions.Where(room => room.SeasonId == seasonId && ids.Contains(room.Id))
            .ToDictionaryAsync(room => room.Id, ct);
        var players = await db.PlaySessionPlayers.Where(row => row.SeasonId == seasonId && ids.Contains(row.SessionId)).ToArrayAsync(ct);
        var rosters = players.ToLookup(row => row.SessionId);
        var proximityEnabled = active != null && await proximity.EnabledAsync(seasonId, ct);
        proximity.Observe(seasonId, actor, active?.SessionId, proximityEnabled ? body : null, players);
        var worldProximityEnabled = SessionProximity.WorldEnabled(season);
        await proximity.ObserveWorldAsync(seasonId, actor, worldProximityEnabled ? body?.World : null, ct);
        PlaySessionView? view = null;
        var listings = new List<PlaySessionListing>(seats.Length);
        foreach (var seat in seats)
        {
            seat.SeenAt = now;
            var room = rooms[seat.SessionId];
            var roster = rosters[seat.SessionId].ToArray();
            ElectHost(room, roster, now);
            listings.Add(new(room.Id, room.Title, room.HostId == actor));
            if (seat == active) view = await View(season, room, roster, member, now, ct);
        }
        var invites = await Invites(seasonId, actor, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Json(new PlaySessionState(view, invites, listings.ToArray(), worldProximityEnabled));
    }

    private Task<PlaySessionInvite[]> Invites(Guid seasonId, Guid actor, CancellationToken ct) =>
        (from invite in Memberships(seasonId, actor)
         where !invite.JoinedAt.HasValue
         join room in db.PlaySessions on new { invite.SeasonId, Id = invite.SessionId } equals new { room.SeasonId, room.Id }
         join host in db.Characters on room.HostId equals (Guid?)host.Id into hosts
         from host in hosts.DefaultIfEmpty()
         orderby invite.AddedAt descending
         select new PlaySessionInvite(room.Id, room.Title, host == null ? "" : host.DisplayName)).Take(24).ToArrayAsync(ct);

    private async Task<PlaySessionView> View(CommunityRow season, PlaySessionRow room, PlaySessionPlayerRow[] roster,
        MembershipRow member, DateTimeOffset now, CancellationToken ct)
    {
        var playerIds = roster.Select(row => row.CharacterId).ToArray();
        var characters = await (from row in db.Characters
            join profile in db.Memberships on row.Id equals profile.CharacterId
            where profile.CommunityId == season.Id && playerIds.Contains(row.Id)
            select new { row.Id, DisplayName = profile.Nickname ?? row.DisplayName, row.HomeWorldId }).ToDictionaryAsync(row => row.Id, ct);
        var host = room.HostId == member.CharacterId;
        var vitals = await RosterVitals(season, roster, ct);
        var stats = new Dictionary<Guid, (int[] Scores, int ArmorClass)>();
        foreach (var id in vitals.Keys) stats[id] = await combat.SessionStats(season.Id, id, ct);
        var players = roster.OrderBy(row => row.JoinedAt ?? row.AddedAt).ThenBy(row => row.CharacterId)
            .Select(row => new PlaySessionPlayer(row.CharacterId, characters[row.CharacterId].DisplayName,
                characters[row.CharacterId].HomeWorldId, Online(row, now), !row.JoinedAt.HasValue, vitals.GetValueOrDefault(row.CharacterId),
                stats.GetValueOrDefault(row.CharacterId).Scores, stats.TryGetValue(row.CharacterId, out var stat) ? stat.ArmorClass : null))
            .ToArray();
        var rolls = await db.PlaySessionRolls.Where(row => row.SeasonId == room.SeasonId && row.SessionId == room.Id)
            .OrderByDescending(row => row.At).ThenByDescending(row => row.Id).Take(RollLimit).Select(row => row.Result).ToArrayAsync(ct);
        var (libraryVersion, skills, attack, canAct, ap, potions) = await combat.SessionActionsAsync(season, member, ct);
        var palette = Palette(room, season);
        var visible = VisibleBoard(room, palette, host);
        var labels = room.TerrainLabels == null ? null : JsonSerializer.Deserialize<string[]>(room.TerrainLabels);
        if (!host)
        {
            // Keep palette indexes stable without revealing unused trap names or descriptions.
            palette = palette.ToArray();
            for (var i = 0; i < palette.Length; i++)
            {
                if (palette[i].Mode != "trap" || visible.Any(cell => cell.Color == i)) continue;
                palette[i] = palette[0];
                if (labels != null && i < labels.Length) labels[i] = "";
            }
        }
        return new(room.Id, room.Title, room.HostId, room.BoardVersion, players,
            visible,
            rolls.Select(json => JsonSerializer.Deserialize<PlaySessionRoll>(json)!).ToArray(),
            ReadFigurines(room).Select(figure => figure with { Effects = null, Design = host ? figure.Design : null }).ToArray(),
            room.Notes, room.NotesVersion, room.GridSize, room.CellSize,
            ReadHostNotes(room).GetValueOrDefault(member.CharacterId) ?? new(""),
            libraryVersion, skills, attack, canAct, room.GridRows, ap, ProximityEnabled: await proximity.EnabledAsync(season.Id, ct), Encounter: Turns(room),
            TerrainLabels: labels,
            InviteCode: host ? room.InviteCode : null, Palette: palette,
            EnemySkills: host && Turns(room)?.Current is { Player: null } turn
                ? CombatService.EnemyActions(season, ReadFigurines(room).FirstOrDefault(p => p.Id == turn.Pawn)?.Design)
                : null, Potions: potions, Moodles: await moodles.SessionIcons(season, room, players, now, ct));
    }

    private async Task<Dictionary<Guid, CharacterVitals>> RosterVitals(CommunityRow season, PlaySessionPlayerRow[] roster, CancellationToken ct)
    {
        var joined = roster.Where(row => row.JoinedAt.HasValue).Select(row => row.CharacterId).ToArray();
        var characters = await (from member in db.Memberships.AsNoTracking()
            where member.CommunityId == season.Id && joined.Contains(member.CharacterId)
            join sheet in db.CombatSheets.AsNoTracking() on new { member.CommunityId, member.CharacterId }
                equals new { sheet.CommunityId, sheet.CharacterId } into sheets
            from sheet in sheets.DefaultIfEmpty()
            select new { member.CharacterId, member.ClassIds, Sheet = sheet }).ToArrayAsync(ct);
        var classes = SeasonClassService.Classes(season);
        var vitals = new Dictionary<Guid, CharacterVitals>();
        foreach (var row in characters)
        {
            var constitution = row.Sheet == null ? 0 : await combat.ConstitutionEffectAsync(season.Id, row.CharacterId, ct);
            var protection = await combat.ProtectionAsync(season.Id, row.CharacterId, row.Sheet, ct);
            vitals.Add(row.CharacterId, CombatService.Vitals(season, classes.Where(c => row.ClassIds.Contains(c.Id)), row.Sheet, constitution)
                with { Protection = protection });
        }
        return vitals;
    }

    private async Task<IResult> Edit(HttpContext h, Guid seasonId, PlaySessionEdit edit, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + seasonId], ct);
        var (season, _) = await seasons.RequireAsync(seasonId, actor, ct);
        var replay = await commands.ReplayAsync(h, scope, edit, ct);
        if (replay != null) return commands.Replay(replay);
        ApiFault.Require(season.SeasonState == "active", 409, "season_read_only", "Choose the active season to use Session.");
        ApiFault.Require(IsFigurineAction(edit.Action) || edit.Action is "join_code" or "code" or "close" or "trap" or "paint" or "start" or "accept" or "decline" or "leave" or "invite" or "host" or "kick" or "cell" or "select" or "notes" or "host_notes" or "layout" or "template" or "enemy_stats" or "enemy_attack" or "begin_combat" or "end_combat" or "end_turn",
            422, "invalid_session_action", "Choose a supported session action.");
        var now = time.GetUtcNow();
        var receipt = commands.New(h, scope, edit, actor, seasonId, "play_session." + edit.Action);
        Guid id;
        if (edit.Action == "join_code")
        {
            var code = edit.Title?.Trim().ToUpperInvariant();
            ApiFault.Require(code?.Length == 6, 422, "invalid_code", "Enter a six-character invite code.");
            var destination = await db.PlaySessions.SingleOrDefaultAsync(r => r.SeasonId == seasonId && r.InviteCode == code, ct);
            ApiFault.Require(destination != null, 404, "invalid_code", "This invite code is no longer valid.");
            id = destination!.Id;
            var roster = await Players(seasonId, id).ToArrayAsync(ct);
            var seat = roster.SingleOrDefault(p => p.CharacterId == actor);
            ApiFault.Require(seat != null || roster.Length < PlayerLimit, 409, "session_full", "The session is full.");
            if (seat?.JoinedAt == null) await RequireRoomForSession(seasonId, actor, ct);
            await ClearSelection(seasonId, actor, ct);
            if (seat == null)
            {
                seat = new() { SeasonId = seasonId, SessionId = id, CharacterId = actor, AddedAt = now };
                db.PlaySessionPlayers.Add(seat);
            }
            seat.JoinedAt ??= now;
            seat.SeenAt = now;
            seat.Selected = true;
        }
        else if (edit.Action == "start")
        {
            ApiFault.Require(edit.Title is { Length: <= 80 } && PlainText.Error(edit.Title, 80) == null, 422, "invalid_session_title", "Enter a session title.");
            await RequireRoomForSession(seasonId, actor, ct);
            await ClearSelection(seasonId, actor, ct);
            id = receipt.Id;
            db.PlaySessions.Add(new PlaySessionRow { Id = id, SeasonId = seasonId, HostId = actor, Title = edit.Title.Trim() });
            db.PlaySessionPlayers.Add(new PlaySessionPlayerRow
                { SeasonId = seasonId, SessionId = id, CharacterId = actor, AddedAt = now, JoinedAt = now, SeenAt = now, Selected = true });
        }
        else
        {
            var room = edit.SessionId is { } roomId ? await db.PlaySessions.FindAsync([seasonId, roomId], ct) : null;
            ApiFault.Require(room != null, 404, "not_found", "Session not found.");
            id = room!.Id;
            var roster = await Players(seasonId, id).ToArrayAsync(ct);
            var player = roster.FirstOrDefault(row => row.CharacterId == actor);
            ApiFault.Require(player != null, 404, "not_found", "Session not found.");
            var before = Turns(room);
            await ApplyEdit(season, room, player!, roster, edit, receipt, now, ct);
            var after = db.Entry(room).State == EntityState.Deleted ? null : Turns(room);
            var participants = after?.Order.Select(u => u.Player).OfType<Guid>().ToHashSet() ?? [];
            foreach (var departed in (before?.Order ?? []).Select(u => u.Player).OfType<Guid>().Except(participants))
                await combat.PlayerClocks(seasonId, departed, false, false, now, ct);
            if (before != null && after == null && db.Entry(room).State != EntityState.Deleted)
                CombatService.EnemyClocks(room, null, now);
        }
        if (edit.Action != "enemy_attack") receipt.Summary = "Updated the roleplay session.";
        var result = await commands.SaveAsync(h, receipt, new CommandResult<Guid>(receipt.Id, id), ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task RequireRoomForSession(Guid seasonId, Guid actor, CancellationToken ct) =>
        ApiFault.Require(await Memberships(seasonId, actor).CountAsync(row => row.JoinedAt.HasValue, ct) < PlaySessionEdit.ActiveSessionLimit,
            409, "session_limit_reached", "User has too many active sessions");

    private async Task ClearSelection(Guid seasonId, Guid actor, CancellationToken ct) =>
        await Memberships(seasonId, actor).Where(row => row.Selected).ExecuteUpdateAsync(
            rows => rows.SetProperty(row => row.Selected, false), ct);

    private async Task ApplyEdit(CommunityRow season, PlaySessionRow room, PlaySessionPlayerRow player, PlaySessionPlayerRow[] roster,
        PlaySessionEdit edit, OperationRow receipt, DateTimeOffset now, CancellationToken ct)
    {
        if (edit.Action is "accept" or "decline")
        {
            ApiFault.Require(!player.JoinedAt.HasValue, 409, "already_in_session", "You already joined this session.");
            if (edit.Action == "decline") db.PlaySessionPlayers.Remove(player);
            else
            {
                await RequireRoomForSession(room.SeasonId, player.CharacterId, ct);
                await ClearSelection(room.SeasonId, player.CharacterId, ct);
                player.JoinedAt = player.SeenAt = now;
                player.Selected = true;
                ElectHost(room, roster, now);
            }
            return;
        }

        ApiFault.Require(player.JoinedAt.HasValue, 403, "session_invitation_pending", "Accept the invitation first.");
        player.SeenAt = now;
        ElectHost(room, roster, now);
        if (edit.Action == "host_notes")
        {
            var notes = ReadHostNotes(room);
            notes[player.CharacterId] = ChangeNotes(edit, notes.GetValueOrDefault(player.CharacterId) ?? new(""));
            room.HostNotes = JsonSerializer.Serialize(notes);
            return;
        }
        if (edit.Action == "select")
        {
            if (!player.Selected)
            {
                await ClearSelection(room.SeasonId, player.CharacterId, ct);
                player.Selected = true;
            }
            return;
        }
        if (edit.Action == "leave")
        {
            db.PlaySessionPlayers.Remove(player);
            var remaining = roster.Where(row => row.CharacterId != player.CharacterId).ToArray();
            if (!remaining.Any(row => row.JoinedAt.HasValue)) db.PlaySessions.Remove(room);
            else
            {
                await RemoveOwnedFigurine(room, player.CharacterId, ct);
                ElectHost(room, remaining, now);
            }
            return;
        }

        var battle = Turns(room);
        if (edit.Action == "end_turn")
        {
            ApiFault.Require(battle != null && edit.TurnId == battle.TurnId, 409, "turn_changed", "The turn has changed.");
            ApiFault.Require(room.HostId == player.CharacterId || battle!.Current.Player == player.CharacterId,
                403, "not_your_turn", "Only the host or active player can end this turn.");
            if (!battle!.Acted)
            {
                var unit = battle.Current;
                var name = unit.Player is { } id ? await LogName(db, room.SeasonId, id, ct)
                    : ReadFigurines(room).Single(f => f.Id == unit.Pawn).Label;
                var action = unit.Player.HasValue && unit.Player != player.CharacterId
                    ? "Turn skipped by host" : "Skipped turn";
                await AppendRoll(db, room.SeasonId, room.Id, new(receipt.Id, name, action, null, $"Round {battle.Round}", now), ct);
            }
            await AdvanceTurn(room, battle, ct);
            return;
        }
        if (IsFigurineAction(edit.Action))
        {
            var joining = battle != null && edit.Action == "place_figurine" && edit.Figurine?.Enemy == false;
            var managing = battle != null && room.HostId == player.CharacterId &&
                (edit.Action == "place_figurine" && edit.Figurine?.Enemy == true ||
                 edit.Action == "remove_figurine" ||
                 edit.Action == "move_figurine" && edit.Figurine?.Id != battle.Current.Pawn);
            if (battle != null && !managing && edit.Action == "move_figurine" && battle.Current.Player is { } moving)
                ApiFault.Require(!await db.CombatSheets.AnyAsync(x => x.CommunityId == room.SeasonId && x.CharacterId == moving && x.HitPoints == 0, ct),
                    409, "downed", "Downed characters cannot move.");
            if (battle != null && !managing && !joining && edit.Action != "label_figurine") MoveInCombat(room, battle, edit);
            if (joining)
                ApiFault.Require(await BattleFor(db, season.Id, player.CharacterId, ct) == null,
                    409, "already_fighting", "You are already fighting in another session.");
            if (managing && edit.Action == "place_figurine")
                ApiFault.Require(edit.Figurine?.DesignId != null, 409, "enemy_required", "Choose an enemy from the library.");
            EnemyDesign? design = null;
            if (edit.Action == "place_figurine" && edit.Figurine?.DesignId is { } designId)
            {
                design = CombatService.Enemies(season).Entries.FirstOrDefault(e => e.Enabled && e.Id == designId);
                ApiFault.Require(edit.Figurine.Enemy && design != null, 409, "enemy_disabled", "Choose an enabled enemy.");
            }
            ChangeFigurine(room, player.CharacterId, edit, design);
            if (battle != null && edit.Action == "place_figurine")
            {
                var added = ReadFigurines(room).Last();
                var initiative = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, 21);
                var movement = added.Enemy?.Movement ?? 0;
                if (added.OwnerId is { } owner)
                {
                    initiative += await combat.InitiativeModifier(season.Id, owner, ct);
                    movement = (await RosterVitals(season, roster, ct))[owner].Movement;
                }
                var unit = new SessionUnit(added.Id, added.OwnerId, initiative, movement);
                var order = battle!.Order.Append(unit).OrderByDescending(u => u.Initiative).ToArray();
                Store(room, battle with { Order = order, Index = Array.IndexOf(order, battle.Current) });
            }
            if (managing && edit.Action == "remove_figurine")
                await RemoveTurnUnit(room, battle!, edit.Figurine!.Id!.Value, ct);
            return;
        }

        ApiFault.Require(room.HostId == player.CharacterId, 403, "session_host_required", "Only the current host can do this.");
        var target = roster.FirstOrDefault(row => row.CharacterId == edit.PlayerId);
        switch (edit.Action)
        {
            case "close":
                db.PlaySessions.Remove(room);
                break;
            case "code":
                if (room.InviteCode != null) room.InviteCode = null;
                else
                {
                    string code;
                    do code = System.Security.Cryptography.RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 6);
                    while (await db.PlaySessions.AnyAsync(r => r.SeasonId == season.Id && r.InviteCode == code, ct));
                    room.InviteCode = code;
                }
                break;
            case "paint":
                Paint(room, season, edit);
                break;
            case "begin_combat":
                await StartCombat(season, room, roster, ct);
                break;
            case "end_combat":
                ApiFault.Require(battle != null && battle.TurnId == edit.TurnId, 409, "turn_changed", "Refresh combat first.");
                room.Encounter = null;
                break;
            case "invite":
                ApiFault.Require(edit.PlayerId.HasValue && target == null && roster.Length < PlayerLimit,
                    409, "session_invite_unavailable", "This player is already on the roster or the session is full.");
                var targetId = edit.PlayerId!.Value;
                await seasons.TargetAsync(room.SeasonId, targetId, true, ct);
                await RequireRoomForSession(room.SeasonId, targetId, ct);
                db.PlaySessionPlayers.Add(new PlaySessionPlayerRow { SeasonId = room.SeasonId, SessionId = room.Id, CharacterId = targetId, AddedAt = now });
                break;
            case "host":
                ApiFault.Require(target != null && Online(target, now), 409, "session_player_offline", "Choose an online participant.");
                room.HostId = target!.CharacterId;
                break;
            case "kick":
                ApiFault.Require(target != null && target.CharacterId != player.CharacterId, 422, "invalid_session_player", "Choose another player on the roster.");
                await RemoveOwnedFigurine(room, target!.CharacterId, ct);
                db.PlaySessionPlayers.Remove(target!);
                room.InviteCode = null;
                break;
            case "trap":
                await UseTrap(season, room, edit, now, ct);
                break;
            case "cell":
                ChangeCell(room, edit, Palette(room, season).Length);
                break;
            case "template":
                if (edit.Template?.Palette is { } imported)
                {
                    ValidateTiles(imported);
                    var approved = Terrain(season).Tiles.Select(t => JsonSerializer.Serialize(t)).ToHashSet();
                    ApiFault.Require(imported.All(t => t.Mode == "normal" || approved.Contains(JsonSerializer.Serialize(t))),
                        422, "unknown_terrain", "Use this season’s saved traps and automatic tiles.");
                    await combat.ValidateTerrain(season.Id, imported, ct);
                }
                ApplyTemplate(room, edit);
                break;
            case "layout":
                ChangeLayout(room, edit);
                break;
            case "notes":
                var shared = ChangeNotes(edit, new(room.Notes, room.NotesVersion));
                room.Notes = shared.Text;
                room.NotesVersion = shared.Version;
                break;
            case "enemy_stats":
                ApiFault.Require(battle == null, 409, "combat_active", "Enemy stats are locked during combat.");
                ChangeEnemy(room, edit.Figurine);
                break;
            case "enemy_attack":
                if (edit.EnemyAttack is { SkillId: not null } cast)
                {
                    ApiFault.Require(battle != null, 409, "combat_ended", "Start combat first.");
                    CheckTurn(battle!, edit.TurnId, null, cast.AttackerId);
                    var health = await RosterVitals(season, roster, ct);
                    Store(room, battle! with { Acted = true });
                    var results = await combat.CastEnemyAsync(season, room, cast, receipt, health, ct);
                    foreach (var result in results)
                        await AppendRoll(db, room.SeasonId, room.Id, new(Guid.CreateVersion7(), result.Actor,
                            $"{result.Skill} → {result.Target}", result.Roll, result.RollDetail ?? "", receipt.OccurredAt), ct);
                    break;
                }
                if (battle != null)
                {
                    CheckTurn(battle, edit.TurnId, null, edit.EnemyAttack?.AttackerId);
                    if (edit.EnemyAttack is { } roll && RequireEnemy(room, roll.AttackerId).Design is { } design)
                        ApiFault.Require(roll.ToHit == design.Hit && roll.Damage == design.Damage,
                            409, "attack_changed", "Use the placed enemy’s attack.");
                    Store(room, battle with { Acted = true });
                }
                else ApiFault.Require(edit.TurnId == null, 409, "combat_ended", "Combat ended.");
                ApiFault.Require(edit.EnemyAttack?.Pattern == null, 422, "invalid_area", "Use an assigned skill or spell for area attacks.");
                var (hit, attack) = await combat.EnemyAttackAsync(season, room, roster, edit.EnemyAttack, receipt, ct);
                await AppendRoll(db, room.SeasonId, room.Id, new(receipt.Id, hit.Attacker, $"Attack → {hit.Target}", hit.Roll,
                    HitDetail(hit), receipt.OccurredAt), ct);
                break;
            default:
                throw new ApiFault(422, "invalid_session_action", "Choose a supported session action.");
        }
    }

    private static Dictionary<Guid, PlaySessionNotes> ReadHostNotes(PlaySessionRow room) =>
        JsonSerializer.Deserialize<Dictionary<Guid, PlaySessionNotes>>(room.HostNotes) ?? [];

    private static PlaySessionNotes ChangeNotes(PlaySessionEdit edit, PlaySessionNotes previous)
    {
        ApiFault.Require(edit.Notes is { Length: <= PlaySessionEdit.MaximumNotes }
            && PlainText.Error(edit.Notes, PlaySessionEdit.MaximumNotes, multiline: true, required: false) == null,
            422, "invalid_session_notes", "Enter up to 500 characters of session notes.");
        ApiFault.Require(edit.NotesVersion == previous.Version, 409, "session_notes_changed", "The notes changed. Review the latest notes before editing.");
        return new(edit.Notes!.Trim(), previous.Version + 1);
    }

    private static bool ValidCell(PlaySessionCell? cell, int size, int colors) =>
        cell != null && cell.Index >= 0 && cell.Index < size
        && cell.Color >= 0 && cell.Color < colors && cell.Text is { Length: <= PlaySessionEdit.MaximumCellText }
        && PlainText.Error(cell.Text, PlaySessionEdit.MaximumCellText, multiline: true, required: false) == null;

    private static void ApplyTemplate(PlaySessionRow room, PlaySessionEdit edit)
    {
        var template = edit.Template;
        ApiFault.Require(template is { Layout: not null, Cells: not null, Labels.Length: PlaySessionEdit.ColorCount }
            && template.Labels.All(label => label != null && PlainText.Error(label, 32, required: false) == null),
            422, "invalid_terrain", "Provide one short label for each terrain color.");
        room.Board = "[]";
        if (template!.Palette != null) ValidateTiles(template.Palette);
        room.TerrainPalette = template.Palette == null ? null : JsonSerializer.Serialize(template.Palette);
        if (template.Notes != null)
        {
            var notes = ChangeNotes(edit with { Notes = template.Notes }, new(room.Notes, room.NotesVersion));
            room.Notes = notes.Text;
            room.NotesVersion = notes.Version;
        }
        if (template.Enemies != null)
        {
            ApiFault.Require(template.Layout!.Columns is >= 4 and <= 16 && template.Layout.RowCount is >= 4 and <= 16,
                422, "invalid_session_layout", "Invalid board dimensions.");
            RestoreEnemies(room, template);
            room.GridSize = template.Layout.Columns;
            room.GridRows = template.Layout.RowCount;
        }
        ChangeLayout(room, edit with { Layout = template.Layout });
        ApiFault.Require(template.Cells!.Length <= template.Layout!.CellCount && template.Cells.All(c => ValidCell(c, template.Layout.CellCount, template.Palette?.Length ?? 8))
            && template.Cells.Select(c => c.Index).Distinct().Count() == template.Cells.Length,
            422, "invalid_board_cell", "Invalid or duplicate terrain cell.");
        room.Board = JsonSerializer.Serialize(template.Cells.Select(c => c with { LastRoll = null }));
        room.TerrainLabels = JsonSerializer.Serialize(template.Labels);
    }

    private static void ChangeCell(PlaySessionRow room, PlaySessionEdit edit, int colors)
    {
        var cell = edit.Cell;
        ApiFault.Require(ValidCell(cell, room.GridSize * room.GridRows, colors), 422, "invalid_board_cell", "Choose a board cell, a palette color, and optional text.");
        ApiFault.Require(room.BoardVersion == edit.BoardVersion, 409, "session_board_changed", "The board changed. Reopen the cell before editing.");
        var cells = (JsonSerializer.Deserialize<PlaySessionCell[]>(room.Board) ?? []).Where(item => item.Index != cell!.Index).ToList();
        if (cell!.Color != 0 || !string.IsNullOrWhiteSpace(cell.Text)) cells.Add(new(cell.Index, cell.Color, cell.Text.Trim()));
        room.Board = JsonSerializer.Serialize(cells);
        room.BoardVersion++;
    }

    private static void ChangeLayout(PlaySessionRow room, PlaySessionEdit edit)
    {
        var layout = edit.Layout;
        ApiFault.Require(layout is
            {
                Columns: >= PlaySessionEdit.MinimumGridSize and <= PlaySessionEdit.MaximumGridSize,
                RowCount: >= PlaySessionEdit.MinimumGridSize and <= PlaySessionEdit.MaximumGridSize,
                CellSize: >= PlaySessionEdit.MinimumCellSize and <= PlaySessionEdit.MaximumCellSize
            }, 422, "invalid_session_layout", "Choose a grid and cell size within the supported range.");
        ApiFault.Require(room.BoardVersion == edit.BoardVersion, 409, "session_board_changed", "The board changed. Review the latest board before resizing.");

        var previous = room.GridSize;
        var columns = layout!.Columns;
        var rows = layout.RowCount;
        if (previous != columns || room.GridRows != rows)
        {
            var cells = JsonSerializer.Deserialize<PlaySessionCell[]>(room.Board) ?? [];
            var pawns = ReadFigurines(room);
            bool Fits(int index) => index / previous < rows && index % previous < columns;
            ApiFault.Require(cells.All(cell => Fits(cell.Index)) && pawns.All(pawn => Fits(pawn.Index)),
                409, "session_grid_occupied", "Move pawns and clear terrain or notes outside the new grid before shrinking it.");
            int Map(int index) => index / previous * columns + index % previous;
            room.Board = JsonSerializer.Serialize(cells.Select(cell => cell with { Index = Map(cell.Index) }));
            room.Figurines = JsonSerializer.Serialize(pawns.Select(pawn => pawn with { Index = Map(pawn.Index), Version = pawn.Version + 1 }));
        }

        room.GridSize = columns;
        room.GridRows = rows;
        room.CellSize = layout.CellSize;
        room.BoardVersion++;
    }

    internal static async Task RecordRoll(AmorDbContext db, OperationRow operation, object? result, Guid? sessionId, CancellationToken ct)
    {
        var (action, roll, detail) = result switch
        {
            DeathResult save => ("Death save", new CombatRoll("Death", save.Die, 0, 0, save.Die),
                $"DC {save.Dc} · {save.Outcome} · {save.Successes} successes, {save.Failures} failures"),
            CombatRoll check => (check.Ability + " check", check, ""),
            CombatHit hit => (hit.Weapon + " → " + hit.Target, hit.Roll, HitDetail(hit)),
            SkillResult skill => (skill.Skill + " → " + skill.Target, skill.Roll, skill.RollDetail ?? skill.EffectSummary ?? ""),
            _ => ("", null, "")
        };
        if (action.Length == 0 || operation.CommunityId is not { } season || operation.ActorCharacterId is not { } actor) return;
        var room = sessionId ?? await db.PlaySessionPlayers.Where(row => row.SeasonId == season && row.CharacterId == actor && row.JoinedAt.HasValue)
            .OrderByDescending(row => row.Selected).ThenByDescending(row => row.JoinedAt).ThenBy(row => row.SessionId)
            .Select(row => (Guid?)row.SessionId).FirstOrDefaultAsync(ct);
        if (!room.HasValue) return;
        var name = await LogName(db, season, actor, ct);
        await AppendRoll(db, season, room.Value, new(operation.Id, name, action, roll, detail, operation.OccurredAt), ct);
    }

    private static Task<string> LogName(AmorDbContext db, Guid season, Guid actor, CancellationToken ct) =>
        (from profile in db.Memberships join character in db.Characters on profile.CharacterId equals character.Id
            where profile.CommunityId == season && profile.CharacterId == actor
            select profile.Nickname ?? character.DisplayName).SingleAsync(ct);

    internal static string HitText(CombatRoll roll, int ac, bool hit) =>
        $"Hit roll: {roll.Die} {roll.Total - roll.Die:+0;-0;+0} = {roll.Total} vs AC {ac}\n" +
        (hit ? "That’s a hit!" : "That’s a miss. No damage.");

    internal static string LossText(int armor, int hp, int remaining) =>
        $"Target loses: {(armor > 0 ? $"{armor} Armor HP and " : "")}{hp} HP\nRemaining HP: {remaining}";

    private static string HitDetail(CombatHit hit)
    {
        var line = HitText(hit.Roll, hit.ArmorClass, hit.Hit);
        if (!hit.Hit) return line;
        line += $"\nRolling for damage: {hit.DamageDiceCount}d{hit.DamageDiceSides} ({hit.RolledDamage}) {hit.Damage - hit.RolledDamage:+0;-0;+0} = {hit.Damage} damage";
        line += "\n" + LossText(hit.Armor?.Absorbed ?? 0, hit.HpLost ?? 0, hit.RemainingHp);
        if (hit.Armor?.Shattered == true) line += "\nArmor shattered.";
        if (hit.OnKill != null) line += "\n" + hit.OnKill;
        return line;
    }

    private static async Task AppendRoll(AmorDbContext db, Guid season, Guid room, PlaySessionRoll entry, CancellationToken ct)
    {
        var previous = db.PlaySessionRolls.Where(row => row.SeasonId == season && row.SessionId == room);
        var expired = await previous.OrderByDescending(row => row.At).ThenByDescending(row => row.Id)
            .Skip(RollLimit - 1).Select(row => row.Id).ToArrayAsync(ct);
        if (expired.Length > 0) await previous.Where(row => expired.Contains(row.Id)).ExecuteDeleteAsync(ct);
        db.PlaySessionRolls.Add(new PlaySessionRollRow { SeasonId = season, SessionId = room, Id = entry.Id, At = entry.At,
            Result = JsonSerializer.Serialize(entry) });
    }
}
