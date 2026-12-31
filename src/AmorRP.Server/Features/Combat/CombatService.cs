using System.Security.Cryptography;
using System.Text.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Roleplay;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Combat;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Authentication;
using AmorRP.Server.Features.Roleplay;
using AmorRP.Server.Features.Currency;
using AmorRP.Server.Features.Moodles;
using AmorRP.Server.Features.Inventory;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Features.Shop;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Combat;

public sealed partial class CombatService(AmorDbContext db, SessionAccess sessions, SeasonAccess seasons, CommandStore commands, TimeProvider time, StatusEffectService effects)
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v2/seasons/{seasonId}/combat/terrain", (HttpContext h, Guid seasonId, CombatService s, CancellationToken ct) => s.ReadTerrain(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/combat/terrain", (HttpContext h, Guid seasonId, TerrainLibrary body, CombatService s, CancellationToken ct) => s.SaveTerrain(h, seasonId, body, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/combat/enemies", (HttpContext h, Guid seasonId, CombatService s, CancellationToken ct) => s.ReadEnemies(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/combat/enemies", (HttpContext h, Guid seasonId, EnemyLibrary body, CombatService s, CancellationToken ct) => s.SaveEnemies(h, seasonId, body, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/combat/inspect/{characterId}", (HttpContext h, Guid seasonId, Guid characterId, CombatService s, CancellationToken ct) => s.Inspect(h, seasonId, characterId, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/combat/skills", (HttpContext h, Guid seasonId, CombatService s, CancellationToken ct) => s.ReadSkillLibraryAsync(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/combat/skills", (HttpContext h, Guid seasonId, SkillLibrary body, CombatService s, CancellationToken ct) => s.SaveSkillLibraryAsync(h, seasonId, body, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/combat/skill-uses", (HttpContext h, Guid seasonId, SkillUse body, CombatService s, CancellationToken ct) => s.UseSkillAsync(h, seasonId, body, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/combat", (HttpContext h, Guid seasonId, CombatService s, CancellationToken ct) => s.ReadAsync(h, seasonId, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/combat/policy", (HttpContext h, Guid seasonId, CombatService s, CancellationToken ct) => s.PolicyAsync(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/combat/policy", (HttpContext h, Guid seasonId, CombatPolicy body, CombatService s, CancellationToken ct) => s.SavePolicyAsync(h, seasonId, body, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/combat/stats", (HttpContext h, Guid seasonId, CombatAllocation body, CombatService s, CancellationToken ct) => s.AllocateAsync(h, seasonId, body, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/combat/equipment", (HttpContext h, Guid seasonId, CombatEquip body, CombatService s, CancellationToken ct) => s.EquipAsync(h, seasonId, body, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/combat/attacks", (HttpContext h, Guid seasonId, CombatAttack body, CombatService s, CancellationToken ct) => s.AttackAsync(h, seasonId, body, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/combat/death-saves", (HttpContext h, Guid seasonId, DeathSave body, CombatService s, CancellationToken ct) => s.DeathRoll(h, seasonId, body, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/combat/checks", (HttpContext h, Guid seasonId, CombatCheck body, CombatService s, CancellationToken ct) => s.CheckAsync(h, seasonId, body, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/combat/health/{characterId}", (HttpContext h, Guid seasonId, Guid characterId, CombatHealthEdit body, CombatService s, CancellationToken ct) => s.HealthAsync(h, seasonId, characterId, body, ct));
        app.MapGet("/api/v2/seasons/{seasonId}/shop/reset-potion", (HttpContext h, Guid seasonId, CombatService s, CancellationToken ct) => s.ReadPotionAsync(h, seasonId, ct));
        app.MapPut("/api/v2/seasons/{seasonId}/shop/reset-potion", (HttpContext h, Guid seasonId, ResetPotionSettings body, CombatService s, CancellationToken ct) => s.SavePotionAsync(h, seasonId, body, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/shop/reset-potion/purchases", (HttpContext h, Guid seasonId, ResetPotionBuy body, CombatService s, CancellationToken ct) => s.BuyPotionAsync(h, seasonId, body, ct));
        app.MapPost("/api/v2/seasons/{seasonId}/combat/reset", (HttpContext h, Guid seasonId, CombatService s, CancellationToken ct) => s.UsePotionAsync(h, seasonId, ct));
    }

    public static CombatGear? Gear(string? json) => json == null ? null : JsonSerializer.Deserialize<CombatGear>(json);

    public static string? EncodeGear(string type, CombatGear? gear)
    {
        if (!CraftingTypes.IsGear(type))
        {
            ApiFault.Require(gear == null, 422, "invalid_gear", "Only Blacksmithing recipes can define equipment.");
            return null;
        }
        var valid = type switch
        {
            "weapon" => gear is { Form: "melee", Ability: not null, Value: 0, DiceCount: >= 1 and <= 20, DiceSides: >= 1 and <= 200 }
                && CombatRules.Abilities.Contains(gear.Ability) && (gear.WeaponType == null || CombatRules.WeaponTypes.Contains(gear.WeaponType)),
            "armor" => gear is { Form: "armor", Ability: null, WeaponType: null, Value: >= 10 and <= 25, DiceCount: 0, DiceSides: 0, TwoHanded: false },
            "shield" => gear is { Form: "shield", Ability: null, WeaponType: null, Value: >= 0 and <= 25, DiceCount: 0, DiceSides: 0, TwoHanded: false },
            CraftingTypes.TempArmor => gear is { Form: CraftingTypes.TempArmor, Ability: null, WeaponType: null,
                Value: >= 1 and <= ArmorProtection.MaximumLayer, DiceCount: 0, DiceSides: 0, TwoHanded: false },
            _ => false
        };
        ApiFault.Require(valid, 422, "invalid_gear", "Choose valid stats for the selected equipment type.");
        return JsonSerializer.Serialize(gear);
    }

    private Task<CombatSheetRow> SheetAsync(Guid season, Guid character, bool write, CancellationToken ct) =>
        CharacterProgression.SheetAsync(db, season, character, write, ct);

    internal async Task<int> HuntInjuryAsync(CommunityRow season, MembershipRow member, int damage, CancellationToken ct)
    {
        if (damage == 0) return 0;
        var sheet = await SheetAsync(season.Id, member.CharacterId, true, ct);
        var before = sheet.HitPoints;
        if (before > 0) await ApplyDamageAsync(season, member, sheet, damage, ct);
        return before - sheet.HitPoints;
    }

    public async Task GrantPointsAsync(Guid season, Guid character, int amount, CancellationToken ct)
    {
        var sheet = await SheetAsync(season, character, true, ct);
        ApiFault.Require(amount > 0 && sheet.BonusPoints <= CombatRules.MaximumBonusPoints - amount, 409,
            "stat_point_limit", "This potion would exceed your permanent bonus point limit.");
        sheet.BonusPoints += amount;
        sheet.Version++;
    }

    private static int Available(CommunityRow season, CombatSheetRow sheet) =>
        Math.Max(0, season.StatPointAllowance + sheet.BonusPoints - sheet.Allocated.Sum(offset => CombatRules.ScoreCost(CombatRules.BaseScore + offset)));

    private async Task<EquippedItem?> GearAsync(CombatSheetRow sheet, Guid? id, string type, CancellationToken ct, bool includeReserved = false)
    {
        if (id == null) return null;
        var gear = await (from holding in db.Holdings
            join revision in db.DefinitionRevisions on new { holding.CommunityId, holding.DefinitionId, Revision = holding.DefinitionRevision }
                equals new { revision.CommunityId, DefinitionId = (Guid?)revision.DefinitionId, Revision = (int?)revision.Revision }
            where holding.CommunityId == sheet.CommunityId && holding.Id == id && holding.CharacterId == sheet.CharacterId
                && holding.TypeId == type && holding.Quantity > (includeReserved ? 0 : holding.Reserved)
            select new { holding.Name, revision.GearJson }).SingleOrDefaultAsync(ct);
        return Gear(gear?.GearJson) is { } data ? new(id.Value, gear!.Name, data) : null;
    }

    private static int EffectTotal(ActiveCombatEffect[] active, string kind, string? ability = null) =>
        ProgressionRules.StatusTotal(active.Where(effect => effect.Kind == kind && effect.Ability == ability).Select(effect => effect.Amount));

    private static int Modifier(CombatSheetRow sheet, string ability, ActiveCombatEffect[] active)
    {
        var index = ProgressionRules.AbilityIndex(ability);
        ApiFault.Require(index >= 0, 422, "unknown_ability", "Choose a supported ability.");
        return CombatRules.AbilityModifier(ProgressionRules.EffectiveScore(CharacterProgression.Score(sheet, index), EffectTotal(active, "stat", ability)));
    }

    private async Task<CombatAttackProfile> AttackProfileAsync(CommunityRow season, MembershipRow member, CombatSheetRow sheet, EquippedItem? weapon, CancellationToken ct) =>
        AttackProfile(season, member, sheet, weapon, await effects.ActiveModifiersAsync(sheet.CommunityId, sheet.CharacterId, ct));

    private static CombatAttackProfile AttackProfile(CommunityRow season, MembershipRow member, CombatSheetRow sheet, EquippedItem? weapon, ActiveCombatEffect[] active)
    {
        var ability = weapon?.Gear.Ability ?? "STR";
        var status = EffectTotal(active, "attack");
        var proficiency = weapon == null || SeasonClassService.Selected(season, member).Any(c =>
            c.WeaponProficiencies?.Contains(weapon.Gear.WeaponType ?? CombatRules.OtherWeaponType) == true)
                ? CombatRules.WeaponProficiency : 0;
        return new(weapon?.Name ?? CombatRules.UnarmedName, ability, Modifier(sheet, ability, active), proficiency, status,
            weapon == null ? CombatRules.UnarmedBaseDamage : 0, weapon?.Gear.DiceCount ?? 0, weapon?.Gear.DiceSides ?? 0, weapon?.Gear.Range ?? 1);
    }

    private static int MaximumHp(CombatSheetRow sheet) =>
        CharacterProgression.MaximumHp(sheet);

    internal static CharacterVitals Vitals(CommunityRow season, IEnumerable<SeasonClass> selected, CombatSheetRow? sheet, int constitutionEffect = 0) =>
        new(sheet?.HitPoints ?? CombatRules.StartingHitPoints, sheet == null ? CombatRules.StartingHitPoints : CharacterProgression.MaximumHp(sheet, constitutionEffect),
            Math.Max(0, season.BaseMovement + selected.Sum(c => c.MovementModifier) + (sheet?.BonusMovement ?? 0)),
            sheet?.AbilityPoints ?? CharacterVitals.DefaultAbilityPoints, sheet == null ? CharacterVitals.DefaultAbilityPoints : CharacterProgression.MaximumAp(sheet));

    private static void ApplyMaximumHpChange(CombatSheetRow sheet, int oldMaximum)
    {
        if (sheet.HitPoints == 0) return;
        var maximum = MaximumHp(sheet);
        sheet.HitPoints = (int)Math.Clamp((long)sheet.HitPoints + maximum - oldMaximum, 1, int.MaxValue);
    }

    private static int ArmorClass(CombatSheetRow sheet, EquippedItem? armor, EquippedItem? shield, ActiveCombatEffect[] active) =>
        (armor?.Gear.Value ?? 10) + (armor?.Gear.DexterityCap == -1 ? 0 :
            Math.Min(armor?.Gear.DexterityCap ?? int.MaxValue, Modifier(sheet, "DEX", active))) + (shield?.Gear.Value ?? 0) + sheet.BonusArmorClass
        + EffectTotal(active, "ac");

    internal Task<int> ConstitutionEffectAsync(Guid season, Guid character, CancellationToken ct) =>
        effects.ModifierAsync(season, character, "stat", ct, "CON");

    private async Task<int> TargetArmorClassAsync(CombatSheetRow sheet, CancellationToken ct)
    {
        var armor = await GearAsync(sheet, sheet.ArmorId, "armor", ct);
        var shield = await GearAsync(sheet, sheet.OffHandId, "shield", ct);
        return ArmorClass(sheet, armor, shield, await effects.ActiveModifiersAsync(sheet.CommunityId, sheet.CharacterId, ct));
    }

    private async Task<Holding?[]> EquippedPotionsAsync(CombatSheetRow sheet, int capacity, CancellationToken ct)
    {
        var slots = sheet.EquippedPotionIds.Take(capacity).ToArray();
        var ids = slots.OfType<Guid>().ToArray();
        if (ids.Length == 0) return new Holding?[capacity];
        var rows = await db.Holdings.Where(x => x.CommunityId == sheet.CommunityId && x.CharacterId == sheet.CharacterId
            && ids.Contains(x.Id) && CraftingTypes.Alchemy.Contains(x.TypeId) && x.Quantity > 0).ToDictionaryAsync(x => x.Id, ct);
        var definitions = rows.Values.Select(x => x.DefinitionId).ToArray();
        var targets = await db.DefinitionRevisions.Where(x => x.CommunityId == sheet.CommunityId &&
            definitions.Contains(x.DefinitionId) && x.UseTarget != null)
            .Select(x => new { x.DefinitionId, x.Revision, x.UseTarget }).ToArrayAsync(ct);
        return slots.Select(id => id.HasValue && rows.TryGetValue(id.Value, out var row) ? InventoryService.View(row) with { UseTarget = targets.FirstOrDefault(x => x.DefinitionId == row.DefinitionId && x.Revision == row.DefinitionRevision)?.UseTarget } : null).ToArray();
    }

    internal static void TrimPotionSlots(CombatSheetRow sheet, int capacity)
    {
        if (!sheet.EquippedPotionIds.Skip(capacity).Any(id => id.HasValue)) return;
        Array.Clear(sheet.EquippedPotionIds, capacity, sheet.EquippedPotionIds.Length - capacity);
        sheet.Version++;
    }

    internal async Task RequirePotionSlotAsync(CommunityRow season, MembershipRow member, int slot, Guid holdingId, CancellationToken ct)
    {
        var sheet = await SheetAsync(season.Id, member.CharacterId, false, ct);
        ApiFault.Require(slot >= 0 && slot < SeasonClassService.PotionCapacity(season, member) && sheet.EquippedPotionIds[slot] == holdingId,
            409, "potion_slot_changed", "That potion is no longer equipped in this slot.");
    }

    private async Task<CombatSheet> ViewAsync(CommunityRow season, MembershipRow member, CombatSheetRow sheet, CancellationToken ct)
    {
        var weapon = await GearAsync(sheet, sheet.WeaponId, "weapon", ct);
        var armor = await GearAsync(sheet, sheet.ArmorId, "armor", ct);
        var shield = await GearAsync(sheet, sheet.OffHandId, "shield", ct);
        var library = Library(season);
        var active = await effects.ActiveModifiersAsync(season.Id, member.CharacterId, ct);
        var vitals = Vitals(season, SeasonClassService.Selected(season, member), sheet, EffectTotal(active, "stat", "CON"));
        var reinforcement = await TempArmorAsync(sheet, ct);
        var protection = await ProtectionAsync(season.Id, member.CharacterId, reinforcement, ct);
        return new(sheet.Version, CombatRules.Abilities.Select((_, index) => CharacterProgression.Score(sheet, index)).ToArray(), Available(season, sheet), sheet.BonusPoints,
            vitals.HitPoints, vitals.MaxHitPoints, ArmorClass(sheet, armor, shield, active), weapon, armor, !member.CombatRestricted, sheet.ResetPotions,
            library.Version, await GrantedActionsAsync(season, member, sheet, library, ct), shield,
            await EquippedPotionsAsync(sheet, SeasonClassService.PotionCapacity(season, member), ct), AttackProfile(season, member, sheet, weapon, active), vitals.Movement,
            vitals.AbilityPoints, vitals.MaxAbilityPoints, sheet.PermanentScores, active, reinforcement == null ? null
                : new(reinforcement.Holding.Id, reinforcement.Holding.Name, new(CraftingTypes.TempArmor, null, reinforcement.Maximum)),
            reinforcement?.Available ?? 0, protection, await DeathView(season, sheet, ct));
    }

    private async Task<IResult> ReadAsync(HttpContext h, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, member) = await seasons.RequireAsync(id, actor, ct);
        return Results.Json(await ViewAsync(season, member, await SheetAsync(id, actor, false, ct), ct));
    }

    private static CombatPolicy ViewPolicy(CommunityRow season) => new(season.CombatPolicyVersion,
        season.StatPointAllowance, MoodleService.DownedEffect(season.DownedEffectJson), season.BaseMovement, DeathRules(season));

    private async Task<IResult> PolicyAsync(HttpContext h, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, _) = await seasons.RequireAsync(id, actor, ct);
        SeasonAccess.Owner(season, actor);
        return Results.Json(ViewPolicy(season));
    }

    private Task<IResult> SavePolicyAsync(HttpContext h, Guid id, CombatPolicy body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.policy", (season, member, operation) =>
        {
            SeasonAccess.Owner(season, member.CharacterId);
            ApiFault.Require(body.Version == season.CombatPolicyVersion, 409, "combat_policy_changed", "Refresh the combat settings.");
            ApiFault.Require(body.StatPoints is >= 0 and <= 60,
                422, "invalid_combat_policy", "Choose a stat allowance up to 60.");
            ApiFault.Require(body.BaseMovement is null or (>= 0 and <= CombatPolicy.MaximumBaseMovement),
                422, "invalid_base_movement", $"Choose base movement from 0 to {CombatPolicy.MaximumBaseMovement}.");
            season.BaseMovement = body.BaseMovement ?? season.BaseMovement;
            season.StatPointAllowance = body.StatPoints;
            season.DownedEffectJson = MoodleService.Encode(body.DownedEffect ?? MoodleService.DownedEffect(null), ownership: true);
            if (body.Death is { } rules)
            {
                ApiFault.Require(rules.BaseDc > 0 && rules.Increment >= 0 &&
                    rules.DeathMinutes is >= 1 and <= DeathPolicy.MaxMinutes && rules.WeaknessMinutes is >= 1 and <= DeathPolicy.MaxMinutes,
                    422, "death_settings", "Choose a positive DC, nonnegative increase and durations from one minute to one year.");
                MoodleService.Encode(rules.DeadMoodle(), ownership: true);
                MoodleService.Encode(rules.WeaknessMoodle(), ownership: true);
                season.DeathPolicyJson = JsonSerializer.Serialize(rules);
            }
            season.CombatPolicyVersion++;
            operation.Summary = "Updated combat rules and death Moodles.";
            return Task.FromResult(ViewPolicy(season));
        }, ct);

    private Task<IResult> AllocateAsync(HttpContext h, Guid id, CombatAllocation body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.stats", async (season, member, operation) =>
        {
            var sheet = await SheetAsync(id, member.CharacterId, true, ct);
            CheckVersion(sheet, body.Version);
            var points = body.Points;
            ApiFault.Require(points is { Length: 6 } && points.All(x => x is >= 0 and <= CombatRules.PointBuyMaximum - CombatRules.BaseScore)
                && points.Any(x => x > 0)
                && points.Select((amount, i) => amount == 0 || (CombatRules.BaseScore + sheet.Allocated[i] + amount <= CombatRules.PointBuyMaximum
                    && CharacterProgression.Score(sheet, i) + amount <= CombatRules.MaximumScore)).All(valid => valid),
                422, "invalid_stat_allocation", "Point buy stops at 15, and the total ability score cannot exceed 20.");
            var cost = points!.Select((amount, i) => CombatRules.AllocationCost(CombatRules.BaseScore + sheet.Allocated[i], amount)).Sum();
            ApiFault.Require(cost <= Available(season, sheet), 422, "invalid_stat_allocation", "The allocation exceeds your remaining point-buy budget.");
            var oldMaximum = MaximumHp(sheet);
            sheet.Allocated = sheet.Allocated.Select((amount, i) => amount + points[i]).ToArray();
            ApplyMaximumHpChange(sheet, oldMaximum);
            sheet.Version++;
            operation.Summary = $"Spent {cost} point-buy points.";
            return await ViewAsync(season, member, sheet, ct);
        }, ct);

    private static void CheckVersion(CombatSheetRow sheet, int version) =>
        ApiFault.Require(sheet.Version == version, 409, "combat_sheet_changed", "Refresh your character before applying changes.");

    private Task<IResult> EquipAsync(HttpContext h, Guid id, CombatEquip body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.equipment", async (season, member, operation) =>
        {
            var sheet = await SheetAsync(id, member.CharacterId, true, ct);
            CheckVersion(sheet, body.Version);
            var potionSlot = -1;
            for (var index = 0; index < CombatEquip.MaximumPotionSlots; index++)
                if (body.Slot == CombatEquip.PotionSlot(index)) potionSlot = index;
            if (potionSlot >= 0)
            {
                ApiFault.Require(potionSlot < SeasonClassService.PotionCapacity(season, member), 409,
                    "potion_slot_unavailable", "Your selected classes do not grant this potion slot.");
                await EquipPotionAsync(sheet, potionSlot, body.HoldingId, ct);
            }
            else
                await EquipGearAsync(season, member, sheet, body.Slot, body.HoldingId, ct);
            sheet.Version++;
            operation.Summary = "Updated equipped " + body.Slot + ".";
            return await ViewAsync(season, member, sheet, ct);
        }, ct);

    private async Task EquipPotionAsync(CombatSheetRow sheet, int index, Guid? holdingId, CancellationToken ct)
    {
        if (holdingId is { } id)
        {
            ApiFault.Require(await db.Holdings.AnyAsync(x => x.CommunityId == sheet.CommunityId && x.CharacterId == sheet.CharacterId
                && x.Id == id && CraftingTypes.Alchemy.Contains(x.TypeId) && x.Quantity > x.Reserved, ct),
                409, "potion_unavailable", "Choose an available Alchemy stack in your own inventory.");
            // Move an already equipped stack when it is assigned to another slot.
            var previous = Array.IndexOf(sheet.EquippedPotionIds, holdingId);
            if (previous >= 0) sheet.EquippedPotionIds[previous] = null;
        }
        sheet.EquippedPotionIds[index] = holdingId;
    }

    private async Task EquipGearAsync(CommunityRow season, MembershipRow member, CombatSheetRow sheet, string slot, Guid? id, CancellationToken ct)
    {
        ApiFault.Require(slot is "weapon" or "armor" or "offhand" or CraftingTypes.TempArmor,
            422, "invalid_slot", "Choose Weapon, Armor, Off-hand, Temp Armor or a potion slot.");
        var gear = await GearAsync(sheet, id, slot == "offhand" ? "shield" : slot, ct);
        ApiFault.Require(id == null || gear != null, 409, "gear_unavailable", "Choose an available item that fits this slot.");
        ApiFault.Require(Equipment.Eligible(season, member, sheet, gear?.Gear?.Requirements),
            409, "gear_requirements", "Your permanent stats, classes or proficiencies do not meet this item's requirements.");
        switch (slot)
        {
            case "weapon":
                sheet.WeaponId = id;
                if (gear?.Gear.TwoHanded == true) sheet.OffHandId = null;
                break;
            case "armor":
                sheet.ArmorId = id;
                break;
            case CraftingTypes.TempArmor:
                sheet.TempArmorId = id;
                break;
            case "offhand":
                if (id != null)
                    ApiFault.Require((await GearAsync(sheet, sheet.WeaponId, "weapon", ct, includeReserved: true))?.Gear.TwoHanded != true,
                        409, "offhand_occupied", "The equipped two-handed weapon occupies your off-hand.");
                sheet.OffHandId = id;
                break;
        }
    }

    private static void ValidateDestination(string destination) =>
        ApiFault.Require(destination == "" || ItemText.Destination(destination), 422, "invalid_chat_destination",
            "Choose a supported chat channel.");

    private static CombatRoll Roll(CombatSheetRow sheet, string ability, ActiveCombatEffect[] active, int proficiency = 0, int statusModifier = 0)
    {
        var modifier = Modifier(sheet, ability, active);
        var die = RandomNumberGenerator.GetInt32(1, 21);
        return new(ability, die, modifier, proficiency, die + modifier + proficiency + statusModifier, statusModifier);
    }

    private Task<IResult> CheckAsync(HttpContext h, Guid id, CombatCheck body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.check", async (season, member, operation) =>
        {
            ValidateDestination(body.Destination);
            var active = await effects.ActiveModifiersAsync(id, member.CharacterId, ct);
            var roll = Roll(await SheetAsync(id, member.CharacterId, false, ct), body.Ability, active,
                statusModifier: EffectTotal(active, "check", body.Ability));
            operation.Summary = $"{roll.Ability} check: {roll.Total}.";
            return roll;
        }, ct);

    private Task<IResult> AttackAsync(HttpContext h, Guid id, CombatAttack body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.attack", async (season, member, operation) =>
        {
            ValidateDestination(body.Destination);
            ApiFault.Require(!member.CombatRestricted, 403, "combat_restricted", "You do not have permission to attack.");
            ApiFault.Require(member.CharacterId != body.TargetId, 422, "invalid_target", "Select another character.");
            var targetId = body.TargetId == Guid.Empty ? (Guid?)null : body.TargetId;
            var enemy = await GetSessionTargetAsync(season, member.CharacterId, body.SessionId, targetId, body.EnemyId, ct);
            ApiFault.Require(enemy != null || targetId.HasValue, 422, "invalid_target", "Choose a target to attack.");
            var targetMember = targetId is { } other ? await seasons.TargetAsync(id, other, true, ct) : null;
            var attacker = await SheetAsync(id, member.CharacterId, false, ct);
            ApiFault.Require(attacker.HitPoints > 0, 409, "attacker_downed", "A Downed character cannot attack.");
            var weapon = await GearAsync(attacker, attacker.WeaponId, "weapon", ct);
            var target = targetMember != null ? await SheetAsync(id, targetMember.CharacterId, false, ct) : null;
            ApiFault.Require((enemy?.Stats.HitPoints ?? target!.HitPoints) > 0, 409, "target_downed", "That unit is already Downed.");
            var previousHp = enemy?.Stats.HitPoints ?? target!.HitPoints;
            var ac = enemy?.ArmorClass ?? await TargetArmorClassAsync(target!, ct);
            var attack = await AttackProfileAsync(season, member, attacker, weapon, ct);
            var die = RandomNumberGenerator.GetInt32(1, 21);
            var roll = new CombatRoll(attack.Ability, die, attack.AbilityModifier, attack.Proficiency, die + attack.Accuracy, attack.StatusModifier);
            var hit = CombatRules.Hits(roll.Die, roll.Total, ac);
            var critical = roll.Die == 20;
            var diceCount = hit ? CombatRules.DamageDiceCount(attack.DamageDiceCount, critical) : 0;
            var rolledDamage = RollDice(diceCount, attack.DamageDiceSides);
            var damage = hit ? CombatRules.Damage(rolledDamage, attack.DamageBonus) : 0;
            var armor = default(ArmorDamage);
            var stayedStanding = false;
            if (damage > 0 && target != null) (stayedStanding, armor) = await ApplyDamageAsync(season, targetMember!, target, damage, ct);
            if (enemy != null && damage > 0) armor = enemy.Damage(damage);
            var triggered = hit && weapon != null ? await ApplyWeaponEffects(id, weapon.Gear, enemy, target, ct) : [];
            enemy?.Save();
            var names = await db.Characters.Where(c => c.Id == member.CharacterId || c.Id == body.TargetId)
                .ToDictionaryAsync(c => c.Id, c => c.DisplayName, ct);
            var targetName = enemy?.Stats.Name ?? names[body.TargetId];
            var hp = enemy?.Stats.HitPoints ?? target!.HitPoints;
            var onKill = hp == 0 ? await effects.TriggerOnKillAsync(id, member.CharacterId, ct) : null;
            if (triggered.Count > 0) onKill = string.Join(", ", triggered.Append(onKill).Where(x => x != null));
            operation.SubjectCharacterId = targetId;
            operation.Summary = hit ? $"Hit {targetName} with {attack.Weapon} for {damage} damage." : $"Missed {targetName} with {attack.Weapon}.";
            if (armor != null) operation.Summary += " " + ArmorSummary(armor) + ".";
            if (onKill != null) operation.Summary += " " + onKill + ".";
            return new CombatHit(names[member.CharacterId], targetName, attack.Weapon, roll, ac, hit, critical,
                damage, hp, hp == 0, rolledDamage, diceCount, attack.DamageDiceSides, stayedStanding, armor, onKill, previousHp - hp);
        }, ct);

    private Task<IResult> HealthAsync(HttpContext h, Guid id, Guid character, CombatHealthEdit body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.health", async (season, member, operation) =>
        {
            SeasonAccess.Action(season, member, "combat.health");
            var target = await seasons.TargetAsync(id, character, true, ct);
            var sheet = await SheetAsync(id, character, true, ct);
            var maximum = CharacterProgression.MaximumHp(sheet, await ConstitutionEffectAsync(id, character, ct));
            var hp = body.RestoreFull ? maximum : body.HitPoints;
            ApiFault.Require(hp >= 0 && hp <= maximum, 422, "invalid_health", $"Choose HP from 0 to {maximum}.");
            if (sheet.HitPoints == 0 && hp > 0) Survive(sheet, season, operation.OccurredAt);
            sheet.HitPoints = hp;
            sheet.Version++;
            operation.SubjectCharacterId = character;
            operation.Summary = $"Set HP to {hp}.";
            return await ViewAsync(season, target, sheet, ct);
        }, ct);

    private static ResetPotionProduct Potion(CommunityRow season, CombatSheetRow sheet) =>
        new(season.ResetPotionVersion, season.ClassResetPrice, season.ResetPotionLimit, sheet.ResetPurchases, sheet.ResetPotions,
            season.ResetPotionName ?? "Character Reset Potion", season.ResetPotionDescription ?? ResetPotionProduct.DefaultDescription, !season.ResetPotionHidden);

    private async Task<IResult> ReadPotionAsync(HttpContext h, Guid id, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var (season, _) = await seasons.RequireAsync(id, actor, ct);
        return Results.Json(Potion(season, await SheetAsync(id, actor, false, ct)));
    }

    private Task<IResult> SavePotionAsync(HttpContext h, Guid id, ResetPotionSettings body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.reset_potion.settings", async (season, member, operation) =>
        {
            SeasonAccess.Owner(season, member.CharacterId);
            ApiFault.Require(body.Version == season.ResetPotionVersion, 409, "reset_product_changed", "Refresh the reset potion settings.");
            ApiFault.Require(body.Price > 0 && body.PerCharacterLimit is >= 0 and <= 1000, 422,
                "invalid_reset_product", "Choose a positive price and a purchase limit between 0 and 1000.");
            if (season.ClassResetPrice != body.Price) season.ClassPolicyVersion++;
            season.ClassResetPrice = body.Price;
            var name = body.Name?.Trim();
            ApiFault.Require(name is not { Length: 0 or > 90 } && name?.Any(char.IsControl) != true
                && body.Description is not { Length: > 1200 }, 422, "invalid_reset_product", "Check the product name and description.");
            season.ResetPotionName = name ?? season.ResetPotionName;
            season.ResetPotionDescription = body.Description?.Trim() ?? season.ResetPotionDescription;
            if (body.Listed is bool listed) season.ResetPotionHidden = !listed;
            season.ResetPotionLimit = body.PerCharacterLimit;
            season.ResetPotionVersion++;
            operation.Summary = "Updated the Character Reset Potion listing.";
            return Potion(season, await SheetAsync(id, member.CharacterId, false, ct));
        }, ct);

    private Task<IResult> BuyPotionAsync(HttpContext h, Guid id, ResetPotionBuy body, CancellationToken ct) =>
        CommandAsync(h, id, body, "combat.reset_potion.buy", async (season, member, operation) =>
        {
            ApiFault.Require(body.Version == season.ResetPotionVersion, 409, "reset_product_changed", "Review the current price and limit.");
            var sheet = await SheetAsync(id, member.CharacterId, true, ct);
            ApiFault.Require(!season.ResetPotionHidden, 409, "product_unavailable", "This product is hidden.");
            ApiFault.Require((season.ResetPotionLimit == 0 || sheet.ResetPurchases < season.ResetPotionLimit)
                && sheet.ResetPurchases < int.MaxValue, 409, "reset_purchase_limit", "You reached your season purchase limit.");
            CurrencyAccounts.Apply(member, -season.ClassResetPrice);
            ShopService.CreditSeason(season, season.ClassResetPrice);
            sheet.ResetPurchases++;
            sheet.ResetPotions++;
            sheet.Version++;
            operation.Summary = "Purchased a Character Reset Potion.";
            return Potion(season, sheet);
        }, ct);

    private Task<IResult> UsePotionAsync(HttpContext h, Guid id, CancellationToken ct) =>
        CommandAsync(h, id, null, "combat.reset", async (season, member, operation) =>
        {
            var sheet = await SheetAsync(id, member.CharacterId, true, ct);
            ApiFault.Require(sheet.ResetPotions > 0, 409, "reset_potion_required", "You need a Character Reset Potion from the Shop.");
            ApiFault.Require(sheet.Allocated.Any(x => x != 0) || member.ClassIds.Length > 0, 409, "reset_empty", "Your character has no stat allocations or classes to reset.");
            sheet.ResetPotions--;
            var oldMaximum = MaximumHp(sheet);
            sheet.Allocated = new int[6];
            ApplyMaximumHpChange(sheet, oldMaximum);
            sheet.Version++;
            member.ClassIds = [];
            await Equipment.RecheckAsync(db, season, member, ct);
            member.ClassCapabilities = [];
            member.ClassSelectionVersion++;
            Array.Clear(sheet.EquippedPotionIds);
            operation.Summary = "Used a Character Reset Potion to clear stat allocations and selected classes.";
            return await ViewAsync(season, member, sheet, ct);
        }, ct);

    private async Task<IResult> CommandAsync<T>(HttpContext h, Guid seasonId, object? body, string kind,
        Func<CommunityRow, MembershipRow, OperationRow, Task<T>> apply, CancellationToken ct)
    {
        var actor = (await sessions.GetAsync(h, ct)).CharacterId;
        var scope = "character:" + actor;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CommandStore.LockAsync(db, [scope, "season:" + seasonId], ct);
        var (season, member) = await seasons.RequireAsync(seasonId, actor, ct);
        var replay = await commands.ReplayAsync(h, scope, body, ct);
        if (replay != null) return commands.Replay(replay);
        var op = commands.New(h, scope, body, actor, seasonId, kind);
        op.SubjectCharacterId = actor;
        var sessionId = body switch { DeathSave save => save.SessionId, CombatAttack attack => attack.SessionId, SkillUse skill => skill.SessionId, _ => null };
        if (body is CombatAttack or SkillUse or CombatCheck)
        {
            ApiFault.Require((await SheetAsync(seasonId, actor, false, ct)).HitPoints > 0,
                409, "downed", "You cannot act at 0 HP.");
            var token = body switch { CombatAttack attack => attack.TurnId, SkillUse skill => skill.TurnId, CombatCheck check => check.TurnId, _ => null };
            var battleRoom = await PlaySessionService.BattleFor(db, seasonId, actor, ct);
            if (battleRoom != null)
            {
                ApiFault.Require(body is CombatCheck || sessionId == battleRoom.Id, 409, "use_board", "Use the Session board during combat.");
                sessionId = battleRoom.Id;
                var battle = PlaySessionService.Turns(battleRoom)!;
                PlaySessionService.CheckTurn(battle, token, actor);
                if (body is CombatAttack strike)
                {
                    var attacker = await SheetAsync(seasonId, actor, false, ct);
                    var weapon = await GearAsync(attacker, attacker.WeaponId, "weapon", ct);
                    RequireRange(battleRoom, actor, strike.TargetId, strike.EnemyId, weapon?.Gear.Range ?? 1);
                }
                PlaySessionService.Store(battleRoom, battle with { Acted = true });
            }
            else
            {
                ApiFault.Require(token == null, 409, "turn_changed", "The encounter changed. Refresh the session.");
                var recipient = body switch { CombatAttack a => a.TargetId, SkillUse s => s.TargetId, _ => (Guid?)null };
                if (recipient is { } target && target != Guid.Empty && target != actor)
                    ApiFault.Require(await PlaySessionService.BattleFor(db, seasonId, target, ct) == null,
                        409, "already_fighting", "This player is fighting in another session.");
                if (sessionId is { } sid)
                    ApiFault.Require((await db.PlaySessions.FindAsync([seasonId, sid], ct))?.Encounter == null,
                        409, "not_in_lineup", "Only participants in initiative can act.");
            }
            ApiFault.Require(!(await effects.ActiveModifiersAsync(seasonId, actor, ct)).Any(e => e.Kind == StatusEffect.Stun),
                409, "stunned", "You are stunned and cannot act.");
        }
        var value = await apply(season, member, op);
        await PlaySessionService.RecordRoll(db, op, value, sessionId, ct);
        var result = await commands.SaveAsync(h, op, new CommandResult<T>(op.Id, value), ct);
        await transaction.CommitAsync(ct);
        return result;
    }
}
