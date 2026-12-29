using System.Security.Cryptography;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Combat;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Combat;

public sealed partial class CombatService
{
    private static void RequireRange(PlaySessionRow room, Guid actor, Guid? player, Guid? enemy, int range)
    {
        var figures = PlaySessionService.ReadFigurines(room);
        var from = figures.FirstOrDefault(p => p.OwnerId == actor);
        var to = figures.FirstOrDefault(p => enemy.HasValue ? p.Id == enemy : p.OwnerId == player);
        ApiFault.Require(from != null && to != null && (range == 0 || SessionGrid.Distance(from.Index, to.Index, room.GridSize) <= range),
            422, "out_of_range", "Place both pawns within range.");
    }

    internal async Task<int> InitiativeModifier(Guid season, Guid id, CancellationToken ct) =>
        Modifier(await SheetAsync(season, id, false, ct), "DEX", await effects.ActiveModifiersAsync(season, id, ct));

    internal async Task<(int[], int)> SessionStats(Guid season, Guid id, CancellationToken ct)
    {
        var sheet = await SheetAsync(season, id, false, ct);
        var active = await effects.ActiveModifiersAsync(season, id, ct);
        var scores = CombatRules.Abilities.Select((ability, i) => ProgressionRules.EffectiveScore(
            CharacterProgression.Score(sheet, i), EffectTotal(active, "stat", ability))).ToArray();
        return (scores, ArmorClass(sheet, await GearAsync(sheet, sheet.ArmorId, "armor", ct),
            await GearAsync(sheet, sheet.OffHandId, "shield", ct), active));
    }

    internal async Task<(int LibraryVersion, CombatSkill[] Skills, CombatAttackProfile Attack, bool CanAct, int AbilityPoints, Holding?[] Potions)> SessionActionsAsync(
        CommunityRow season, MembershipRow member, CancellationToken ct)
    {
        var sheet = await SheetAsync(season.Id, member.CharacterId, false, ct);
        var weapon = await GearAsync(sheet, sheet.WeaponId, "weapon", ct);
        var library = Library(season);
        return (library.Version, await GrantedActionsAsync(season, member, sheet, library, ct), await AttackProfileAsync(season, member, sheet, weapon, ct),
            !member.CombatRestricted && sheet.HitPoints > 0, sheet.AbilityPoints,
            await EquippedPotionsAsync(sheet, Seasons.SeasonClassService.PotionCapacity(season, member), ct));
    }

    private async Task<SessionEnemy?> GetSessionTargetAsync(CommunityRow season, Guid actor, Guid? roomId, Guid? playerId, Guid? enemyId, CancellationToken ct)
    {
        ApiFault.Require(!enemyId.HasValue || roomId.HasValue && !playerId.HasValue,
            422, "invalid_target", "Choose one target in the session.");
        if (roomId is not { } id) return null;
        ApiFault.Require(season.SeasonState == "active", 409, "season_inactive", "An active season is required.");
        var joined = db.PlaySessionPlayers.Where(row => row.SeasonId == season.Id && row.SessionId == id && row.JoinedAt.HasValue);
        ApiFault.Require(await joined.AnyAsync(row => row.CharacterId == actor, ct), 403, "session_membership_required", "Join this session first.");
        if (playerId is { } player)
            ApiFault.Require(await joined.AnyAsync(row => row.CharacterId == player, ct), 422, "invalid_target", "Choose a player in this session.");
        if (enemyId is not { } enemy) return null;
        var room = await db.PlaySessions.FindAsync([season.Id, id], ct);
        return new(room!, PlaySessionService.RequireEnemy(room!, enemy), time.GetUtcNow());
    }

    internal static CombatSkill[] EnemyActions(CommunityRow season, EnemyDesign? design)
    {
        if (design?.SkillIds is not { Length: > 0 } ids) return [];
        var approved = Enemies(season).Entries.FirstOrDefault(e => e.Id == design.Id && e.Enabled);
        if (approved?.SkillIds == null || approved.WeaponType != design.WeaponType) return [];
        return Library(season).Skills.Where(s => !s.AlwaysActive && ids.Contains(s.Id) && approved.SkillIds.Contains(s.Id)
            && s.Effects.Where(e => e.Kind == "weapon").All(e => e.WeaponTypes!.Contains(design.WeaponType))).ToArray();
    }

