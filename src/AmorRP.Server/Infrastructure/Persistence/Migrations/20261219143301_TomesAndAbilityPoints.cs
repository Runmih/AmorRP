using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TomesAndAbilityPoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO categories ("CommunityId", "Id", "Name", "AllowedTypeIds", "Retired", "Version")
                SELECT s."Id", gen_random_uuid(), 'Tomes', ARRAY['tome'], FALSE, 1 FROM communities s
                WHERE NOT EXISTS (SELECT 1 FROM categories c WHERE c."CommunityId" = s."Id" AND 'tome' = ANY(c."AllowedTypeIds"));
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_combat_hp",
                table: "combat_sheets");

            migrationBuilder.AddColumn<int[]>(
                name: "CraftingUpgrades",
                table: "memberships",
                type: "integer[]",
                nullable: false,
                defaultValueSql: "ARRAY[0, 0, 0, 0]");

            migrationBuilder.AddColumn<Guid>(
                name: "TomeSkillId",
                table: "definition_revisions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TomeSkillName",
                table: "definition_revisions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AbilityPoints",
                table: "combat_sheets",
                type: "integer",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<Guid[]>(
                name: "AppliedUpgrades",
                table: "combat_sheets",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "ARRAY[]::uuid[]");

            migrationBuilder.AddColumn<int>(
                name: "BonusAbilityPoints",
                table: "combat_sheets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BonusArmorClass",
                table: "combat_sheets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BonusHitPoints",
                table: "combat_sheets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BonusMovement",
                table: "combat_sheets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid[]>(
                name: "LearnedSkills",
                table: "combat_sheets",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "ARRAY[]::uuid[]");

            migrationBuilder.AddColumn<int[]>(
                name: "PermanentScores",
                table: "combat_sheets",
                type: "integer[]",
                nullable: false,
                defaultValueSql: "ARRAY[0, 0, 0, 0, 0, 0]");

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings",
                sql: "(\"TypeId\" IN ('potion','poison','explosive','drug','medicine','meal','drink','dessert','alchemy-supplies','cooking-supplies','weapon','armor','shield','tome') AND \"DefinitionId\" IS NOT NULL AND \"DefinitionRevision\" IS NOT NULL AND \"LetterId\" IS NULL) OR (\"TypeId\" IN ('letter','book','note') AND \"LetterId\" IS NOT NULL AND \"DefinitionId\" IS NULL AND \"DefinitionRevision\" IS NULL AND \"Quantity\" <= 1)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_combat_ap",
                table: "combat_sheets",
                sql: "\"AbilityPoints\" BETWEEN 0 AND 10 + \"BonusAbilityPoints\"");

            migrationBuilder.AddCheckConstraint(
                name: "ck_combat_hp",
                table: "combat_sheets",
                sql: "\"HitPoints\" BETWEEN 0 AND 20 + floor((\"Allocated\"[3] + \"PermanentScores\"[3] - 2) / 2.0) + \"BonusHitPoints\"");

            migrationBuilder.AddCheckConstraint(
                name: "ck_combat_permanent_scores",
                table: "combat_sheets",
                sql: "cardinality(\"PermanentScores\") = 6 AND 0 <= ALL(\"PermanentScores\") AND 12 >= ALL(\"PermanentScores\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM definition_revisions WHERE "TomeSkillId" IS NOT NULL)
                       OR EXISTS (SELECT 1 FROM combat_sheets WHERE cardinality("AppliedUpgrades") > 0 OR cardinality("LearnedSkills") > 0)
                       OR EXISTS (SELECT 1 FROM status_effect_revisions WHERE "EffectJson"::jsonb ->> 'Modifier' IN ('upgrade', 'recover')) THEN
                        RAISE EXCEPTION 'Tomes and progression data are in use. Restore a matching backup to downgrade.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_combat_ap",
                table: "combat_sheets");

            migrationBuilder.DropCheckConstraint(
                name: "ck_combat_hp",
                table: "combat_sheets");

            migrationBuilder.DropCheckConstraint(
                name: "ck_combat_permanent_scores",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "CraftingUpgrades",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "TomeSkillId",
                table: "definition_revisions");

            migrationBuilder.DropColumn(
                name: "TomeSkillName",
                table: "definition_revisions");

            migrationBuilder.DropColumn(
                name: "AbilityPoints",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "AppliedUpgrades",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "BonusAbilityPoints",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "BonusArmorClass",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "BonusHitPoints",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "BonusMovement",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "LearnedSkills",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "PermanentScores",
                table: "combat_sheets");

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings",
                sql: "(\"TypeId\" IN ('potion','poison','explosive','drug','medicine','meal','drink','dessert','alchemy-supplies','cooking-supplies','weapon','armor','shield') AND \"DefinitionId\" IS NOT NULL AND \"DefinitionRevision\" IS NOT NULL AND \"LetterId\" IS NULL) OR (\"TypeId\" IN ('letter','book','note') AND \"LetterId\" IS NOT NULL AND \"DefinitionId\" IS NULL AND \"DefinitionRevision\" IS NULL AND \"Quantity\" <= 1)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_combat_hp",
                table: "combat_sheets",
                sql: "\"HitPoints\" BETWEEN 0 AND 20 + floor((\"Allocated\"[3] - 2) / 2.0)");
        }
    }
}
