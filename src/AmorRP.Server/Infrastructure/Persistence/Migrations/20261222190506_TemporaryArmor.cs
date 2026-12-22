using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TemporaryArmor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings");

            migrationBuilder.AddColumn<int>(
                name: "ArmorPoints",
                table: "moodle_grants",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ArmorPoints",
                table: "holdings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TempArmorId",
                table: "combat_sheets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_armor",
                table: "holdings",
                sql: "\"ArmorPoints\" IS NULL OR (\"TypeId\" = 'temp-armor' AND \"Quantity\" > 0 AND \"ArmorPoints\" BETWEEN 1 AND 200)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings",
                sql: "(\"TypeId\" IN ('potion','poison','explosive','drug','medicine','meal','drink','dessert','alchemy-supplies','cooking-supplies','weapon','armor','shield','temp-armor','tome','other','supply') AND \"DefinitionId\" IS NOT NULL AND \"DefinitionRevision\" IS NOT NULL AND \"LetterId\" IS NULL) OR (\"TypeId\" IN ('letter','book','note') AND \"LetterId\" IS NOT NULL AND \"DefinitionId\" IS NULL AND \"DefinitionRevision\" IS NULL AND \"Quantity\" <= 1)");

            migrationBuilder.Sql("""
                INSERT INTO categories ("CommunityId", "Id", "Name", "AllowedTypeIds", "Retired", "Version")
                SELECT s."Id", gen_random_uuid(), 'Temp Armor', ARRAY['temp-armor'], false, 1
                FROM communities s WHERE NOT s."Deleted" AND NOT EXISTS (
                    SELECT 1 FROM categories c WHERE c."CommunityId" = s."Id" AND NOT c."Retired"
                        AND 'temp-armor' = ANY(c."AllowedTypeIds"));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_armor",
                table: "holdings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings");

            migrationBuilder.DropColumn(
                name: "ArmorPoints",
                table: "moodle_grants");

            migrationBuilder.DropColumn(
                name: "ArmorPoints",
                table: "holdings");

            migrationBuilder.DropColumn(
                name: "TempArmorId",
                table: "combat_sheets");

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings",
                sql: "(\"TypeId\" IN ('potion','poison','explosive','drug','medicine','meal','drink','dessert','alchemy-supplies','cooking-supplies','weapon','armor','shield','tome','other','supply') AND \"DefinitionId\" IS NOT NULL AND \"DefinitionRevision\" IS NOT NULL AND \"LetterId\" IS NULL) OR (\"TypeId\" IN ('letter','book','note') AND \"LetterId\" IS NOT NULL AND \"DefinitionId\" IS NULL AND \"DefinitionRevision\" IS NULL AND \"Quantity\" <= 1)");
        }
    }
}
