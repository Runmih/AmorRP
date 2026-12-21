using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Moodles;

internal static class CarriedItemEffects
{
    internal sealed record Active(Guid DefinitionId, StatusEffect Effect);

    internal static async Task<Active[]> ReadAsync(AmorDbContext db, Guid season, Guid character, CancellationToken ct) =>
        (await ReadAsync(db, season, [character], ct))[character].ToArray();

    internal static async Task<ILookup<Guid, Active>> ReadAsync(AmorDbContext db, Guid season, Guid[] characters, CancellationToken ct)
    {
        var carried = await (from holding in db.Holdings.AsNoTracking()
                             join revision in db.DefinitionRevisions.AsNoTracking()
                                 on new { holding.CommunityId, holding.DefinitionId, holding.DefinitionRevision }
                                 equals new { revision.CommunityId, DefinitionId = (Guid?)revision.DefinitionId, DefinitionRevision = (int?)revision.Revision }
                             where holding.CommunityId == season && characters.Contains(holding.CharacterId) && holding.Quantity > 0
                                 && CraftingTypes.RewardItems.Contains(holding.TypeId) && revision.AppliesWhileCarried
                             select new { holding.CharacterId, revision.DefinitionId, revision.Revision, revision.StatusEffectJson }).Distinct().ToArrayAsync(ct);

        // A design can have several stacks and revisions. Use its newest carried passive revision.
        var active = new List<(Guid Character, Active Effect)>();
        foreach (var design in carried.GroupBy(revision => (revision.CharacterId, revision.DefinitionId)))
        {
            var revision = design.MaxBy(item => item.Revision)!;
            if (StatusEffectService.Decode(revision.StatusEffectJson) is { CanApplyWhileCarried: true } effect)
                active.Add((revision.CharacterId, new(revision.DefinitionId, effect)));
        }
        return active.ToLookup(row => row.Character, row => row.Effect);
    }
}
