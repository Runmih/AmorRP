using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Infrastructure.Persistence;

public sealed class BadgeSettingRow
{
    public int Id { get; set; } = 1;
    public int Limit { get; set; } = 3;
    public int Version { get; set; } = 1;
}

public sealed class BadgeDesignRow
{
    public Guid Id { get; set; }
    public Guid CreatorId { get; set; }
    public required string Title { get; set; }
    public required string Text { get; set; }
    public required byte[] Image { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class BadgeAwardRow
{
    public Guid SeasonId { get; set; }
    public Guid DesignId { get; set; }
    public Guid RecipientId { get; set; }
}

public sealed class PlaySessionRow
{
    public Guid SeasonId { get; set; }
    public Guid Id { get; set; }
    public Guid? HostId { get; set; }
    public required string Title { get; set; }
    public int BoardVersion { get; set; } = 1;
    public int GridSize { get; set; } = AmorRP.Contracts.Roleplay.PlaySessionEdit.DefaultGridSize;
    public int GridRows { get; set; } = AmorRP.Contracts.Roleplay.PlaySessionEdit.DefaultGridSize;
    public int CellSize { get; set; } = AmorRP.Contracts.Roleplay.PlaySessionEdit.DefaultCellSize;
    public string Board { get; set; } = "[]";
    public string Figurines { get; set; } = "[]";
    public string Notes { get; set; } = "";
    public int NotesVersion { get; set; } = 1;
    public string? InviteCode { get; set; }
    public string? TerrainPalette { get; set; }
    public string? TerrainLabels { get; set; }
    public string? Encounter { get; set; }
    public string HostNotes { get; set; } = "{}";
}

public sealed class PlaySessionPlayerRow
{
    public Guid SeasonId { get; set; }
    public Guid SessionId { get; set; }
    public Guid CharacterId { get; set; }
    public DateTimeOffset AddedAt { get; set; }
    public DateTimeOffset? JoinedAt { get; set; }
    public DateTimeOffset? SeenAt { get; set; }
    public bool Selected { get; set; }
}

public sealed class PlaySessionRollRow
{
    public Guid SeasonId { get; set; }
    public Guid SessionId { get; set; }
    public Guid Id { get; set; }
    public DateTimeOffset At { get; set; }
    public required string Result { get; set; }
}

public sealed partial class AmorDbContext
{
    public DbSet<BadgeSettingRow> BadgeSettings => Set<BadgeSettingRow>();
    public DbSet<BadgeDesignRow> BadgeDesigns => Set<BadgeDesignRow>();
    public DbSet<BadgeAwardRow> BadgeAwards => Set<BadgeAwardRow>();
    public DbSet<PlaySessionRow> PlaySessions => Set<PlaySessionRow>();
    public DbSet<PlaySessionPlayerRow> PlaySessionPlayers => Set<PlaySessionPlayerRow>();
    public DbSet<PlaySessionRollRow> PlaySessionRolls => Set<PlaySessionRollRow>();

    private static void ConfigureRoleplay(ModelBuilder model)
    {
        model.Entity<BadgeSettingRow>(e =>
        {
            e.ToTable("badge_settings", table => table.HasCheckConstraint("ck_badge_settings", "\"Id\" = 1 AND \"Limit\" BETWEEN 0 AND 100"));
            e.HasKey(x => x.Id);
            e.HasData(new BadgeSettingRow());
        });
        model.Entity<BadgeDesignRow>(e =>
        {
            e.ToTable("badge_designs"); e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CreatorId, x.Id });
            e.Property(x => x.Title).HasMaxLength(80);
            e.Property(x => x.Text).HasMaxLength(300);
            e.Property(x => x.Version).HasDefaultValue(1);
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(x => x.CreatorId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<BadgeAwardRow>(e =>
        {
            e.ToTable("badge_awards"); e.HasKey(x => new { x.SeasonId, x.RecipientId, x.DesignId });
            e.HasOne<MembershipRow>().WithMany().HasForeignKey(x => new { CommunityId = x.SeasonId, CharacterId = x.RecipientId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BadgeDesignRow>().WithMany().HasForeignKey(x => x.DesignId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PlaySessionRow>(e =>
        {
            e.ToTable("play_sessions"); e.HasKey(x => new { x.SeasonId, x.Id });
            e.Property(x => x.Title).HasMaxLength(80);
            e.Property(x => x.Figurines).HasDefaultValue("[]");
            e.HasIndex(x => new { x.SeasonId, x.InviteCode }).IsUnique();
            e.Property(x => x.GridSize).HasDefaultValue(AmorRP.Contracts.Roleplay.PlaySessionEdit.DefaultGridSize);
            e.Property(x => x.GridRows).HasDefaultValue(AmorRP.Contracts.Roleplay.PlaySessionEdit.DefaultGridSize);
            e.Property(x => x.CellSize).HasDefaultValue(AmorRP.Contracts.Roleplay.PlaySessionEdit.DefaultCellSize);
            e.Property(x => x.Notes).HasMaxLength(500).HasDefaultValue("");
            e.Property(x => x.NotesVersion).HasDefaultValue(1);
            e.Property(x => x.HostNotes).HasDefaultValue("{}");
            e.HasOne<CommunityRow>().WithMany().HasForeignKey(x => x.SeasonId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CharacterRow>().WithMany().HasForeignKey(x => x.HostId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PlaySessionPlayerRow>(e =>
        {
            e.ToTable("play_session_players", table => table.HasCheckConstraint("ck_play_session_selected_joined", "NOT \"Selected\" OR \"JoinedAt\" IS NOT NULL")); e.HasKey(x => new { x.SeasonId, x.SessionId, x.CharacterId });
            e.HasIndex(x => new { x.SeasonId, x.CharacterId, x.SessionId });
            e.HasIndex(x => new { x.SeasonId, x.CharacterId }).IsUnique().HasFilter("\"Selected\"");
            e.HasOne<PlaySessionRow>().WithMany().HasForeignKey(x => new { x.SeasonId, Id = x.SessionId }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<MembershipRow>().WithMany().HasForeignKey(x => new { CommunityId = x.SeasonId, x.CharacterId }).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PlaySessionRollRow>(e =>
        {
            e.ToTable("play_session_rolls"); e.HasKey(x => new { x.SeasonId, x.SessionId, x.Id });
            e.HasIndex(x => new { x.SeasonId, x.SessionId, x.At, x.Id });
            e.HasOne<PlaySessionRow>().WithMany().HasForeignKey(x => new { x.SeasonId, Id = x.SessionId }).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
