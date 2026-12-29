using System.Security.Cryptography;
using System.Text.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Combat;

public sealed partial class CombatService
{
    internal static DeathPolicy DeathRules(CommunityRow season) =>
        season.DeathPolicyJson == null ? new() : JsonSerializer.Deserialize<DeathPolicy>(season.DeathPolicyJson)!;

    private static long Penalty(CombatSheetRow sheet, DateTimeOffset now) =>
        sheet.WeakUntil > now ? sheet.Weakness : 0;

    internal static void Survive(CombatSheetRow sheet, CommunityRow season, DateTimeOffset now)
    {
        ApiFault.Require(sheet.DeadUntil == null, 409, "dead", "Only resurrection can revive a dead character.");
        var rules = DeathRules(season);
        sheet.Weakness = checked(Penalty(sheet, now) + rules.Increment);
        sheet.WeakUntil = now.AddMinutes(rules.WeaknessMinutes);
        sheet.DeathSuccesses = sheet.DeathFailures = 0;
    }

    internal static void Revive(CombatSheetRow sheet, int constitution)
    {
        sheet.HitPoints = CharacterProgression.MaximumHp(sheet, constitution);
        sheet.AbilityPoints = CharacterProgression.MaximumAp(sheet);
        sheet.DeadUntil = sheet.WeakUntil = null;
        sheet.Weakness = sheet.DeathSuccesses = sheet.DeathFailures = 0;
        sheet.Version++;
    }

    private async Task<DeathState?> DeathView(CommunityRow season, CombatSheetRow sheet, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (sheet.HitPoints > 0 && !(sheet.WeakUntil > now)) return null;
        var penalty = Penalty(sheet, now);
        var room = sheet.HitPoints == 0 && sheet.DeadUntil == null
            ? await PlaySessionService.BattleFor(db, season.Id, sheet.CharacterId, ct) : null;
        var battle = room == null ? null : PlaySessionService.Turns(room);
        return new(DeathRules(season).BaseDc + penalty, sheet.DeathSuccesses, sheet.DeathFailures,
            sheet.DeadUntil, sheet.WeakUntil > now ? sheet.WeakUntil : null, penalty, room?.Id,
            battle?.Current.Player == sheet.CharacterId && !battle.Acted ? battle.TurnId : null);
    }

    private Task<IResult> DeathRoll(HttpContext h, Guid id, DeathSave body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.death_save", async (season, member, op) =>
        {
            var sheet = await SheetAsync(id, member.CharacterId, true, ct);
            CheckVersion(sheet, body.Version);
            ApiFault.Require(sheet.HitPoints == 0 && sheet.DeadUntil == null, 409, "not_downed", "Only downed characters can roll a death save.");
            var room = await PlaySessionService.BattleFor(db, id, member.CharacterId, ct);
            ApiFault.Require(body.SessionId == room?.Id && (room != null || body.TurnId == null),
                409, "turn_changed", "Refresh your actions before rolling.");
            var turn = room == null ? null : PlaySessionService.Turns(room);
            if (turn != null) PlaySessionService.CheckTurn(turn, body.TurnId, member.CharacterId);
            var rules = DeathRules(season);
            var dc = rules.BaseDc + Penalty(sheet, op.OccurredAt);
            var die = RandomNumberGenerator.GetInt32(1, 21);
            if (die == 1) sheet.DeathFailures += 2;
            else if (die == 20 || die >= dc) sheet.DeathSuccesses++;
            else sheet.DeathFailures++;
            var successes = sheet.DeathSuccesses;
            var failures = sheet.DeathFailures;
            var outcome = die == 1 ? "Two failures" : die >= dc ? "Success" : "Failure";
            if (die == 20 || successes >= 3)
            {
                Survive(sheet, season, op.OccurredAt);
                sheet.HitPoints = 1;
                outcome = die == 20 ? "Natural 20! Recovered 1 HP" : "Survived with 1 HP";
            }
            else if (failures >= 3)
            {
                sheet.DeadUntil = op.OccurredAt.AddMinutes(rules.DeathMinutes);
                outcome = "Dead";
            }
            sheet.Version++;
            op.Summary = $"Death save {die} vs DC {dc}. {outcome}.";
            if (room != null && turn != null)
            {
                await db.SaveChangesAsync(ct);
                await PlaySessionService.AdvanceTurn(db, this, room, turn, op.OccurredAt, ct);
            }
            return new DeathResult(die, dc, successes, failures, outcome, await ViewAsync(season, member, sheet, ct));
        }, ct);

    public async Task ReviveExpired(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var ids = await db.CombatSheets.Where(x => x.DeadUntil <= now &&
            db.Seasons.Any(s => s.Id == x.CommunityId && s.SeasonState == "active")).Select(x => x.CommunityId).Distinct().ToArrayAsync(ct);
        foreach (var id in ids)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await CommandStore.LockAsync(db, ["season:" + id], ct);
            if (!await db.Seasons.AnyAsync(s => s.Id == id && s.SeasonState == "active", ct)) continue;
            foreach (var sheet in await db.CombatSheets.Where(x => x.CommunityId == id && x.DeadUntil <= now).Take(100).ToArrayAsync(ct))
                Revive(sheet, await ConstitutionEffectAsync(id, sheet.CharacterId, ct));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
    }
}

public sealed class RevivalWorker(IServiceScopeFactory scopes, ILogger<RevivalWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<CombatService>().ReviveExpired(stoppingToken);
                await using var effects = scopes.CreateAsyncScope();
                await effects.ServiceProvider.GetRequiredService<CombatService>().TickEffects(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(ex, "Could not advance death or effect timers. Retrying.");
            }
        }
    }
}
