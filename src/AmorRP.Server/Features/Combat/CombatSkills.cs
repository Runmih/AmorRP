using System.Security.Cryptography;
using System.Text.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Combat;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Seasons;
using AmorRP.Contracts.Roleplay;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Combat;

public sealed partial class CombatService
{
    internal static SkillLibrary Library(CommunityRow season) =>
        new(season.SkillLibraryVersion, JsonSerializer.Deserialize<CombatSkill[]>(season.SkillCatalog) ?? []);

    internal static HashSet<Guid> GrantedSkillIds(IEnumerable<SeasonClass> classes, MembershipRow member, IEnumerable<Guid> learned) =>
        classes.Where(entry => member.ClassIds.Contains(entry.Id)).SelectMany(entry => entry.SkillIds ?? []).Concat(learned).ToHashSet();

    private async Task<CombatSkill[]> GrantedActionsAsync(CommunityRow season, MembershipRow member, CombatSheetRow sheet, SkillLibrary library, CancellationToken ct)
    {
        var ids = GrantedSkillIds(SeasonClassService.Classes(season), member, sheet.LearnedSkills);
        ids.UnionWith(await Equipment.SkillsAsync(db, sheet, ct));
        return library.Skills.Where(skill => !skill.AlwaysActive && ids.Contains(skill.Id)).ToArray();
    }

