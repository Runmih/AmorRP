using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
using AmorRP.Server.Features.Moodles;
using AmorRP.Server.Features.Seasons;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Combat;

internal static class Equipment
{
    internal static Guid[] GearIds(CombatSheetRow sheet) =>
        new[] { sheet.WeaponId, sheet.ArmorId, sheet.OffHandId, sheet.TempArmorId }.OfType<Guid>().ToArray();

    internal static async Task<Guid[]> WornAsync(AmorDbContext db, Guid season, Guid actor, CancellationToken ct)
    {
        var sheet = await db.CombatSheets.FindAsync([season, actor], ct);
        return sheet == null ? [] : [.. GearIds(sheet), .. sheet.EquippedPotionIds.OfType<Guid>()];
    }

    internal static async Task<(Guid Character, Guid Holding, CombatGear Gear)[]> ReadAsync(
        AmorDbContext db, Guid season, CombatSheetRow[] sheets, CancellationToken ct)
    {
        var ids = sheets.SelectMany(GearIds).Distinct().ToArray();
        if (ids.Length == 0) return [];
        var data = await (from h in db.Holdings
                          join v in db.DefinitionRevisions on new { h.CommunityId, h.DefinitionId, h.DefinitionRevision }
                            equals new { v.CommunityId, DefinitionId = (Guid?)v.DefinitionId, DefinitionRevision = (int?)v.Revision }
                          where h.CommunityId == season && ids.Contains(h.Id) && h.Quantity > h.Reserved
                          select new { h.CharacterId, h.Id, v.GearJson }).ToArrayAsync(ct);
        return data.Where(x => x.GearJson != null).Select(x => (x.CharacterId, x.Id, CombatService.Gear(x.GearJson)!)).ToArray();
    }

    internal static async Task<IEnumerable<Guid>> SkillsAsync(AmorDbContext db, CombatSheetRow sheet, CancellationToken ct) =>
        (await ReadAsync(db, sheet.CommunityId, [sheet], ct)).SelectMany(x => x.Gear.GrantedSkills ?? []);

    internal static bool Eligible(CommunityRow season, MembershipRow member, CombatSheetRow sheet, EquipmentRequirements? req)
    {
        if (req == null) return true;
        var classes = SeasonClassService.Selected(season, member).ToArray();
        return (req.Classes.Length == 0 || classes.Any(c => req.Classes.Contains(c.Id)))
            && req.Proficiencies.All(type => classes.Any(c => c.WeaponProficiencies?.Contains(type) == true))
            && req.Scores.All(pair => CharacterProgression.Score(sheet, Array.IndexOf(CombatRules.Abilities.ToArray(), pair.Key)) >= pair.Value);
    }

    internal static async Task ValidateAsync(CommunityRow season, CombatGear gear, StatusEffectService effects, CancellationToken ct)
    {
        var req = gear.Requirements;
        ApiFault.Require(gear.Range is >= 1 and <= 64 && gear.DexterityCap is null or >= -1 and <= 50 &&
            (req == null || req.Scores != null && req.Classes != null && req.Proficiencies != null &&
             req.Scores.All(x => CombatRules.Abilities.Contains(x.Key) && x.Value is >= 1 and <= CombatRules.MaximumScore)
             && req.Classes.All(id => SeasonClassService.Classes(season).Any(c => c.Id == id))
             && req.Proficiencies.All(CombatRules.WeaponTypes.Contains)), 422, "invalid_requirements", "Check range, armor and equipment requirements.");
        var skills = gear.GrantedSkills ?? [];
        var worn = gear.EquippedEffects ?? [];
        var hit = gear.HitEffects ?? [];
        ApiFault.Require(skills.Length <= 32 && skills.Distinct().Count() == skills.Length
            && skills.All(id => CombatService.Library(season).Skills.Any(skill => skill.Id == id))
            && worn.Length <= 32 && hit.Length <= 32 && (hit.Length == 0 || gear.Form == "melee")
            && worn.All(x => x != null) && hit.All(x => x != null)
            && worn.DistinctBy(x => x.Id).Count() == worn.Length && hit.DistinctBy(x => x.Id).Count() == hit.Length,
            422, "invalid_gear_links", "Choose distinct effects and abilities.");
        foreach (var link in worn)
            ApiFault.Require(await effects.FindAsync(season.Id, link, ct) is { } passive && passive.Supports(EffectUse.Equipment),
                422, "invalid_worn_effect", "Use a persistent modifier or Moodle while equipped.");
        foreach (var link in hit)
            ApiFault.Require(await effects.FindAsync(season.Id, link, ct) is { } status && status.Supports(EffectUse.WeaponHit), 422, "invalid_hit_effect", "Choose an existing effect.");
    }

    internal static async Task RecheckAsync(AmorDbContext db, CommunityRow season, MembershipRow member, CancellationToken ct)
    {
        if (await db.CombatSheets.FindAsync([season.Id, member.CharacterId], ct) is not { } sheet) return;
        foreach (var item in await ReadAsync(db, season.Id, [sheet], ct))
        {
            if (Eligible(season, member, sheet, item.Gear.Requirements)) continue;
            Unequip(sheet, item.Holding);
        }
    }

    private static void Unequip(CombatSheetRow sheet, Guid id)
    {
        if (sheet.WeaponId == id) sheet.WeaponId = null;
        if (sheet.ArmorId == id) sheet.ArmorId = null;
        if (sheet.OffHandId == id) sheet.OffHandId = null;
        if (sheet.TempArmorId == id) sheet.TempArmorId = null;
        sheet.Version++;
    }

    internal static async Task ReviseAsync(AmorDbContext db, CommunityRow season, DefinitionRevisionRow revision, CancellationToken ct)
    {
        var copies = await db.Holdings.Where(h => h.CommunityId == season.Id && h.DefinitionId == revision.DefinitionId && h.Quantity > 0).ToArrayAsync(ct);
        var gear = CombatService.Gear(revision.GearJson);
        foreach (var copy in copies)
        {
            copy.DefinitionRevision = revision.Revision;
            copy.Name = revision.Name;
            copy.CategoryId = revision.CategoryId;
            copy.Version++;
            if (gear == null) continue;
            if (copy.ArmorPoints is { } points) copy.ArmorPoints = Math.Min(points, gear.Value);
            var sheet = await db.CombatSheets.FindAsync([season.Id, copy.CharacterId], ct);
            if (sheet == null || !GearIds(sheet).Contains(copy.Id)) continue;
            var member = await db.Memberships.SingleAsync(m => m.CommunityId == season.Id && m.CharacterId == copy.CharacterId, ct);
            if (!Eligible(season, member, sheet, gear.Requirements)) Unequip(sheet, copy.Id);
            else
            {
                if (gear.TwoHanded) sheet.OffHandId = null;
                sheet.Version++;
            }
        }
    }
}