    internal async Task<List<SkillResult>> CastEnemyAsync(CommunityRow season, PlaySessionRow room, PlaySessionEnemyAttack cast,
        OperationRow receipt, Dictionary<Guid, CharacterVitals> health, CancellationToken ct)
    {
        var source = PlaySessionService.RequireEnemy(room, cast.AttackerId);
        var monster = new SessionEnemy(room, source, receipt.OccurredAt);
        var skill = EnemyActions(season, source.Design).FirstOrDefault(s => s.Id == cast.SkillId);
        ApiFault.Require(skill != null && season.SkillLibraryVersion == cast.LibraryVersion, 409, "ability_changed", "Review this enemy’s abilities.");
        ApiFault.Require(monster.Stats.HitPoints > 0 && monster.Modifier(StatusEffect.Stun) == 0,
            409, "cannot_act", "This enemy cannot act.");
        var pawns = PlaySessionService.ReadFigurines(room).Where(p => p.OwnerId is { } player
            ? health.TryGetValue(player, out var vitals) && vitals.HitPoints > 0 : p.Enemy?.HitPoints > 0).ToArray();
        bool Reach(int index) => skill!.Range == 0 || SessionGrid.Distance(source.Index, index, room.GridSize) <= skill.Range;
        PlaySessionFigurine[] targets;
        if (skill!.Pattern != null || skill.Radius > 0)
        {
            ApiFault.Require(cast.Center is >= 0 && cast.Center < room.GridSize * room.GridRows && Reach(cast.Center.Value),
                422, "out_of_range", "Choose a cell within range.");
            targets = SessionGrid.AimedTargets(pawns, room.GridSize, source.Index, cast.Center!.Value, skill, true);
            ApiFault.Require(targets.Length > 0 && cast.Preview != null && targets.Select(p => p.Id).SequenceEqual(cast.Preview),
                409, "preview_changed", "Review the highlighted targets again.");
        }
        else if (skill.Target == "self") targets = [source];
        else
        {
            targets = pawns.Where(p => p.Id != source.Id && Reach(p.Index) &&
                (cast.PlayerId != null ? p.OwnerId == cast.PlayerId : p.Enemy != null && p.Id == cast.EnemyId)).ToArray();
            ApiFault.Require(targets.Length == 1, 422, "invalid_target", "Choose a living target within range.");
        }
        var results = new List<SkillResult>();
        foreach (var pawn in targets)
        {
            var member = pawn.OwnerId is { } owner ? await seasons.TargetAsync(season.Id, owner, true, ct) : null;
            var sheet = member == null ? null : await SheetAsync(season.Id, member.CharacterId, false, ct);
            var enemy = member == null ? new SessionEnemy(room, PlaySessionService.RequireEnemy(room, pawn.Id), receipt.OccurredAt) : null;
            results.Add(await ResolveSkillAsync(season, receipt, skill, enemy, member, sheet, ct, monster: monster, design: source.Design));
        }
        if (results.Count > 1) receipt.SubjectCharacterId = null;
        receipt.Summary = $"{monster.Stats.Name} used {skill.Name} on {results.Count} targets.";
        return results;
    }

