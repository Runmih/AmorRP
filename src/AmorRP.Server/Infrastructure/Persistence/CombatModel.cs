using AmorRP.Core.Combat;
using AmorRP.Contracts.Combat;
using Microsoft.EntityFrameworkCore;

namespace AmorRP.Server.Infrastructure.Persistence;

public sealed class CombatSheetRow
{
    public Guid CommunityId { get; set; }
    public Guid CharacterId { get; set; }
    public int Version { get; set; } = 1;
    public int[] Allocated { get; set; } = new int[6];
    public int BonusPoints { get; set; }
    public DateTimeOffset? DeadUntil { get; set; }
    public DateTimeOffset? WeakUntil { get; set; }
    public long Weakness { get; set; }
    public int DeathSuccesses { get; set; }
    public int DeathFailures { get; set; }
    public int HitPoints { get; set; } = CombatRules.StartingHitPoints;
    public int AbilityPoints { get; set; } = CharacterVitals.DefaultAbilityPoints;
    public int BonusAbilityPoints { get; set; }
    public int BonusHitPoints { get; set; }
    public int BonusArmorClass { get; set; }
    public int BonusMovement { get; set; }
    public int[] PermanentScores { get; set; } = new int[6];
    public Guid[] AppliedUpgrades { get; set; } = [];
    public Guid[] LearnedSkills { get; set; } = [];
    public Guid? WeaponId { get; set; }
    public Guid? ArmorId { get; set; }
    public Guid? OffHandId { get; set; }
    public Guid? TempArmorId { get; set; }
    public Guid?[] EquippedPotionIds { get; set; } = new Guid?[AmorRP.Contracts.Combat.CombatEquip.MaximumPotionSlots];
    public int ResetPotions { get; set; }
    public int ResetPurchases { get; set; }
    public DateTimeOffset? StayedStandingPeriod { get; set; }
}

public sealed partial class AmorDbContext
{
    public DbSet<CombatSheetRow> CombatSheets => Set<CombatSheetRow>();

    private static void ConfigureCombat(ModelBuilder model)
    {
        var season = model.Entity<CommunityRow>();
        season.Property(x => x.SkillCatalog).HasDefaultValue("[]");
        season.Property(x => x.SkillLibraryVersion).HasDefaultValue(1);
        model.Entity<MembershipRow>().Property(x => x.BlockedGameplayGrants).HasDefaultValueSql("ARRAY[]::text[]");
        season.Property(x => x.BaseMovement).HasDefaultValue(AmorRP.Contracts.Combat.CombatPolicy.DefaultBaseMovement).HasSentinel(-1);
        season.Property(x => x.StatPointAllowance).HasDefaultValue(CombatRules.DefaultStatPoints).HasSentinel(-1);
        season.Property(x => x.BlacksmithingPoints).HasDefaultValue(10).HasSentinel(-1);
        season.Property(x => x.CombatPolicyVersion).HasDefaultValue(1);
        season.Property(x => x.ResetPotionLimit).HasDefaultValue(1).HasSentinel(-1);
        season.Property(x => x.ResetPotionVersion).HasDefaultValue(1);
        model.Entity<MembershipRow>().Property(x => x.CombatRestricted).HasDefaultValue(false);
        model.Entity<MembershipRow>().Property(x => x.CraftingUpgrades).HasDefaultValueSql("ARRAY[0, 0, 0, 0]");
        model.Entity<CombatSheetRow>(e =>
        {
            e.ToTable("combat_sheets", checks =>
            {
                checks.HasCheckConstraint("ck_combat_hp", "\"HitPoints\" >= 0");
                checks.HasCheckConstraint("ck_combat_ap", "\"AbilityPoints\" >= 0");
                checks.HasCheckConstraint("ck_combat_permanent_scores", "cardinality(\"PermanentScores\") = 6 AND 0 <= ALL(\"PermanentScores\") AND 12 >= ALL(\"PermanentScores\")");
                checks.HasCheckConstraint("ck_combat_allocated", "cardinality(\"Allocated\") = 6 AND 0 <= ALL(\"Allocated\") AND 12 >= ALL(\"Allocated\")");
                checks.HasCheckConstraint("ck_combat_potion_slots",
                    $"cardinality(\"EquippedPotionIds\") = {AmorRP.Contracts.Combat.CombatEquip.MaximumPotionSlots}");
                checks.HasCheckConstraint("ck_combat_points_and_potions", "\"BonusPoints\" BETWEEN 0 AND 60 AND \"ResetPurchases\" >= \"ResetPotions\" AND \"ResetPotions\" >= 0");
            });
            e.Property(x => x.EquippedPotionIds).HasDefaultValueSql(
                $"array_fill(NULL::uuid, ARRAY[{AmorRP.Contracts.Combat.CombatEquip.MaximumPotionSlots}])");
            e.Property(x => x.PermanentScores).HasDefaultValueSql("ARRAY[0, 0, 0, 0, 0, 0]");
            e.Property(x => x.AppliedUpgrades).HasDefaultValueSql("ARRAY[]::uuid[]");
            e.Property(x => x.LearnedSkills).HasDefaultValueSql("ARRAY[]::uuid[]");
            e.Property(x => x.AbilityPoints).HasDefaultValue(CharacterVitals.DefaultAbilityPoints).HasSentinel(-1);
            e.HasKey(x => new { x.CommunityId, x.CharacterId });
            e.HasOne<MembershipRow>().WithMany().HasForeignKey(x => new { x.CommunityId, x.CharacterId }).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
