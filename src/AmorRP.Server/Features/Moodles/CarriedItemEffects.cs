using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Server.Features.Combat;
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
            if (StatusEffectService.Decode(revision.StatusEffectJson) is { } effect && effect.Supports(EffectUse.Carried))
                active.Add((revision.CharacterId, new(revision.DefinitionId, effect)));
        }
        var sheets = await db.CombatSheets.AsTracking().Where(x => x.CommunityId == season && characters.Contains(x.CharacterId)).ToArrayAsync(ct);
        var equipped = await Equipment.ReadAsync(db, season, sheets, ct);
        var links = equipped.SelectMany(x => (x.Gear.EquippedEffects ?? []).Select(link => (x.Character, x.Holding, Link: link))).ToArray();
        if (links.Length != 0)
        {
            var ids = links.Select(x => x.Link.Id).Distinct().ToArray();
            var versions = await db.StatusEffectRevisions.AsNoTracking().Where(row => row.CommunityId == season && ids.Contains(row.Id))
                .ToDictionaryAsync(row => new StatusEffectReference(row.Id, row.Revision), ct);
            foreach (var link in links)
                if (versions.TryGetValue(link.Link, out var row) && StatusEffectService.Decode(row.EffectJson) is { } effect)
                {
                    var bytes = link.Holding.ToByteArray();
                    var key = effect.Id.ToByteArray();
                    for (var j = 0; j < bytes.Length; j++) bytes[j] ^= key[j];
                    active.Add((link.Character, new(new Guid(bytes), effect)));
                }
        }
        return active.ToLookup(row => row.Character, row => row.Effect);
    }
}