    private async Task<IResult> ReadSkillLibraryAsync(HttpContext h, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, editor) = await seasons.RequireAsync(id, actor, ct);
        ApiFault.Require(new[] { "classes.edit", "skills.edit", "spells.edit", "tomes.edit", "enemies.edit", CraftingTypes.BlacksmithRecipePermission }
            .Any(key => SeasonAccess.HasAction(season, editor, key)), 403, "capability_required", "Library access required.");
        return Results.Json(Library(season));
    }

    private Task<IResult> SaveSkillLibraryAsync(HttpContext h, Guid id, SkillLibrary body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.skills.configure", async (season, member, operation) =>
        {
            var skills = SeasonAccess.HasAction(season, member, "skills.edit");
            var spells = SeasonAccess.HasAction(season, member, "spells.edit");
            ApiFault.Require(skills || spells, 403, "capability_required", "Ability editor permission required.");
            ApiFault.Require(body.Version == season.SkillLibraryVersion, 409, "skill_library_changed", "Reload the skill library.");
            var ids = new HashSet<Guid>();
            ApiFault.Require(body.Skills is { Length: <= SkillLibraryRules.MaximumSkills } && body.Skills.All(skill =>
                ValidSkill(skill) && ids.Add(skill.Id)), 422, "invalid_skill", "Choose valid names, targets, rolls, and dice for each ability.");
            // Whole-library saves must preserve every entry outside this editor's scope.
            bool Protected(CombatSkill skill) => skill.Kind == "spell" ? !spells : !skills;
            ApiFault.Require(JsonSerializer.Serialize(Library(season).Skills.Where(Protected))
                == JsonSerializer.Serialize(body.Skills!.Where(Protected)), 403, "capability_required",
                "You cannot change abilities in the other category.");
            ApiFault.Require(SeasonClassService.Classes(season).SelectMany(c => c.SkillIds ?? []).All(ids.Contains),
                409, "skill_in_use", "Remove the ability from its classes before deleting it.");
            var activeIds = body.Skills!.Where(s => !s.AlwaysActive).Select(s => s.Id).ToHashSet();
            ApiFault.Require(Enemies(season).Entries.SelectMany(e => e.SkillIds ?? []).All(activeIds.Contains),
                409, "skill_in_use", "Unassign the ability from enemies before deleting it or making it always active.");
            var removed = Library(season).Skills.Select(skill => skill.Id).Where(skill => !ids.Contains(skill)).ToArray();
            if (removed.Length > 0)
            {
                var designs = await db.DefinitionRevisions.Where(rev => rev.CommunityId == id && rev.GearJson != null &&
                    (db.Definitions.Any(def => def.CommunityId == id && def.Id == rev.DefinitionId && !def.Retired && def.Revision == rev.Revision)
                    || db.Holdings.Any(h => h.CommunityId == id && h.DefinitionId == rev.DefinitionId && h.DefinitionRevision == rev.Revision && h.Quantity > 0)))
                    .Select(rev => rev.GearJson).ToArrayAsync(ct);
                ApiFault.Require(!designs.Any(json => Gear(json)?.GrantedSkills?.Any(removed.Contains) == true),
                    409, "skill_in_use", "Remove the ability from equipment first.");
                ApiFault.Require(!await db.CombatSheets.AnyAsync(sheet => sheet.CommunityId == id && sheet.LearnedSkills.Any(skill => removed.Contains(skill)), ct),
                    409, "skill_in_use", "A character has already learned this ability from a tome.");
                ApiFault.Require(!await db.DefinitionRevisions.AnyAsync(revision => revision.CommunityId == id
                    && revision.TomeSkillId.HasValue && removed.Contains(revision.TomeSkillId.Value)
                    && (db.Definitions.Any(definition => definition.CommunityId == id && definition.Id == revision.DefinitionId
                            && !definition.Retired && definition.Revision == revision.Revision)
                        || db.Holdings.Any(holding => holding.CommunityId == id && holding.DefinitionId == revision.DefinitionId
                            && holding.DefinitionRevision == revision.Revision && holding.Quantity > 0)
                        || db.ShopProducts.Any(product => product.CommunityId == id && product.DefinitionId == revision.DefinitionId
                            && product.DefinitionRevision == revision.Revision && product.Listed && !product.Deleted)), ct),
                    409, "skill_in_use", "This ability is still taught by a tome recipe, shop listing, or owned tome.");
            }
            var damaging = new HashSet<StatusEffectReference>();
            foreach (var entry in body.Skills!.SelectMany(skill => skill.Effects.Where(effect => effect.Status != null)
                         .Select(effect => (Reference: effect.Status!, skill.AlwaysActive))).Distinct())
            {
                var saved = await effects.FindAsync(id, entry.Reference, ct, allowDelivery: true);
                if (saved?.Damage != null) damaging.Add(entry.Reference);
                ApiFault.Require(saved?.Supports(EffectUse.Skill) == true, 422, "upgrade_requires_item", "Permanent upgrades can only be attached to consumable recipes.");
                ApiFault.Require(!entry.AlwaysActive || saved?.Proximity != null, 422, "invalid_passive_effect",
                    "Always-active spells require saved proximity effects.");
            }
            season.SkillCatalog = JsonSerializer.Serialize(body.Skills!.Select(skill => skill with
            {
                DamageStatus = skill.Effects.Any(e => e.Status != null && damaging.Contains(e.Status))
            }));
            season.SkillLibraryVersion++;
            operation.Summary = "Updated the skill and spell library.";
            return Library(season);
        }, ct);

    private static bool ValidSkill(CombatSkill? skill) => skill != null && skill.Id != Guid.Empty
        && PlainText.Error(skill.Name, SkillLibraryRules.MaximumNameLength) == null && PlainText.Error(skill.Description, SkillLibraryRules.MaximumDescriptionLength, multiline: true, required: false) == null
        && skill.Range is >= 0 and <= 16 && skill.Radius is >= 0 and <= 8
        && AttackPattern.Valid(skill.Pattern, skill.PatternSize) && (skill.Pattern == null || skill.Radius == 0)
        && (skill.Radius == 0 && skill.Pattern == null || skill.Target == "selected" && !skill.AlwaysActive)
        && skill.Kind is "skill" or "spell"
        && SkillIconIds.All.Contains(skill.Icon)
        && skill.Target is "self" or "selected"
        && (!skill.TriggerWeaponEffects || skill.Target == "selected" && !skill.AlwaysActive)
        && skill.Resolution is "automatic" or "attack" or "save"
        && CombatRules.Abilities.Contains(skill.RollAbility)
        && skill.SaveDc is >= 1 and <= 30
        && skill.ApCost is >= 0 and <= ProgressionRules.MaximumApCost
        && skill.Effects is { Length: > 0 }
        && (!skill.AlwaysActive || skill.Kind == "spell" && skill.Target == "self" && skill.Resolution == "automatic" && skill.ApCost == 0
            && skill.Effects.All(effect => effect?.Kind == "status"))
        && skill.Effects.All(ValidSkillEffect);

    private static bool ValidSkillEffect(SkillEffect? effect) => effect switch
    {
        { Kind: "weapon", Status: null, DiceCount: 0, DiceSides: 0, Ability: null, WeaponTypes: { Length: > 0 } types } =>
            types.Length <= CombatRules.WeaponTypes.Count && types.Distinct().Count() == types.Length && types.All(CombatRules.WeaponTypes.Contains),
        { WeaponTypes: not null } => false,
        { Kind: "status", Status: not null, DiceCount: 0, DiceSides: 0, Ability: null } => true,
        { Kind: "damage" or "healing", Status: null, DiceCount: >= 1 and <= 20, DiceSides: >= 1 and <= 200 } =>
            effect.Ability == null || CombatRules.Abilities.Contains(effect.Ability),
        _ => false
    };

    private Task<IResult> UseSkillAsync(HttpContext h, Guid id, SkillUse body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.skill", async (season, member, operation) =>
        {
            ValidateDestination(body.Destination);
            ApiFault.Require(season.SeasonState == "active", 409, "season_inactive", "An active season is required.");
            ApiFault.Require(!member.CombatRestricted, 403, "combat_restricted", "You do not have permission to use combat actions.");
            var library = Library(season);
            ApiFault.Require(body.LibraryVersion == library.Version, 409, "skill_library_changed", "Review the updated ability first.");
            var actor = await SheetAsync(id, member.CharacterId, true, ct);
            var skill = (await GrantedActionsAsync(season, member, actor, library, ct)).FirstOrDefault(item => item.Id == body.SkillId);
            ApiFault.Require(skill != null, 403, "skill_not_granted", "Learn this ability from a tome or select a class that grants it.");
            ApiFault.Require(actor.AbilityPoints >= skill!.ApCost, 409, "insufficient_ap", $"This ability costs {skill.ApCost} AP.");
            var hitGear = skill.TriggerWeaponEffects ? (await GearAsync(actor, actor.WeaponId, "weapon", ct))?.Gear : null;
            CombatAttackProfile? weaponAttack = null;
            if (skill.Effects.Any(e => e.Kind == "weapon"))
            {
                var equipped = await GearAsync(actor, actor.WeaponId, "weapon", ct);
                ApiFault.Require(equipped != null && skill.Effects.Where(e => e.Kind == "weapon")
                    .All(e => e.WeaponTypes!.Contains(equipped.Gear.WeaponType ?? CombatRules.OtherWeaponType)),
                    409, "weapon_required", "Equip a compatible weapon to use this ability.");
                weaponAttack = await AttackProfileAsync(season, member, actor, equipped, ct);
            }
            if (skill.ApCost > 0)
            {
                actor.AbilityPoints -= skill.ApCost;
                actor.Version++;
            }
            ApiFault.Require(actor.HitPoints > 0, 409, "attacker_downed", "A Downed character cannot use combat actions.");
            var room = body.SessionId is { } sessionId ? await db.PlaySessions.FindAsync([id, sessionId], ct) : null;
            if (room != null && (skill.Radius > 0 || skill.Pattern != null))
            {
                var figures = PlaySessionService.ReadFigurines(room);
                var source = figures.FirstOrDefault(f => f.OwnerId == member.CharacterId);
                ApiFault.Require(source != null && body.Center is >= 0 && body.Center < room.GridSize * room.GridRows
                    && (skill.Range == 0 || SessionGrid.Distance(source.Index, body.Center.Value, room.GridSize) <= skill.Range),
                    422, "out_of_range", "Select a cell within range.");
                var aim = body.Center!.Value;
                var targets = SessionGrid.AimedTargets(figures, room.GridSize, source!.Index, aim, skill);
                ApiFault.Require(targets.Length > 0 && body.Preview != null && targets.Select(p => p.Id).SequenceEqual(body.Preview),
                    409, "preview_changed", "Targets changed. Review the highlighted area again.");
                var results = new List<SkillResult>();
                foreach (var pawn in targets)
                {
                    if (room.Encounter == null && pawn.OwnerId is { } owner)
                        ApiFault.Require(await PlaySessionService.BattleFor(db, id, owner, ct) == null,
                            409, "already_fighting", "A target is fighting in another session.");
                    results.Add(await ResolveTarget(body with { TargetId = pawn.OwnerId, EnemyId = pawn.Enemy == null ? null : pawn.Id }));
                }
                operation.SubjectCharacterId = null;
                operation.Summary = $"Used {skill.Name} on {results.Count} targets.";
                return results[0] with
                {
                    Target = $"{results.Count} targets", Roll = null, Difficulty = null,
                    Applied = results.Any(r => r.Applied), Amount = results.Sum(r => r.Amount),
                    EffectSummary = string.Join("; ", results.Select(r => $"{r.Target}: {r.EffectSummary}")),
                    RollDetail = string.Join("\n", results.Select(r => $"{r.Target} · {r.RollDetail}"))
                };
            }
            ApiFault.Require(body.Center == null && body.Preview == null, 422, "invalid_area", "Choose one target.");
            ApiFault.Require(skill!.Target == "self" ? body.TargetId == null && body.EnemyId == null
                    : (body.TargetId != null || body.EnemyId != null) && body.TargetId != member.CharacterId,
                422, "invalid_target", "Choose the target supported by this ability.");
            if (room != null && skill.Target != "self" && (room.Encounter != null || skill.Range > 0))
                RequireRange(room, member.CharacterId, body.TargetId, body.EnemyId, skill.Range);
            return await ResolveTarget(body);

            async Task<SkillResult> ResolveTarget(SkillUse request)
            {
                var enemy = await GetSessionTargetAsync(season, member.CharacterId, request.SessionId, request.TargetId, request.EnemyId, ct);
                var targetMember = request.TargetId is { } other && other != member.CharacterId ? await seasons.TargetAsync(id, other, true, ct) : enemy == null ? member : null;
                var target = targetMember == null ? null : targetMember == member ? actor : await SheetAsync(id, targetMember.CharacterId, true, ct);
                return await ResolveSkillAsync(season, operation, skill, enemy, targetMember, target, ct,
                    actor, weaponAttack, hitGear);
            }
        }, ct);

    private async Task<SkillResult> ResolveSkillAsync(CommunityRow season, OperationRow operation, CombatSkill skill,
        SessionEnemy? enemy, MembershipRow? targetMember, CombatSheetRow? target, CancellationToken ct,
        CombatSheetRow? actor = null, CombatAttackProfile? weaponAttack = null, CombatGear? hitGear = null,
        SessionEnemy? monster = null, EnemyDesign? design = null)
    {
        var id = season.Id;
        if (target?.DeadUntil != null)
        {
            var canRevive = false;
            foreach (var step in skill.Effects.Where(x => x.Kind == "status"))
                if ((await effects.FindAsync(id, step.Status, ct, allowDelivery: true))?.Modifier == StatusEffect.Resurrection) canRevive = true;
            ApiFault.Require(canRevive, 409, "dead", "A dead character requires resurrection.");
        }
        int TargetHp() => enemy?.Stats.HitPoints ?? target!.HitPoints;
        var targetWasStanding = TargetHp() > 0;
        ApiFault.Require(TargetHp() > 0 || skill.Effects.Any(effect => effect.Kind is not ("damage" or "weapon")), 409, "target_downed", "That unit is already Downed.");

        CombatRoll? roll = null;
        int? difficulty = null;
        var applied = true;
        var critical = false;
        if (skill.Resolution == "attack")
        {
            if (monster != null)
            {
                var hit = design!.Hit;
                var die = RollDice(hit.Count, hit.Sides);
                var bonus = monster.Modifier("attack");
                roll = new("Attack", die, hit.Bonus, 0, die + hit.Bonus + bonus, bonus);
            }
            else
            {
                var active = await effects.ActiveModifiersAsync(id, actor!.CharacterId, ct);
                roll = Roll(actor!, skill.RollAbility, active, weaponAttack?.Proficiency ?? CombatRules.WeaponProficiency, EffectTotal(active, "attack"));
            }
            difficulty = enemy?.ArmorClass ?? await TargetArmorClassAsync(target!, ct);
            applied = design?.Hit.IsD20 == false ? roll.Total >= difficulty.Value : CombatRules.Hits(roll.Die, roll.Total, difficulty.Value);
            critical = design?.Hit.IsD20 != false && roll.Die == 20;
        }
        if (skill.Resolution == "save")
        {
            if (enemy == null) roll = Roll(target!, skill.RollAbility, await effects.ActiveModifiersAsync(id, target!.CharacterId, ct));
            else
            {
                var die = RandomNumberGenerator.GetInt32(1, 21);
                roll = new(skill.RollAbility, die, 0, 0, die);
            }
            difficulty = skill.SaveDc;
            applied = roll.Total < difficulty.Value;
        }

        var damageRolls = new List<string>();
        var rolled = 0;
        var modifier = 0;
        var damage = 0;
        var healing = 0;
        var stayedStanding = false;
        var armorAbsorbed = 0;
        var shattered = 0;
        var appliedStatuses = new List<string>();
        var failures = new List<string>();
        var outcomes = new List<string>();
        var hasMoodle = false;
        if (applied)
        {
            foreach (var effect in skill.Effects)
            {
                if (effect.Kind == "status")
                {
                    var status = (await effects.FindAsync(id, effect.Status, ct, allowDelivery: true))!;
                    if (enemy != null && (status.Modifier == StatusEffect.Resurrection || status.Proximity != null || status.Modifier is "stat" or StatusEffect.KillTrigger))
                    {
                        failures.Add($"{status.Name} requires a player character target.");
                        continue;
                    }
                    if (status.Modifier == "recover" && enemy != null)
                    {
                        ApiFault.Require(status.Resource == ProgressionRules.Health, 422, "invalid_target", "Enemies only have an HP resource.");
                        var previousHp = enemy.Stats.HitPoints;
                        enemy.AdjustHealth(ProgressionRules.RecoveryAmount(previousHp, enemy.Stats.MaxHitPoints, status.Amount, status.RestoreFull));
                        outcomes.Add($"Restored {enemy.Stats.HitPoints - previousHp} HP");
                        continue;
                    }
                    var prior = TargetHp();
                    var outcome = enemy != null ? enemy.Apply(status) : await effects.ApplyAsync(id, targetMember!.CharacterId, status, ct);
                    if (status.Modifier == "damage") damage += prior - TargetHp();
                    if (!outcome.Applied) failures.Add($"A different revision of {status.Name} is already active.");
                    else if (outcome.Message != null) outcomes.Add(outcome.Message);
                    else
                    {
                        appliedStatuses.Add(status.Name);
                        outcomes.Add(status.Name + " applied");
                        hasMoodle |= enemy == null && status.Moodle != null;
                    }
                    continue;
                }
                var weapon = effect.Kind == "weapon" ? weaponAttack : null;
                var diceProfile = effect.Kind == "weapon" ? design?.Damage : null;
                var count = CombatRules.DamageDiceCount(diceProfile?.Count ?? weapon?.DamageDiceCount ?? effect.DiceCount, critical);
                var sides = diceProfile?.Sides ?? weapon?.DamageDiceSides ?? effect.DiceSides;
                var dice = RollDice(count, sides);
                var adjustment = diceProfile?.Bonus ?? weapon?.AbilityModifier ?? (effect.Ability is { } ability
                    ? design?.Damage.Bonus ?? Modifier(actor!, ability, await effects.ActiveModifiersAsync(id, actor!.CharacterId, ct)) : 0);
                var points = CombatRules.Damage(dice, adjustment);
                rolled += dice;
                modifier += adjustment;
                var before = TargetHp();
                if (effect.Kind is "damage" or "weapon")
                {
                    damageRolls.Add($"{count}d{sides} ({dice}) {adjustment:+0;-0;+0} = {points}");
                    ArmorDamage? armor = null;
                    if (points > 0 && before > 0)
                    {
                        if (enemy != null) armor = enemy.Damage(points);
                        else
                        {
                            var impact = await ApplyDamageAsync(season, targetMember!, target!, points, ct);
                            stayedStanding |= impact.StayedStanding;
                            armor = impact.Armor;
                        }
                    }
                    armorAbsorbed += armor?.Absorbed ?? 0;
                    if (armor?.Shattered == true) shattered++;
                    damage += before - TargetHp();
                }
                else
                {
                    if (enemy != null) enemy.AdjustHealth(points);
                    if (target != null)
                    {
                        var maximum = CharacterProgression.MaximumHp(target, await ConstitutionEffectAsync(id, target.CharacterId, ct));
                        if (target.HitPoints == 0 && points > 0) Survive(target, season, operation.OccurredAt);
                        SetHitPoints(target, target.HitPoints + ProgressionRules.RecoveryAmount(target.HitPoints, maximum, points));
                    }
                    healing += TargetHp() - before;
                }
            }
        }
        if (applied && TargetHp() > 0 && hitGear != null)
        {
            var prior = TargetHp();
            outcomes.AddRange(await ApplyWeaponEffects(id, hitGear, enemy, target, ct));
            damage += Math.Max(0, prior - TargetHp());
        }
        if (damage > 0) outcomes.Insert(0, $"{damage} damage");
        if (healing > 0) outcomes.Insert(damage > 0 ? 1 : 0, $"{healing} healing");
        if (armorAbsorbed > 0) outcomes.Add($"Armor absorbed {armorAbsorbed}");
        if (shattered > 0) outcomes.Add(shattered == 1 ? "A reinforcement shattered" : $"{shattered} reinforcements shattered");
        if (actor != null && targetWasStanding && TargetHp() == 0 && target != actor
            && await effects.TriggerOnKillAsync(id, actor!.CharacterId, ct) is { } onKill) outcomes.Add(onKill);
        enemy?.Save();
        var targetId = targetMember?.CharacterId;
        var actorId = actor?.CharacterId;
        var names = await db.Characters.Where(c => c.Id == actorId || c.Id == targetId)
            .ToDictionaryAsync(c => c.Id, c => c.DisplayName, ct);
        var targetName = enemy?.Stats.Name ?? names[targetId!.Value];
        operation.SubjectCharacterId = targetId;
        var summary = outcomes.Count == 0 ? "no effect" : string.Join(", ", outcomes);
        var direct = skill.Effects.FirstOrDefault(effect => effect.Kind != "status")?.Kind ?? "status";
        operation.Summary = $"Used {skill.Name} on {targetName}: {summary}.";
        var detail = skill.Resolution switch
        {
            "attack" => PlaySessionService.HitText(roll!, difficulty!.Value, applied),
            "save" => $"Saving throw {roll!.Total} vs DC {difficulty} · {(applied ? "Failed" : "Saved")}",
            _ => "Automatic"
        };
        if (damageRolls.Count > 0)
            detail += $"\nRolling for damage: {string.Join(", ", damageRolls)}\n" +
                PlaySessionService.LossText(armorAbsorbed, damage, TargetHp());
        if (applied && (damageRolls.Count == 0 || outcomes.Count > 1)) detail += "\n" + summary;
        if (failures.Count > 0) detail += "\n" + string.Join(" ", failures);
        return new SkillResult(skill.Name, monster?.Stats.Name ?? names[actor!.CharacterId], targetName, direct,
            applied, roll, difficulty, rolled, modifier, damage + healing, TargetHp(), stayedStanding,
            appliedStatuses.Count == 0 ? null : string.Join(", ", appliedStatuses),
            failures.Count == 0 ? null : string.Join(" ", failures), hasMoodle, summary, detail);
    }

    internal static int RollEffect(StatusEffect effect) => effect.Amount + RollDice(effect.Damage!.Count, effect.Damage.Sides);

    internal async Task<int> EffectDamageAsync(Guid season, Guid character, StatusEffect effect, CancellationToken ct, int power = 1)
    {
        var community = (await db.Seasons.FindAsync([season], ct))!;
        var member = await seasons.TargetAsync(season, character, true, ct);
        return await HuntInjuryAsync(community, member, RollEffect(effect) * power, ct);
    }

    private async Task<List<string>> ApplyWeaponEffects(Guid season, CombatGear gear, SessionEnemy? enemy, CombatSheetRow? target, CancellationToken ct)
    {
        var messages = new List<string>();
        foreach (var link in gear.HitEffects ?? [])
        {
            if ((enemy?.Stats.HitPoints ?? target!.HitPoints) <= 0) break;
            if (await effects.FindAsync(season, link, ct) is not { } effect) continue;
            if (enemy != null && (effect.Proximity != null || effect.Modifier is "stat" or "upgrade" or "recover" or StatusEffect.Resurrection or StatusEffect.KillTrigger)) continue;
            if (effect.Modifier == "dot" && effect.Stacks == null && target != null && await PlaySessionService.BattleFor(db, season, target.CharacterId, ct) == null) continue;
            var result = enemy != null ? enemy.Apply(effect) : await effects.ApplyAsync(season, target!.CharacterId, effect, ct);
            if (result.Applied) messages.Add(result.Message ?? effect.Name);
        }
        return messages;
    }

    private async Task<(bool StayedStanding, ArmorDamage? Armor)> ApplyDamageAsync(CommunityRow season, MembershipRow member,
        CombatSheetRow sheet, int damage, CancellationToken ct)
    {
        var armor = await AbsorbArmorAsync(season, sheet, damage, ct);
        var hp = Math.Max(0, sheet.HitPoints - (damage - (armor?.Absorbed ?? 0)));
        var period = SeasonAccess.Period(time.GetUtcNow());
        var stayStanding = hp == 0 && sheet.HitPoints > 0 && sheet.StayedStandingPeriod != period
            && SeasonClassService.Selected(season, member).Any(c => c.DownedBehavior == "stay_standing");
        if (stayStanding)
        {
            sheet.StayedStandingPeriod = period;
            if (sheet.HitPoints == 1) sheet.Version++;
        }
        SetHitPoints(sheet, stayStanding ? 1 : hp);
        return (stayStanding, armor);
    }

    private void SetHitPoints(CombatSheetRow sheet, int hp)
    {
        if (hp == sheet.HitPoints) return;
        if (db.Entry(sheet).State == EntityState.Detached) db.CombatSheets.Add(sheet);
        sheet.HitPoints = hp;
        sheet.Version++;
    }

    private static int RollDice(int count, int sides)
    {
        var total = 0;
        for (var i = 0; i < count; i++) total += RandomNumberGenerator.GetInt32(1, sides + 1);
        return total;
    }
}