    internal async Task<(CombatHit Hit, PlaySessionEnemyAttack Attack)> EnemyAttackAsync(CommunityRow season, PlaySessionRow room,
        PlaySessionPlayerRow[] roster, PlaySessionEnemyAttack? action, OperationRow operation, CancellationToken ct)
    {
        if (action is not { ToHit.IsValid: true, Damage.IsValid: true } attack || attack.PlayerId.HasValue == attack.EnemyId.HasValue)
            throw new ApiFault(422, "invalid_enemy_attack", "Choose a target and enter valid hit and damage dice.");
        var attacker = new SessionEnemy(room, PlaySessionService.RequireEnemy(room, attack.AttackerId), operation.OccurredAt);
        ApiFault.Require(attacker.Stats.HitPoints > 0, 409, "attacker_downed", "A Downed enemy cannot attack.");
        ApiFault.Require(attack.AttackerId != attack.EnemyId, 422, "invalid_target", "Choose a different target.");

        SessionEnemy? enemy = null;
        MembershipRow? member = null;
        CombatSheetRow? player = null;
        string targetName;
        int armorClass;
        if (attack.EnemyId is { } enemyId)
        {
            enemy = new(room, PlaySessionService.RequireEnemy(room, enemyId), operation.OccurredAt);
            armorClass = enemy.ArmorClass;
            targetName = enemy.Stats.Name;
        }
        else
        {
            var playerId = attack.PlayerId!.Value;
            if (PlaySessionService.Turns(room) is { } turns)
                ApiFault.Require(turns.Order.Any(unit => unit.Player == playerId), 409, "not_in_lineup", "Choose a player on the board.");
            else
                ApiFault.Require(await PlaySessionService.BattleFor(db, season.Id, playerId, ct) == null,
                    409, "already_fighting", "This player is fighting in another session.");
            ApiFault.Require(roster.Any(row => row.CharacterId == playerId && row.JoinedAt.HasValue),
                422, "invalid_target", "Choose a player in this session.");
            member = await seasons.TargetAsync(season.Id, playerId, true, ct);
            player = await SheetAsync(season.Id, playerId, false, ct);
            armorClass = await TargetArmorClassAsync(player, ct);
            targetName = await db.Characters.Where(row => row.Id == playerId).Select(row => row.DisplayName).SingleAsync(ct);
            operation.SubjectCharacterId = playerId;
        }
        ApiFault.Require((enemy?.Stats.HitPoints ?? player!.HitPoints) > 0, 409, "target_downed", "That unit is already Downed.");

        ApiFault.Require(attacker.Modifier(StatusEffect.Stun) == 0, 409, "stunned", "This enemy is stunned.");
        var beforeHp = enemy?.Stats.HitPoints ?? player!.HitPoints;
        var die = RollDice(attack.ToHit.Count, attack.ToHit.Sides);
        var modifier = attacker.Modifier("attack");
        var roll = new CombatRoll("Attack", die, attack.ToHit.Bonus, 0, die + attack.ToHit.Bonus + modifier, modifier);
        var hit = attack.ToHit.IsD20 ? CombatRules.Hits(die, roll.Total, armorClass) : roll.Total >= armorClass;
        var critical = attack.ToHit.IsD20 && die == 20;
        var dice = hit ? CombatRules.DamageDiceCount(attack.Damage.Count, critical) : 0;
        var rolledDamage = RollDice(dice, attack.Damage.Sides);
        var damage = hit ? CombatRules.Damage(rolledDamage, attack.Damage.Bonus) : 0;
        var stayedStanding = false;
        ArmorDamage? armor = null;
        if (damage > 0)
        {
            if (enemy != null) armor = enemy.Damage(damage);
            else (stayedStanding, armor) = await ApplyDamageAsync(season, member!, player!, damage, ct);
        }
        enemy?.Save();
        var hp = enemy?.Stats.HitPoints ?? player!.HitPoints;
        operation.Summary = hit ? $"{attacker.Stats.Name} hit {targetName} for {damage} damage." : $"{attacker.Stats.Name} missed {targetName}.";
        if (armor != null) operation.Summary += " " + ArmorSummary(armor) + ".";
        return (new(attacker.Stats.Name, targetName, "Attack", roll, armorClass, hit, critical, damage, hp, hp == 0, rolledDamage, dice, attack.Damage.Sides, stayedStanding, armor, HpLost: beforeHp - hp), attack);
    }

    internal sealed class SessionEnemy(PlaySessionRow room, PlaySessionFigurine figure, DateTimeOffset now)
    {
        private readonly List<PlaySessionEnemyEffect> active = (figure.Effects ?? []).Where(effect => effect.ExpiresAt > now || effect.Clock != null).ToList();
        private bool effectsChanged;
        public PlaySessionEnemyStats Stats { get; private set; } = figure.Enemy!;
        public int ArmorClass => Stats.ArmorClass + Modifier("ac");

        public int Modifier(string category)
        {
            var amounts = active.Where(effect => effect.Definition.Modifier == category).Select(effect => effect.Definition.Amount * (effect.Clock?.Power ?? 1)).Append(0);
            return amounts.Max() + amounts.Min();
        }

