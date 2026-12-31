using AmorRP.Server.Features.Currency;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
namespace AmorRP.Server.Features.Groups;

// Shared by group deletion and community deletion, inside their community lock
// and command transaction. Future group assets extend this settlement boundary.
public sealed class GroupLifecycle(TreasuryLedger ledger, GroupResources resources, AmorDbContext db)
{
    public async Task DisbandAsync(GroupRow group, OperationRow operation, CancellationToken ct)
    {
        if (group.Deleted) return;
        await resources.ReturnStockAsync(group, ct);
        await ledger.ReturnToOwnerAsync(group, operation, ct);
        await AmorRP.Server.Features.Discord.DiscordRewardsService.DisconnectGroupAsync(db, group.CommunityId, group.Id, ct);
        await AmorRP.Server.Features.Seasons.SeasonClassService.RevokeGroupClassesAsync(db, group.CommunityId, group.Id, null, ct);
        group.Deleted = true;
    }
}
