using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Roleplay;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Moodles;

public sealed class MoodleService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, CommandStore commands, TimeProvider time,
    ActiveEffectResolver resolver)
{
    public static MoodleEffect EnslavementEffect(string? json) =>
        Decode(json) ?? new("Enslaved", "An active ownership permit is in effect.", 200001, 90, true);

    public static MoodleEffect DownedEffect(string? json) =>
        Decode(json) ?? new("Downed", "Your character has 0 HP.", 200001, 90, true);

    public static MoodleEffect? Decode(string? json) => json == null ? null : JsonSerializer.Deserialize<MoodleEffect>(json);

    public static string? Encode(MoodleEffect? effect, bool ownership = false)
    {
        if (effect == null) return null;
        var nameError = PlainText.Error(effect.Name, 80);
        var descriptionError = PlainText.Error(effect.Description, 300, multiline: true, required: false);
        ApiFault.Require(nameError == null && descriptionError == null &&
            !effect.Name!.Contains('[') && !(effect.Description ?? "").Contains('[') &&
            effect.IconId is >= 200000 and <= 299999 && effect.DurationSeconds <= 86400 &&
            effect.DurationSeconds >= 15 && (!ownership || effect.Debuff),
            422, "invalid_moodle", "Enter plain effect text, a current status icon ID, and a supported duration.");
        return JsonSerializer.Serialize(effect with { Name = effect.Name.Trim(), Description = effect.Description ?? "" });
    }

    // Identical authored effects refresh a single ID for this character and season.
    // Different saved revisions can still supply their independent effect data.
    internal static Guid EffectId(Guid season, Guid actor, string kind, string source) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"AmorRP:{season:N}:{actor:N}:{kind}:{source}")).AsSpan(0, 16));

    internal static MoodleEffect WithPowerCount(MoodleEffect visual, int count)
    {
        var text = $"Buff Power: {count}";
        return visual with { Description = string.IsNullOrWhiteSpace(visual.Description) ? text : $"{visual.Description.TrimEnd()}\n\n{text}" };
    }

    public async Task<IResult> ReadAsync(HttpContext h, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var now = time.GetUtcNow();
        var season = await db.Seasons.AsNoTracking().SingleOrDefaultAsync(s => !s.Deleted && s.SeasonState == "active", ct);
        var grants = await Grants(actor, season, now, ct);
        h.Response.Headers.CacheControl = "no-store";
        return Results.Json(grants);
    }

    internal async Task<Dictionary<Guid, SessionMoodle[]>> SessionIcons(CommunityRow season, PlaySessionRow room,
        PlaySessionPlayer[] players, DateTimeOffset now, CancellationToken ct)
    {
        var result = new Dictionary<Guid, SessionMoodle[]>();
        var figures = PlaySessionService.ReadFigurines(room);
        var turns = PlaySessionService.Turns(room);
        foreach (var player in players.Where(p => !p.Invited))
        {
            var pawn = figures.FirstOrDefault(f => f.OwnerId == player.Id);
            var icons = (await Grants(player.Id, season, now, ct, room)).Active
                .Select(g => new SessionMoodle(g.Effect, g.ExpiresAt)).ToList();
            if (pawn != null) AddTurns(pawn.Id, icons);
            if (icons.Count > 0) result[player.Id] = icons.ToArray();
        }
        foreach (var pawn in figures.Where(f => f.Enemy != null))
        {
            var icons = (pawn.Effects ?? []).Where(e => e.ExpiresAt > now && e.Definition.Moodle != null)
                .Select(e => new SessionMoodle((e.Clock?.Project(e.Definition) ?? e.Definition).Moodle!, e.Clock is { Next: null } ? null : e.ExpiresAt)).ToList();
            AddTurns(pawn.Id, icons);
            if (icons.Count > 0) result[pawn.Id] = icons.ToArray();
        }
        return result;

        void AddTurns(Guid id, List<SessionMoodle> icons)
        {
            var unit = turns?.Order.FirstOrDefault(u => u.Pawn == id);
            icons.AddRange(ActiveEffectResolver.TurnIcons(unit).Select(turn => turn.Icon));
        }
    }

    private async Task<MoodleGrants> Grants(Guid actor, CommunityRow? season, DateTimeOffset now, CancellationToken ct,
        PlaySessionRow? room = null)
    {
        var statuses = await db.StatusGrants.AsNoTracking()
            .Where(x => x.CharacterId == actor && x.ExpiresAt > now).ToArrayAsync(ct);
        var permits = await db.OwnershipPermits.AsNoTracking().Where(x => x.CharacterId == actor).ToArrayAsync(ct);
        var active = new List<MoodleGrant>();
        var remove = new List<Guid>();
        if (season != null)
        {
            var resolved = await resolver.ReadAsync(season.Id, actor, now, ct, room, statuses);
            active.AddRange(resolved.Effects.Select(effect => effect.Moodle()).OfType<MoodleGrant>());
            // SessionIcons adds turn counts separately for players and enemies.
            if (room == null)
                foreach (var turn in ActiveEffectResolver.TurnIcons(resolved.Unit))
                    active.Add(new(EffectId(season.Id, actor, turn.Kind, turn.Source.ToString("N")), turn.Icon.Effect, null, turn.Icon.Turns ?? 1));
        }
        var activeIds = active.Select(g => g.Id).ToHashSet();
        remove.AddRange(statuses.Where(row => !activeIds.Contains(row.Id)).Select(row => row.Id));
        var ownershipEffect = EnslavementEffect(season?.OwnershipEffectJson);
        foreach (var permit in permits)
        {
            var id = EffectId(permit.CommunityId, actor, "ownership", permit.Id.ToString("N"));
            if (permit.CommunityId == season?.Id && permit.ReleasedAt == null)
                active.Add(new(id, ownershipEffect, null));
            else remove.Add(id);
        }
        var rules = season == null ? null : Combat.CombatService.DeathRules(season);
        var downedEffect = DownedEffect(season?.DownedEffectJson);
        var combatStates = await db.CombatSheets.AsNoTracking().Where(x => x.CharacterId == actor)
            .Select(x => new { x.CommunityId, x.HitPoints, x.DeadUntil, x.WeakUntil, x.Weakness }).ToArrayAsync(ct);
        foreach (var state in combatStates)
        {
            var id = EffectId(state.CommunityId, actor, "combat", "downed");
            var dead = EffectId(state.CommunityId, actor, "combat", "dead");
            var weak = EffectId(state.CommunityId, actor, "combat", "weakness");
            if (rules?.ShowDead == true && state.CommunityId == season?.Id && state.DeadUntil > now)
                active.Add(new(dead, rules.DeadMoodle(), state.DeadUntil));
            else remove.Add(dead);
            if (rules?.ShowWeakness == true && state.CommunityId == season?.Id && !state.DeadUntil.HasValue && state.WeakUntil > now)
                active.Add(new(weak, rules.WeaknessMoodle(state.Weakness), state.WeakUntil));
            else remove.Add(weak);
            if (rules?.ShowDowned == true && state.CommunityId == season?.Id && state.HitPoints == 0 && !state.DeadUntil.HasValue)
                active.Add(new(id, downedEffect, null));
            else remove.Add(id);
        }
        return new MoodleGrants(active.ToArray(), remove.ToArray(), now);
    }

    public async Task<IResult> PolicyAsync(HttpContext h, Guid id, OwnershipEffectPolicy? edit, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        if (edit == null)
        {
            var (season, _) = await seasons.RequireAsync(id, actor, ct);
            SeasonAccess.Owner(season, actor);
            return Results.Json(new OwnershipEffectPolicy(season.OwnershipEffectVersion, EnslavementEffect(season.OwnershipEffectJson)));
        }

        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + id], ct);
        var (editing, _) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Owner(editing, actor);
        var replay = await commands.ReplayAsync(h, scope, edit, ct);
        if (replay != null) return commands.Replay(replay);
        ApiFault.Require(edit.Version == editing.OwnershipEffectVersion, 409, "ownership_effect_changed", "Reload the ownership effect before saving.");
        editing.OwnershipEffectJson = Encode(edit.Effect ?? EnslavementEffect(null), ownership: true);
        editing.OwnershipEffectVersion++;
        var op = commands.New(h, scope, edit, actor, id, "moodle.ownership_policy");
        op.Summary = "Updated the ownership permit effect.";
        var result = await commands.SaveAsync(h, op, new CommandResult<OwnershipEffectPolicy>(op.Id,
            new(editing.OwnershipEffectVersion, EnslavementEffect(editing.OwnershipEffectJson))), ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
