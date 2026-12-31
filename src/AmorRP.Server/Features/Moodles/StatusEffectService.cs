using System.Text.Json;
using AmorRP.Server.Features.Combat;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Moodles;

public sealed class StatusEffectService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, CommandStore commands, TimeProvider time,
    AmorRP.Server.Features.Combat.CharacterProgression progression, ActiveEffectResolver resolver, IServiceProvider services)
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v2/seasons/{seasonId}/status-effects", (HttpContext h, Guid seasonId, StatusEffectService service, CancellationToken ct) =>
            service.ReadAsync(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/status-effects/{effectId}", (HttpContext h, Guid seasonId, Guid effectId, StatusEffect body, StatusEffectService service, CancellationToken ct) =>
            service.SaveAsync(h, seasonId, effectId, body, ct));
        app.MapDelete("/api/v2/seasons/{seasonId}/status-effects/{effectId}", (HttpContext h, Guid seasonId, Guid effectId, StatusEffectService service, CancellationToken ct) =>
            service.ChangeSavedAsync(h, seasonId, effectId, SavedAction.Delete, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/status-effects/{effectId}/self-test", (HttpContext h, Guid seasonId, Guid effectId, StatusEffectService service, CancellationToken ct) =>
            service.ChangeSavedAsync(h, seasonId, effectId, SavedAction.Test, ct));
        app.MapDelete("/api/v2/seasons/{seasonId}/status-effects/{effectId}/self-test", (HttpContext h, Guid seasonId, Guid effectId, StatusEffectService service, CancellationToken ct) =>
            service.ChangeSavedAsync(h, seasonId, effectId, SavedAction.Clear, ct));
    }

    internal static StatusEffect? Decode(string? json) => json == null ? null : JsonSerializer.Deserialize<StatusEffect>(json);
    internal static string Encode(StatusEffect effect) => JsonSerializer.Serialize(effect);

    private async Task<IResult> ReadAsync(HttpContext http, Guid season, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(http, ct)).CharacterId;
        await seasons.RequireAsync(season, actor, ct);
        var latest = await db.StatusEffectRevisions.AsNoTracking().Where(row => row.CommunityId == season)
            .GroupBy(row => row.Id).Select(group => group.OrderByDescending(row => row.Revision).First()).ToArrayAsync(ct);
        return Results.Json(latest.Where(row => !row.Retired).Select(row => Decode(row.EffectJson)!).OrderBy(effect => effect.Name, StringComparer.OrdinalIgnoreCase));
    }

    private async Task<IResult> SaveAsync(HttpContext http, Guid seasonId, Guid id, StatusEffect body, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(http, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + seasonId], ct);
        var (season, editor) = await seasons.RequireAsync(seasonId, actor, ct);
        SeasonAccess.Action(season, editor, "effects.edit");
        var replay = await commands.ReplayAsync(http, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        ApiFault.Require(id != Guid.Empty && id == body.Id && PlainText.Error(body.Name, 80) == null &&
            EffectCompatibility.IsKnown(body.Modifier) && ValidEffect(body), 422, "invalid_status_effect", "Enter valid settings for the selected effect type.");
        if (body.Proximity is { } rule)
        {
            ApiFault.Require(rule.GroupId is { } groupId
                    ? await db.Groups.AnyAsync(group => group.Id == groupId && group.CommunityId == seasonId && !group.Deleted, ct)
                    : SeasonClassService.Classes(season).Any(entry => entry.Id == rule.ClassId),
                422, "invalid_proximity_source", "Choose an existing group or class from this season.");
            if (rule.SelfEffect is { } self)
                ApiFault.Require(self.Id != id && (await FindAsync(seasonId, self, ct)) is { } bearer && bearer.Supports(EffectUse.AuraBearer),
                    422, "invalid_aura_self_effect", "Choose a saved, timed effect for the aura bearer.");
        }
        if (body.Dispel?.EffectId is { } target)
            ApiFault.Require(target != id && await LatestAsync(seasonId, target, ct) is { Retired: false } saved
                && Decode(saved.EffectJson)?.Supports(EffectUse.DispelTarget) == true, 422, "invalid_dispel_target", "Choose an active buff or debuff from this season.");
        if (body.OnKill is { } outcomes)
            foreach (var outcome in outcomes)
                ApiFault.Require(outcome.Id != id && (await FindAsync(seasonId, outcome, ct))?.Supports(EffectUse.OnKill) == true,
                    422, "invalid_on_kill_effect", "Choose saved effects that can apply to the attacker on a kill.");
        var previous = await LatestAsync(seasonId, id, ct);
        var current = previous?.Revision ?? 0;
        ApiFault.Require(previous?.Retired != true, 409, "status_effect_deleted", "This effect has been deleted.");
        ApiFault.Require(body.Revision == current, 409, "status_effect_changed", "Reload the status effect before saving.");
        if (current == 0)
        {
            var count = await db.StatusEffectRevisions.Where(row => row.CommunityId == seasonId)
                .GroupBy(row => row.Id).Select(group => group.OrderByDescending(row => row.Revision).First())
                .ToArrayAsync(ct);
            ApiFault.Require(count.Count(row => !row.Retired) < 256, 409, "status_library_full", "The season has reached its status effect limit.");
        }
        var visual = body.Moodle == null ? null : body.Moodle with { DurationSeconds = body.Modifier == "dot" && body.Stacks == null ? 60 : body.DurationSeconds };
        var updated = body with { Revision = current + 1, Name = body.Name.Trim(), Moodle = MoodleService.Decode(MoodleService.Encode(visual)) };
        db.StatusEffectRevisions.Add(new() { CommunityId = seasonId, Id = id, Revision = updated.Revision, EffectJson = Encode(updated) });
        var op = commands.New(http, scope, body, actor, seasonId, "status_effect.save");
        op.Summary = "Saved status effect " + updated.Name + ".";
        var result = await commands.SaveAsync(http, op, new CommandResult<StatusEffect>(op.Id, updated), ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private Task<StatusEffectRevisionRow?> LatestAsync(Guid season, Guid id, CancellationToken ct) =>
        db.StatusEffectRevisions.Where(row => row.CommunityId == season && row.Id == id)
            .OrderByDescending(row => row.Revision).FirstOrDefaultAsync(ct);

    private enum SavedAction { Delete, Test, Clear }

    private async Task<IResult> ChangeSavedAsync(HttpContext http, Guid seasonId, Guid id, SavedAction action, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(http, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + seasonId], ct);
        var (season, editor) = await seasons.RequireAsync(seasonId, actor, ct);
        SeasonAccess.Action(season, editor, "effects.edit");
        var replay = await commands.ReplayAsync(http, scope, null, ct);
        if (replay != null) return commands.Replay(replay);
        var row = await LatestAsync(seasonId, id, ct);
        ApiFault.Require(row is { Retired: false }, 404, "unknown_status_effect", "Choose a saved status effect from this season.");
        CommandStore.Match(http, CommandStore.ETag("status-effect", id, row!.Revision));
        var effect = Decode(row.EffectJson)!;
        var operation = action switch
        {
            SavedAction.Test => "status_effect.test",
            SavedAction.Clear => "status_effect.clear",
            SavedAction.Delete => "status_effect.delete",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var op = commands.New(http, scope, null, actor, seasonId, operation);
        if (action != SavedAction.Delete)
            ApiFault.Require(season.SeasonState == "active", 409, "status_effect_test_inactive", "Select the active season to test the effect.");
        Guid PreviewId(string kind) => MoodleService.EffectId(seasonId, actor, kind, id.ToString("N"));
        if (action == SavedAction.Clear)
        {
            // Self-tests share the normal grant and encounter slots. Use the same targeted
            // dispel path so removing a test stops its mechanics as well as its icon.
            if (effect.Proximity == null)
            {
                var clear = new StatusEffect(Guid.NewGuid(), 0, "Remove from self", 0, "dispel", 0, null, null,
                    Dispel: new("specific", id));
                await ApplyAsync(seasonId, actor, clear, ct);
            }
            else
            {
                var now = time.GetUtcNow();
                await DispelAsync(seasonId, actor, new("specific", PreviewId("proximity-test")), now, ct);
                await DispelAsync(seasonId, actor, new("specific", PreviewId("aura-bearer-test")), now, ct);
            }
            op.SubjectCharacterId = actor;
            op.Summary = $"Cleared {effect.Name} from self.";
        }
        else if (action == SavedAction.Test)
        {
            var preview = effect.Proximity == null ? effect : effect with
            {
                Id = PreviewId("proximity-test"),
                Name = $"Preview: {effect.Name}", DurationSeconds = 30, Proximity = null,
                Moodle = effect.Moodle is { } visual && effect.Proximity.Mode == "pack"
                    ? MoodleService.WithPowerCount(visual, 1) : effect.Moodle
            };
            var applied = await ApplyAsync(seasonId, actor, preview, ct);
            RequireApplied(applied.Applied);
            if (effect.Proximity?.SelfEffect is { } self
                && await FindAsync(seasonId, self, ct) is { } personal && personal.Supports(EffectUse.AuraBearer))
            {
                var bearer = personal with
                {
                    Id = PreviewId("aura-bearer-test"),
                    Name = $"Preview: {personal.Name}", DurationSeconds = 30
                };
                RequireApplied((await ApplyAsync(seasonId, actor, bearer, ct)).Applied);
            }
            op.SubjectCharacterId = actor;
            op.Summary = applied.Message ?? (effect.Proximity == null ? $"Applied {effect.Name} to self for testing."
                : $"Previewed one stack of {effect.Name} for 30 seconds.");
        }
        else
        {
            // Keep the immutable revisions referenced by existing spells, recipes and grants.
            row.Retired = true;
            op.Summary = $"Deleted {effect.Name} from the status effect list.";
        }
        var result = await commands.SaveAsync(http, op, new CommandResult<StatusEffect>(op.Id, effect), ct);
        await tx.CommitAsync(ct);
        return result;
    }

    internal static void RequireApplied(bool applied) =>
        ApiFault.Require(applied, 409, "different_status_revision_active",
            "A different revision of this effect is already active. Wait for it to expire and try again.");

    private static bool ValidEffect(StatusEffect effect)
    {
        if (effect.Stacks != null && !effect.Stacks.ValidFor(effect)) return false;
        if (effect.Modifier is "damage" or "dot")
            return effect.Damage is { Count: >= 0 and <= 20, Sides: >= 1 and <= 200 } roll
                && (effect.Modifier == "dot" ? roll.Turns is >= 1 and <= 50 : roll.Turns == 0)
                && effect.Amount is >= 0 and <= 10000 && effect.Amount + roll.Count > 0
                && (effect.DurationSeconds == 0 || effect.Stacks != null) && effect.Proximity == null && (effect.Modifier == "dot" || effect.Moodle == null)
                && effect.Dispel == null && effect.OnKill == null && effect.Resource == null && effect.Ability == null;
        if (effect.Damage != null) return false;
        if (effect.Modifier == StatusEffect.KillTrigger)
            return effect.DurationSeconds is >= 15 and <= 86400 && effect.Amount == 0 && effect.Ability == null
                && effect.Resource == null && !effect.RestoreFull && !effect.AllowOverflow && effect.Dispel == null && effect.Proximity == null
                && effect.OnKill is { Length: >= 1 and <= StatusEffect.MaximumKillEffects } outcomes
                && outcomes.All(x => x is { Revision: > 0 } && x.Id != Guid.Empty)
                && outcomes.Select(x => x.Id).Distinct().Count() == outcomes.Length;
        if (effect.OnKill != null) return false;
        if (effect.Modifier == StatusEffect.Resurrection)
            return effect.DurationSeconds == 0 && effect.Amount == 0 && effect.Ability == null && effect.Resource == null
                && !effect.RestoreFull && !effect.AllowOverflow && effect.Dispel == null && effect.Proximity == null && effect.Moodle == null;
        if (effect.Proximity is { } rule)
            return (rule.Mode is "pack" or "aura") && (rule.GroupId.HasValue != rule.ClassId.HasValue)
                && rule.Radius is >= 1 and <= StatusProximity.MaximumRadius
                && rule.MaximumStacks is >= 1 and <= StatusProximity.StackLimit
                && (rule.Mode == "pack" ? rule.SelfEffect == null : rule.MaximumStacks == 1)
                && (effect.DurationSeconds is >= 15 and <= 86400 || !rule.OnUse && effect.DurationSeconds == 0 && effect.Moodle == null)
                && effect.Supports(EffectUse.Proximity) && effect.Resource == null
                && !effect.RestoreFull && !effect.AllowOverflow && effect.Dispel == null
                && ValidModifier(effect);
        if (effect.Modifier is "upgrade" or "recover")
            return effect.DurationSeconds == 0 && effect.Moodle == null && effect.Dispel == null && effect.Ability == null
                && (effect.RestoreFull ? effect.Modifier == "recover" && effect.Amount == 0 : effect.Amount is >= 1 and <= ProgressionRules.MaximumUpgradeAmount)
                && (effect.Modifier == "upgrade" ? !effect.AllowOverflow && ProgressionRules.IsUpgradeTarget(effect.Resource)
                    : (!effect.RestoreFull || !effect.AllowOverflow) && effect.Resource != null && ProgressionRules.RecoveryResources.Contains(effect.Resource));
        if (effect.Resource != null || effect.RestoreFull || effect.AllowOverflow) return false;
        if (effect.Modifier == StatusEffect.ArmorHp)
            return effect.DurationSeconds is >= 15 and <= 86400 && effect.Amount is >= 1 and <= ArmorProtection.MaximumLayer
                && effect.Ability == null && effect.Dispel == null;
        if (effect.Modifier == "dispel")
            return effect.Amount == 0 && effect.Ability == null && effect.DurationSeconds == 0 && effect.Moodle == null
                && effect.Dispel is { } dispel && (dispel.Kind switch
                {
                    "buffs" or "debuffs" => dispel.EffectId == null,
                    "specific" => dispel.EffectId is { } target && target != Guid.Empty,
                    _ => false
                });
        return effect.Dispel == null && effect.DurationSeconds is >= 15 and <= 86400 && ValidModifier(effect);
    }

    private static bool ValidModifier(StatusEffect effect) => effect.Modifier switch
    {
        StatusEffect.Stun => effect.Amount is >= 1 and <= 10 && effect.Ability == null && effect.Proximity == null,
        "display" => effect.Amount == 0 && effect.Ability == null && effect.Moodle != null,
        "ac" or "attack" => effect.Amount is >= -10 and <= 10 and not 0 && effect.Ability == null,
        "check" or "stat" => effect.Amount is >= -10 and <= 10 and not 0 && CombatRules.Abilities.Contains(effect.Ability!),
        "hunting-risk" => effect.Amount is >= -100 and <= 100 and not 0 && effect.Ability == null,
        _ => false
    };

    internal async Task<StatusEffect?> FindAsync(Guid season, StatusEffectReference? reference, CancellationToken ct, bool allowDelivery = false)
    {
        if (reference == null) return null;
        var json = await db.StatusEffectRevisions.AsNoTracking()
            .Where(row => row.CommunityId == season && row.Id == reference.Id && row.Revision == reference.Revision)
            .Select(row => row.EffectJson).SingleOrDefaultAsync(ct);
        ApiFault.Require(json != null, 422, "unknown_status_effect", "Choose a saved status effect from this season.");
        var effect = Decode(json)!;
        if (reference.Delivery is not { } rule) return effect;
        ApiFault.Require(allowDelivery && effect.Supports(EffectUse.Proximity) && rule.OnUse &&
            rule.SelfEffect?.Delivery == null && ValidEffect(effect with { Proximity = rule, Stacks = null }),
            422, "invalid_delivery", "Choose a compatible proximity modifier and source.");
        var validSource = rule.GroupId is { } group
            ? await db.Groups.AnyAsync(g => g.Id == group && g.CommunityId == season && !g.Deleted, ct)
            : SeasonClassService.Classes((await db.Seasons.FindAsync([season], ct))!).Any(c => c.Id == rule.ClassId);
        ApiFault.Require(validSource, 422, "invalid_proximity_source", "Choose an existing group or class.");
        if (rule.SelfEffect is { } self)
            ApiFault.Require(self.Id != effect.Id && (await FindAsync(season, self, ct))?.Supports(EffectUse.AuraBearer) == true,
                422, "invalid_aura_self_effect", "Choose a valid effect for the bearer.");
        return effect with { Proximity = rule, Stacks = null };
    }

    internal async Task<(bool Applied, string? Message)> ApplyAsync(Guid season, Guid character, StatusEffect effect, CancellationToken ct)
    {
        if (effect.Modifier == StatusEffect.Resurrection)
        {
            var sheet = await CharacterProgression.SheetAsync(db, season, character, false, ct);
            ApiFault.Require(sheet.DeadUntil.HasValue, 409, "not_dead", "Resurrection requires a dead character.");
            CombatService.Revive(sheet, await ModifierAsync(season, character, "stat", ct, "CON"));
            return (true, "Resurrected with full HP and AP.");
        }
        if (effect.Modifier is "upgrade" or "recover")
        {
            var constitution = effect is { Modifier: "recover", Resource: ProgressionRules.Health }
                ? await ModifierAsync(season, character, "stat", ct, "CON") : 0;
            return (true, await progression.ApplyInstantAsync(season, character, effect, ct, constitution));
        }
        var now = time.GetUtcNow();
        if (effect.Modifier == "damage")
        {
            var lost = await services.GetRequiredService<CombatService>().EffectDamageAsync(season, character, effect, ct);
            return (true, $"{effect.Name} · {lost} HP lost");
        }
        if (effect.Stacks == null && (effect.Modifier is StatusEffect.Stun or "dot" || effect.Dispel != null)
            && await PlaySessionService.BattleFor(db, season, character, ct) is { } room)
        {
            var pawn = PlaySessionService.Turns(room)!.Order.Single(unit => unit.Player == character).Pawn;
            PlaySessionService.UpdateStun(room, pawn, effect);
            if (effect.Modifier == "dot") return (true, $"{effect.Name} · {effect.Damage!.Turns} turns");
            if (effect.Modifier == StatusEffect.Stun) return (true, $"Stunned for {effect.Amount} turn(s)");
        }
        ApiFault.Require(effect.Modifier != "dot" || effect.Stacks != null, 409, "session_only", "Turn damage requires an active encounter.");
        if (effect.Dispel is { } dispel)
            return (true, await DispelAsync(season, character, dispel, now, ct));
        var current = db.StatusGrants.Local.FirstOrDefault(row => row.CommunityId == season
            && row.CharacterId == character && row.StatusEffectId == effect.Id)
            ?? await db.StatusGrants.SingleOrDefaultAsync(row => row.CommunityId == season
            && row.CharacterId == character && row.StatusEffectId == effect.Id, ct);
        var clocked = effect.Stacks != null && effect.Proximity == null;
        var fighting = (clocked || current != null && GrantClock.Read(current) != null)
            && await PlaySessionService.BattleFor(db, season, character, ct) != null;
        if (current != null && GrantClock.Read(current) != null)
            await services.GetRequiredService<CombatService>().AdvanceGrant(current, fighting, false, now, ct);
        if (current != null && current.ExpiresAt > now && Decode(current.EffectJson)!.Revision != effect.Revision)
            return (false, null);
        if (current == null)
        {
            current = new() { CommunityId = season, CharacterId = character, StatusEffectId = effect.Id,
                Id = MoodleService.EffectId(season, character, "status-effect", effect.Id.ToString("N")) };
            db.StatusGrants.Add(current);
        }
        if (clocked)
        {
            var clock = EffectClock.Apply(effect, GrantClock.Read(current), now, fighting);
            GrantClock.Write(current, effect, clock, now);
            return (true, $"{effect.Name} · {clock.Remaining} remaining · power {clock.Power}");
        }
        current.EffectJson = Encode(effect);
        current.ExpiresAt = now.AddSeconds(effect.DurationSeconds > 0 ? effect.DurationSeconds : StatusProximity.DefaultDuration);
        current.ArmorPoints = effect.Modifier == StatusEffect.ArmorHp ? effect.Amount : null;
        return (true, effect.Proximity == null ? null : $"{effect.Name} activated for nearby players in a shared Session");
    }

    internal async Task<(int Points, int Maximum)> SpellArmorAsync(Guid season, Guid character, CancellationToken ct)
    {
        var grants = await ReadGrantsAsync(season, [character], time.GetUtcNow(), ct);
        var armor = grants.Where(row => row.ArmorPoints > 0).ToArray();
        return (armor.Sum(row => row.ArmorPoints!.Value), armor.Sum(row => Decode(row.EffectJson)!.Amount));
    }

    internal async Task<int> AbsorbSpellArmorAsync(Guid season, Guid character, int damage, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await db.StatusGrants.Where(row => row.CommunityId == season && row.CharacterId == character
            && row.ExpiresAt > now && row.ArmorPoints > 0).LoadAsync(ct);
        var remaining = damage;
        foreach (var pool in db.StatusGrants.Local.Where(row => row.CommunityId == season && row.CharacterId == character
                     && row.ExpiresAt > now && row.ArmorPoints > 0).OrderBy(row => row.ExpiresAt).ThenBy(row => row.Id))
        {
            var absorbed = Math.Min(remaining, pool.ArmorPoints!.Value);
            remaining -= absorbed;
            pool.ArmorPoints -= absorbed;
            if (pool.ArmorPoints == 0) pool.ExpiresAt = now;
            if (remaining == 0) break;
        }
        return damage - remaining;
    }

    internal async Task<string?> TriggerOnKillAsync(Guid season, Guid character, CancellationToken ct)
    {
        var active = await ReadGrantsAsync(season, [character], time.GetUtcNow(), ct);
        var outcomes = new List<string>();
        foreach (var grant in active.OrderBy(row => row.ExpiresAt).ThenBy(row => row.Id))
        {
            if (Decode(grant.EffectJson) is not { Modifier: StatusEffect.KillTrigger, OnKill: { } children }) continue;
            foreach (var child in children)
            {
                if (await FindAsync(season, child, ct) is not { } effect) continue;
                var outcome = await ApplyAsync(season, character, effect, ct);
                if (outcome.Applied) outcomes.Add(outcome.Message ?? effect.Name);
            }
        }
        return outcomes.Count == 0 ? null : "On kill · " + string.Join(", ", outcomes);
    }

    private async Task<string> DispelAsync(Guid season, Guid character, StatusDispel dispel, DateTimeOffset now, CancellationToken ct)
    {
        await db.StatusGrants.Where(row => row.CommunityId == season && row.CharacterId == character && row.ExpiresAt > now).LoadAsync(ct);
        var removed = new List<string>();
        foreach (var grant in db.StatusGrants.Local.Where(row => row.CommunityId == season && row.CharacterId == character && row.ExpiresAt > now))
        {
            var active = Decode(grant.EffectJson)!;
            var debuff = active.Modifier is StatusEffect.Stun or "dot" || (active.Modifier == "hunting-risk" ? active.Amount > 0
                : active.Amount < 0 || active.Amount == 0 && active.Moodle?.Debuff == true);
            if (dispel.Kind == "specific" ? active.Id != dispel.EffectId : debuff != (dispel.Kind == "debuffs")) continue;
            grant.ExpiresAt = now;
            if (active.Stacks != null) grant.EffectJson = Encode(active);
            removed.Add(active.Name);
        }
        return removed.Count == 0 ? "No matching effects to dispel" : "Dispelled " + string.Join(", ", removed.Order(StringComparer.OrdinalIgnoreCase));
    }

    internal async Task<AmorRP.Contracts.Combat.ActiveCombatEffect[]> ActiveModifiersAsync(Guid season, Guid character, CancellationToken ct)
    {
        var active = await resolver.ReadAsync(season, character, time.GetUtcNow(), ct);
        return active.Effects.Select(effect => effect.Modifier()).OfType<ActiveCombatEffect>().ToArray();
    }

    internal static async Task<StatusEffectGrantRow[]> ReadGrantsAsync(AmorDbContext db, Guid season, Guid[] characters, DateTimeOffset now, CancellationToken ct)
    {
        var saved = await db.StatusGrants.AsNoTracking().Where(row => row.CommunityId == season
            && characters.Contains(row.CharacterId) && row.ExpiresAt > now).ToArrayAsync(ct);
        var pending = db.ChangeTracker.Entries<StatusEffectGrantRow>().Where(entry => entry.State is EntityState.Added or EntityState.Modified
            && entry.Entity.CommunityId == season && characters.Contains(entry.Entity.CharacterId)).Select(entry => entry.Entity)
            .ToDictionary(row => row.Id);
        return saved.Where(row => !pending.ContainsKey(row.Id)).Concat(pending.Values.Where(row => row.ExpiresAt > now)).ToArray();
    }

    private Task<StatusEffectGrantRow[]> ReadGrantsAsync(Guid season, Guid[] characters, DateTimeOffset now, CancellationToken ct) =>
        ReadGrantsAsync(db, season, characters, now, ct);

    internal async Task<int> ModifierAsync(Guid season, Guid character, string modifier, CancellationToken ct, string? ability = null) =>
        ProgressionRules.StatusTotal((await ActiveModifiersAsync(season, character, ct))
            .Where(effect => effect.Kind == modifier && effect.Ability == ability).Select(effect => effect.Amount));
}
