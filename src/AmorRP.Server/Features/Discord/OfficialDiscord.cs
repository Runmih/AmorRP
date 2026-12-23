using AmorRP.Contracts.Groups;
using AmorRP.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Features.Discord;

public sealed partial class DiscordRewardsService
{
    private string? OfficialGuild
    {
        get
        {
            var value = config["AMORRP_DISCORD_GUILD_ID"]?.Trim();
            return IsSnowflake(value) ? value : null;
        }
    }

    private Task<Guid?> ActiveIdAsync(CancellationToken ct) =>
        db.Seasons.Where(x => !x.Deleted && x.SeasonState == ActiveSeason).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);

    // Called under LinkLock. A null group identifies the operator-managed server.
    private async Task<DiscordGuildRow> EnsureOfficialAsync(Guid season, CancellationToken ct)
    {
        var id = OfficialGuild!;
        var guild = await db.DiscordGuilds.FindAsync([id], ct);
        if (guild == null)
        {
            guild = new DiscordGuildRow { GuildId = id };
            db.DiscordGuilds.Add(guild);
        }
        if (guild.GroupId.HasValue)
        {
            // Promoting a group must not silently enable its channels for the whole season.
            guild.Channels = [];
            guild.Role = guild.LinkedRole = null;
            guild.Paused = false;
        }
        guild.GroupId = null;
        guild.CommunityId = season;
        guild.Active = true;
        guild.LeaveRequested = false;
        return guild;
    }

    // Wait for activation so a draft never takes over the live guild.
    internal static async Task TransferGuildsAsync(AmorDbContext db, Guid next, CancellationToken ct)
    {
        var eligible = await db.Groups.Where(g => g.CommunityId == next && !g.Deleted &&
            g.EnabledFeatures.Contains(GroupCapabilities.Discord)).Select(g => g.Id).ToArrayAsync(ct);
        foreach (var guild in await db.DiscordGuilds.Where(g => g.Active && g.CommunityId != next).ToArrayAsync(ct))
        {
            if (guild.GroupId is not { } group || eligible.Contains(group))
                guild.CommunityId = next;
            else
            {
                guild.Active = false;
                guild.LeaveRequested = true;
            }
        }
    }
}
