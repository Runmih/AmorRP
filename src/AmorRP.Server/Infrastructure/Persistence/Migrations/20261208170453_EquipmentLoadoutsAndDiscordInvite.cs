using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EquipmentLoadoutsAndDiscordInvite : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings");

            migrationBuilder.AddColumn<string>(
                name: "DiscordInviteUrl",
                table: "communities",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid?[]>(
                name: "EquippedPotionIds",
                table: "combat_sheets",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "ARRAY[NULL, NULL, NULL]::uuid[]");

            migrationBuilder.AddColumn<Guid>(
                name: "OffHandId",
                table: "combat_sheets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings",
                sql: "(\"TypeId\" IN ('potion','poison','explosive','drug','medicine','meal','drink','dessert','alchemy-supplies','cooking-supplies','weapon','armor','shield') AND \"DefinitionId\" IS NOT NULL AND \"DefinitionRevision\" IS NOT NULL AND \"LetterId\" IS NULL) OR (\"TypeId\" IN ('letter','book','note') AND \"LetterId\" IS NOT NULL AND \"DefinitionId\" IS NULL AND \"DefinitionRevision\" IS NULL AND \"Quantity\" <= 1)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_combat_potion_slots",
                table: "combat_sheets",
                sql: "cardinality(\"EquippedPotionIds\") = 3");
            migrationBuilder.Sql("""
                UPDATE categories SET "AllowedTypeIds" = array_append("AllowedTypeIds", 'shield')
                WHERE "Name" = 'Blacksmithing' AND "AllowedTypeIds" = ARRAY['weapon','armor']::text[];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE categories SET "AllowedTypeIds" = array_remove("AllowedTypeIds", 'shield')
                WHERE "Name" = 'Blacksmithing' AND "AllowedTypeIds" = ARRAY['weapon','armor','shield']::text[];
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_combat_potion_slots",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "DiscordInviteUrl",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "EquippedPotionIds",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "OffHandId",
                table: "combat_sheets");

            migrationBuilder.AddCheckConstraint(
                name: "ck_holding_payload",
                table: "holdings",
                sql: "(\"TypeId\" IN ('potion','poison','explosive','drug','medicine','meal','drink','dessert','alchemy-supplies','cooking-supplies','weapon','armor') AND \"DefinitionId\" IS NOT NULL AND \"DefinitionRevision\" IS NOT NULL AND \"LetterId\" IS NULL) OR (\"TypeId\" IN ('letter','book','note') AND \"LetterId\" IS NOT NULL AND \"DefinitionId\" IS NULL AND \"DefinitionRevision\" IS NULL AND \"Quantity\" <= 1)");
        }
    }
}
