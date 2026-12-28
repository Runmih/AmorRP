using AmorRP.Contracts.Inventory;
using AmorRP.Server.Infrastructure.Persistence;
using AmorRP.Server.Infrastructure.Security;
using AmorRP.Server.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AmorRP.Server.Features.Inventory;

public sealed class InventoryDelivery(AmorDbContext db, IOptions<ServicePolicyOptions> policy)
{
    // The caller holds the season lock for the entire inventory mutation.
    public async Task<HoldingRow> AddAsync(Guid season, Guid character, DefinitionRow definition,
        DefinitionRevisionRow revision, int quantity, CancellationToken ct)
    {
        var owned = db.Holdings.Where(x => x.CommunityId == season && x.CharacterId == character);
        var holdings = (await owned.Where(x => x.DefinitionId == definition.Id && x.DefinitionRevision == revision.Revision)
            .ToArrayAsync(ct)).ToList();
        var occupiedBefore = holdings.Count(x => x.Quantity > 0);
        var prototype = new HoldingRow { CommunityId = season, TypeId = definition.TypeId, Name = revision.Name,
            CategoryId = revision.CategoryId, DefinitionId = definition.Id, DefinitionRevision = revision.Revision };
        var first = AddToStacks(holdings, character, prototype, revision.MaxStackSize, quantity);
        var extraSlots = holdings.Count(x => x.Quantity > 0) - occupiedBefore;
        if (extraSlots > 0)
        {
            var worn = await Combat.Equipment.WornAsync(db, season, character, ct);
            ApiFault.Require(await owned.CountAsync(x => x.Quantity > 0 && x.LetterId == null && !worn.Contains(x.Id), ct) + extraSlots <= InventorySlots.Capacity,
                409, "inventory_full", "The inventory has 30 item slots. Free a slot before adding another stack.");
            ApiFault.Require(await owned.CountAsync(x => x.Quantity > 0, ct) + extraSlots <= policy.Value.MaxHoldingsPerCharacterCommunity,
                409, "inventory_full", "Inventory holding limit reached.");
        }
        return first;
    }

    public async Task<HoldingRow> ReceiveAsync(List<HoldingRow> inventory, Guid character, HoldingRow source, int quantity, CancellationToken ct)
    {
        var cap = await db.DefinitionRevisions.Where(x => x.CommunityId == source.CommunityId
            && x.DefinitionId == source.DefinitionId && x.Revision == source.DefinitionRevision)
            .Select(x => x.MaxStackSize).SingleAsync(ct);
        return AddToStacks(inventory, character, source, cap, quantity);
    }

    private HoldingRow AddToStacks(List<HoldingRow> inventory, Guid character, HoldingRow source, int? maxStackSize, int quantity)
    {
        var cap = maxStackSize ?? int.MaxValue;
        var matching = inventory.Where(x => x.CharacterId == character && x.DefinitionId == source.DefinitionId
            && x.DefinitionRevision == source.DefinitionRevision).OrderByDescending(x => x.Quantity).ThenBy(x => x.Id).ToArray();
        ApiFault.Require(quantity > 0 && (maxStackSize != null || matching.Length == 0 || (long)matching[0].Quantity + quantity <= cap),
            409, "quantity_overflow", "Item stack is full.");
        HoldingRow? first = null;
        foreach (var stack in matching.Where(x => x.Quantity < cap))
        {
            var added = Math.Min(quantity, cap - stack.Quantity);
            stack.Quantity += added;
            stack.Version++;
            first ??= stack;
            quantity -= added;
            if (quantity == 0) return first;
        }
        ApiFault.Require(((long)quantity + cap - 1) / cap <= policy.Value.MaxHoldingsPerCharacterCommunity,
            409, "inventory_full", "Inventory holding limit reached.");
        while (quantity > 0)
        {
            var added = Math.Min(quantity, cap);
            var stack = new HoldingRow { CommunityId = source.CommunityId, CharacterId = character,
                TypeId = source.TypeId, Name = source.Name, CategoryId = source.CategoryId,
                DefinitionId = source.DefinitionId, DefinitionRevision = source.DefinitionRevision, Quantity = added };
            db.Holdings.Add(stack);
            inventory.Add(stack);
            first ??= stack;
            quantity -= added;
        }
        return first!;
    }

    internal static int CountCarried(IReadOnlyCollection<HoldingRow> inventory, Guid character) =>
        inventory.Count(x => x.CharacterId == character && x.Quantity > 0 && x.LetterId == null);

    public async Task RequireCapacityAsync(Guid season, List<HoldingRow> inventory, Guid character, int previousCarried, CancellationToken ct)
    {
        // Existing over-cap inventories can shrink or exchange stacks without increasing their slot count.
        var worn = await Combat.Equipment.WornAsync(db, season, character, ct);
        var equipped = inventory.Count(x => x.CharacterId == character && x.Quantity > 0 && worn.Contains(x.Id));
        ApiFault.Require(CountCarried(inventory, character) <= Math.Max(InventorySlots.Capacity + equipped, previousCarried),
            409, "inventory_full", "The inventory has 30 item slots. Free a slot before receiving another stack.");
        ApiFault.Require(inventory.Count(x => x.CharacterId == character && x.Quantity > 0) <= policy.Value.MaxHoldingsPerCharacterCommunity,
            409, "inventory_full", "Inventory holding limit reached.");
    }

    public async Task TransferAvailableAsync(Guid season, Guid from, Guid to, HoldingRow[] sources, DateTimeOffset now, CancellationToken ct)
    {
        if (sources.Length == 0) return;
        var inventory = (await db.Holdings.Where(x => x.CommunityId == season && x.CharacterId == to).ToArrayAsync(ct)).ToList();
        var previousCarried = CountCarried(inventory, to);
        foreach (var source in sources)
        {
            var quantity = source.Quantity - source.Reserved;
            ApiFault.Require(source.CommunityId == season && source.CharacterId == from && quantity > 0,
                409, "permit_quote_changed", "The available inventory changed.");
            if (source.LetterId is { } letterId)
            {
                source.CharacterId = to;
                source.Version++;
                (await db.Letters.SingleAsync(x => x.CommunityId == season && x.Id == letterId, ct)).FirstTradedAt ??= now;
                inventory.Add(source);
                continue;
            }
            if (quantity == source.Quantity && source.ArmorPoints is { } worn)
            {
                var received = new HoldingRow { CommunityId = source.CommunityId, CharacterId = to,
                    TypeId = source.TypeId, Name = source.Name, CategoryId = source.CategoryId,
                    DefinitionId = source.DefinitionId, DefinitionRevision = source.DefinitionRevision, Quantity = 1, ArmorPoints = worn };
                db.Holdings.Add(received);
                inventory.Add(received);
                source.ArmorPoints = null;
                if (quantity > 1) await ReceiveAsync(inventory, to, source, quantity - 1, ct);
            }
            else await ReceiveAsync(inventory, to, source, quantity, ct);
            source.Quantity -= quantity;
            source.Version++;
        }
        await RequireCapacityAsync(season, inventory, to, previousCarried, ct);
    }
}
