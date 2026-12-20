using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RewardItemDefinitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO categories ("CommunityId", "Id", "Name", "AllowedTypeIds", "Retired", "Version")
                SELECT s."Id", gen_random_uuid(), item.name, ARRAY[item.type], FALSE, 1
                FROM communities s CROSS JOIN (VALUES ('Other', 'other'), ('Supply', 'supply')) item(name, type)
                WHERE NOT EXISTS (
                    SELECT 1 FROM categories c
                    WHERE c."CommunityId" = s."Id" AND item.type = ANY(c."AllowedTypeIds"));
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings");

            migrationBuilder.AddColumn<bool>(
                name: "AppliesWhileCarried",
                table: "definition_revisions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""
                ALTER TABLE combat_sheets
                    DROP CONSTRAINT ck_combat_hp,
                    DROP CONSTRAINT ck_combat_ap,
                    ADD CONSTRAINT ck_combat_hp CHECK ("HitPoints" >= 0),
                    ADD CONSTRAINT ck_combat_ap CHECK ("AbilityPoints" >= 0);
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings",
                sql: "(\"TypeId\" IN ('potion','poison','explosive','drug','medicine','meal','drink','dessert','alchemy-supplies','cooking-supplies','weapon','armor','shield','tome','other','supply') AND \"DefinitionId\" IS NOT NULL AND \"DefinitionRevision\" IS NOT NULL AND \"LetterId\" IS NULL) OR (\"TypeId\" IN ('letter','book','note') AND \"LetterId\" IS NOT NULL AND \"DefinitionId\" IS NULL AND \"DefinitionRevision\" IS NULL AND \"Quantity\" <= 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM item_definitions WHERE "TypeId" IN ('other', 'supply')) THEN
                        RAISE EXCEPTION 'Reward item definitions are in use. Restore a matching backup to downgrade.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings");

            migrationBuilder.DropColumn(
                name: "AppliesWhileCarried",
                table: "definition_revisions");

            migrationBuilder.Sql("""
                ALTER TABLE combat_sheets
                    DROP CONSTRAINT ck_combat_hp,
                    DROP CONSTRAINT ck_combat_ap,
                    ADD CONSTRAINT ck_combat_hp CHECK ("HitPoints" BETWEEN 0 AND 20 + floor(("Allocated"[3] + "PermanentScores"[3] - 2) / 2.0) + "BonusHitPoints"),
                    ADD CONSTRAINT ck_combat_ap CHECK ("AbilityPoints" BETWEEN 0 AND 10 + "BonusAbilityPoints");
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings",
                sql: "(\"TypeId\" IN ('potion','poison','explosive','drug','medicine','meal','drink','dessert','alchemy-supplies','cooking-supplies','weapon','armor','shield','tome') AND \"DefinitionId\" IS NOT NULL AND \"DefinitionRevision\" IS NOT NULL AND \"LetterId\" IS NULL) OR (\"TypeId\" IN ('letter','book','note') AND \"LetterId\" IS NOT NULL AND \"DefinitionId\" IS NULL AND \"DefinitionRevision\" IS NULL AND \"Quantity\" <= 1)");
        }
    }
}
