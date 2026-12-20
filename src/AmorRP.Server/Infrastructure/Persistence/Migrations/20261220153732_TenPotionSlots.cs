using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenPotionSlots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_combat_potion_slots",
                table: "combat_sheets");

            migrationBuilder.AlterColumn<Guid?[]>(
                name: "EquippedPotionIds",
                table: "combat_sheets",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "array_fill(NULL::uuid, ARRAY[10])",
                oldClrType: typeof(Guid?[]),
                oldType: "uuid[]",
                oldDefaultValueSql: "ARRAY[NULL, NULL, NULL]::uuid[]");

            migrationBuilder.Sql("""
                UPDATE combat_sheets
                SET "EquippedPotionIds" = "EquippedPotionIds" || array_fill(NULL::uuid, ARRAY[7]);
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_combat_potion_slots",
                table: "combat_sheets",
                sql: "cardinality(\"EquippedPotionIds\") = 10");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_combat_potion_slots",
                table: "combat_sheets");

            migrationBuilder.AlterColumn<Guid?[]>(
                name: "EquippedPotionIds",
                table: "combat_sheets",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "ARRAY[NULL, NULL, NULL]::uuid[]",
                oldClrType: typeof(Guid?[]),
                oldType: "uuid[]",
                oldDefaultValueSql: "array_fill(NULL::uuid, ARRAY[10])");

            migrationBuilder.Sql("""
                UPDATE combat_sheets
                SET "EquippedPotionIds" = "EquippedPotionIds"[1:3];
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_combat_potion_slots",
                table: "combat_sheets",
                sql: "cardinality(\"EquippedPotionIds\") = 3");
        }
    }
}
