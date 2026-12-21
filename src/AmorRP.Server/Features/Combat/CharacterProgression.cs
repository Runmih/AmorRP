using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Combat;
using AmorRP.Server.Features.Inventory;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Combat;

public sealed class CharacterProgression(AmorDbContext db, TimeProvider time)
{
    internal static async Task<CombatSheetRow> SheetAsync(AmorDbContext db, Guid season, Guid character, bool write, CancellationToken ct)
    {
        var sheet = await db.CombatSheets.FindAsync([season, character], ct);
        if (sheet != null) return sheet;
        sheet = new CombatSheetRow { CommunityId = season, CharacterId = character };
        if (write) db.CombatSheets.Add(sheet);
        return sheet;
    }

    internal static int Score(CombatSheetRow sheet, int index) => CombatRules.BaseScore + sheet.Allocated[index] + sheet.PermanentScores[index];
    internal static int MaximumHp(CombatSheetRow sheet, int constitutionEffect = 0) =>
        CombatRules.HitPointMaximum(ProgressionRules.EffectiveScore(Score(sheet, CombatRules.ConstitutionIndex), constitutionEffect)) + sheet.BonusHitPoints;
    internal static int MaximumAp(CombatSheetRow sheet) => CharacterVitals.DefaultAbilityPoints + sheet.BonusAbilityPoints;

    internal async Task<string> ApplyInstantAsync(Guid season, Guid character, StatusEffect effect, CancellationToken ct, int constitutionEffect = 0)
    {
        if (effect.Modifier == "recover") return await RecoverAsync(season, character, effect, ct, constitutionEffect);

        var sheet = await SheetAsync(db, season, character, true, ct);
        ApiFault.Require(!sheet.AppliedUpgrades.Contains(effect.Id), 409, "upgrade_already_used", "This character already received that permanent upgrade this season.");
        var beforeMaxHp = MaximumHp(sheet);
        switch (effect.Resource)
        {
            case ProgressionRules.ArmorClass:
                sheet.BonusArmorClass = Increase(sheet.BonusArmorClass, effect.Amount);
                break;
            case ProgressionRules.Health:
                sheet.BonusHitPoints = Increase(sheet.BonusHitPoints, effect.Amount);
                break;
            case ProgressionRules.AbilityPoints:
                sheet.BonusAbilityPoints = Increase(sheet.BonusAbilityPoints, effect.Amount);
                sheet.AbilityPoints = (int)Math.Min(int.MaxValue, (long)sheet.AbilityPoints + effect.Amount);
                break;
            case ProgressionRules.Movement:
                sheet.BonusMovement = Increase(sheet.BonusMovement, effect.Amount);
                break;
            case ProgressionRules.PointBuy:
                sheet.BonusPoints = Increase(sheet.BonusPoints, effect.Amount, CombatRules.MaximumBonusPoints);
                break;
            default:
                var ability = ProgressionRules.AbilityIndex(effect.Resource);
                if (ability >= 0)
                {
                    Increase(Score(sheet, ability), effect.Amount, CombatRules.MaximumScore);
                    sheet.PermanentScores[ability] += effect.Amount;
                }
                else
                {
                    var index = effect.Resource == null ? -1 : ProgressionRules.CraftingIndex(effect.Resource);
                    ApiFault.Require(index >= 0, 422, "invalid_status_effect", "Choose a resource for this upgrade.");
                    var member = await db.Memberships.FindAsync([season, character], ct);
                    member!.CraftingUpgrades[index] = Increase(member.CraftingUpgrades[index], effect.Amount);
                }
                break;
        }
        if (sheet.HitPoints > 0) sheet.HitPoints = (int)Math.Min(int.MaxValue, (long)sheet.HitPoints + MaximumHp(sheet) - beforeMaxHp);
        sheet.AppliedUpgrades = [.. sheet.AppliedUpgrades, effect.Id];
        sheet.Version++;
        return $"Permanently gained +{effect.Amount} {ProgressionRules.ResourceName(effect.Resource)}";
    }

    private async Task<string> RecoverAsync(Guid season, Guid character, StatusEffect effect, CancellationToken ct, int constitutionEffect)
    {
        int restored;
        if (effect.Resource is ProgressionRules.Health or ProgressionRules.AbilityPoints)
        {
            var sheet = await SheetAsync(db, season, character, true, ct);
            var hp = effect.Resource == ProgressionRules.Health;
            var current = hp ? sheet.HitPoints : sheet.AbilityPoints;
            var maximum = hp ? MaximumHp(sheet, constitutionEffect) : MaximumAp(sheet);
            restored = ProgressionRules.RecoveryAmount(current, maximum, effect.Amount, effect.RestoreFull, effect.AllowOverflow);
            if (hp) sheet.HitPoints += restored;
            else sheet.AbilityPoints += restored;
            if (restored > 0) sheet.Version++;
        }
        else
        {
            var community = (await db.Seasons.FindAsync([season], ct))!;
            var member = (await db.Memberships.FindAsync([season, character], ct))!;
            restored = await InventoryService.RecoverQuotaAsync(db, community, member, effect, time.GetUtcNow(), ct);
        }
        return $"Restored {restored} {ProgressionRules.ResourceName(effect.Resource)}";
    }

    private static int Increase(int value, int increase, int limit = ProgressionRules.MaximumPermanentBonus)
    {
        ApiFault.Require(increase > 0 && value <= limit - increase, 409, "upgrade_limit", $"This upgrade would exceed the supported maximum ({limit}).");
        return value + increase;
    }

    internal async Task<string> LearnAsync(CommunityRow season, Guid actor, Guid skillId, CancellationToken ct)
    {
        var skill = CombatService.Library(season).Skills.FirstOrDefault(skill => skill.Id == skillId)
            ?? throw new ApiFault(409, "tome_skill_unavailable", "The ability taught by this tome is unavailable.");
        var sheet = await SheetAsync(db, season.Id, actor, true, ct);
        ApiFault.Require(!sheet.LearnedSkills.Contains(skillId), 409, "tome_already_learned", "This character has already learned that ability from a tome.");
        sheet.LearnedSkills = [.. sheet.LearnedSkills, skillId];
        sheet.Version++;
        return $"Learned {skill.Name}";
    }
}