        public void AdjustHealth(int delta) => Stats = Stats with { HitPoints = Math.Clamp(Stats.HitPoints + delta, 0, Stats.MaxHitPoints) };

        public ArmorDamage? Damage(int amount)
        {
            var remaining = amount;
            var pools = active.Where(item => item.ArmorPoints > 0).OrderBy(item => item.ExpiresAt).ThenBy(item => item.Definition.Id).ToArray();
            foreach (var pool in pools)
            {
                var absorbed = Math.Min(remaining, pool.ArmorPoints!.Value);
                remaining -= absorbed;
                var index = active.IndexOf(pool);
                if (absorbed == pool.ArmorPoints) active.RemoveAt(index);
                else active[index] = pool with { ArmorPoints = pool.ArmorPoints - absorbed };
                effectsChanged = true;
                if (remaining == 0) break;
            }
            AdjustHealth(-remaining);
            return remaining == amount ? null : new(amount - remaining);
        }

        public void AdvanceClocks(bool turn)
        {
            foreach (var item in active.Where(i => i.Clock != null).ToArray())
            {
                var (next, ticks) = item.Clock!.Advance(item.Definition, now, room.Encounter != null, turn);
                if (next == item.Clock) continue;
                effectsChanged = true;
                active.Remove(item);
                if (next != null) active.Add(item with { Clock = next, ExpiresAt = next.Expiry(item.Definition) });
                if (item.Definition.Modifier == "dot")
                    for (var i = 0; i < ticks && Stats.HitPoints > 0; i++)
                        Damage(RollEffect(item.Definition) * item.Clock.Power);
            }
        }

        public (bool Applied, string? Message) Apply(StatusEffect effect)
        {
            if (effect.Modifier == "damage")
            {
                var hp = Stats.HitPoints;
                Damage(RollEffect(effect));
                return (true, $"{effect.Name} · {hp - Stats.HitPoints} HP lost");
            }
            if (effect.Stacks == null && PlaySessionService.Turns(room) != null && (effect.Modifier is StatusEffect.Stun or "dot" || effect.Dispel != null))
            {
                PlaySessionService.UpdateStun(room, figure.Id, effect);
                if (effect.Modifier == "dot") return (true, $"{effect.Name} · {effect.Damage!.Turns} turns");
                if (effect.Modifier == StatusEffect.Stun) return (true, $"Stunned for {effect.Amount} turn(s)");
            }
            if (effect.Modifier == "dot" && effect.Stacks == null) return (false, "Requires combat");
            if (effect.Dispel is { } dispel)
            {
                var removed = active.Where(item => MatchesDispel(item.Definition, dispel)).ToArray();
                effectsChanged |= removed.Length > 0;
                foreach (var item in removed) active.Remove(item);
                return (true, removed.Length == 0 ? "No matching effects to dispel" : "Dispelled " + string.Join(", ", removed.Select(item => item.Definition.Name).Order(StringComparer.OrdinalIgnoreCase)));
            }
            if (active.Any(item => item.Definition.Id == effect.Id && item.Definition.Revision != effect.Revision)) return (false, null);
            var previous = active.FirstOrDefault(item => item.Definition.Id == effect.Id);
            active.RemoveAll(item => item.Definition.Id == effect.Id);
            if (effect.Stacks != null)
            {
                var clock = EffectClock.Apply(effect, previous?.Clock, now, room.Encounter != null);
                active.Add(new(effect, clock.Expiry(effect), Clock: clock));
                effectsChanged = true;
                return (true, effect.Name);
            }
            active.Add(new(effect, now.AddSeconds(effect.DurationSeconds), effect.Modifier == StatusEffect.ArmorHp ? effect.Amount : null));
            effectsChanged = true;
            return (true, null);
        }

        private static bool MatchesDispel(StatusEffect effect, StatusDispel dispel) => dispel.Kind == "specific"
            ? effect.Id == dispel.EffectId
            : (effect.Modifier == "dot" || effect.Amount < 0 || effect.Amount == 0 && effect.Moodle?.Debuff == true) == (dispel.Kind == "debuffs");

        public void Save()
        {
            if (effectsChanged || Stats != figure.Enemy)
                PlaySessionService.UpdateEnemy(room, figure with { Enemy = Stats, Effects = active.ToArray() });
        }
    }
}
