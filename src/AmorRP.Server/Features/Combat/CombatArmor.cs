using AmorRP.Contracts.Combat;
using AmorRP.Core.Items;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Combat;

public sealed partial class CombatService
{
    private sealed record Reinforcement(HoldingRow Holding, int Maximum)
    {
        public int Points => Holding.ArmorPoints ?? Maximum;
        public int Available => Holding.Quantity - Holding.Reserved;
    }

    private async Task<Reinforcement?> TempArmorAsync(CombatSheetRow sheet, CancellationToken ct)
    {
        if (sheet.TempArmorId is not { } id) return null;
        var item = await (from holding in db.Holdings
            join revision in db.DefinitionRevisions
                on new { holding.CommunityId, holding.DefinitionId, Revision = holding.DefinitionRevision }
                equals new { revision.CommunityId, DefinitionId = (Guid?)revision.DefinitionId, Revision = (int?)revision.Revision }
            where holding.CommunityId == sheet.CommunityId && holding.Id == id && holding.CharacterId == sheet.CharacterId
                && holding.TypeId == CraftingTypes.TempArmor
            select new { Holding = holding, revision.GearJson }).SingleOrDefaultAsync(ct);
        return item != null && item.Holding.Quantity > item.Holding.Reserved && Gear(item.GearJson) is { Value: > 0 } gear
            ? new(item.Holding, gear.Value) : null;
    }

    private async Task<ArmorProtection?> ProtectionAsync(Guid season, Guid character, Reinforcement? item, CancellationToken ct)
    {
        var (points, maximum) = await effects.SpellArmorAsync(season, character, ct);
        return item == null && points == 0 ? null : new(item?.Points ?? 0, item?.Maximum ?? 0, points, maximum);
    }

    internal async Task<ArmorProtection?> ProtectionAsync(Guid season, Guid character, CombatSheetRow? sheet, CancellationToken ct) =>
        await ProtectionAsync(season, character, sheet == null ? null : await TempArmorAsync(sheet, ct), ct);

    private async Task<ArmorDamage?> AbsorbArmorAsync(CommunityRow season, CombatSheetRow sheet, int damage, CancellationToken ct)
    {
        var absorbed = await effects.AbsorbSpellArmorAsync(season.Id, sheet.CharacterId, damage, ct);
        var spill = damage - absorbed;
        var shattered = false;
        if (spill > 0 && await TempArmorAsync(sheet, ct) is { } item)
        {
            var itemAbsorbed = Math.Min(item.Points, spill);
            absorbed += itemAbsorbed;
            var points = item.Points - itemAbsorbed;
            shattered = points == 0;
            var holding = item.Holding;
            holding.ArmorPoints = shattered ? null : points;
            if (shattered)
            {
                holding.Quantity--;
                if (holding.Quantity == 0) sheet.TempArmorId = null;
            }
            holding.Version++;
            season.InventoryVersion++;
        }
        return absorbed == 0 ? null : new(absorbed, shattered);
    }

    internal static string ArmorSummary(ArmorDamage armor) => armor.Shattered
        ? $"Armor absorbed {armor.Absorbed} and a reinforcement shattered"
        : $"Armor absorbed {armor.Absorbed}";
}
