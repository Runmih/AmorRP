using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeathAndTargeting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UseTarget",
                table: "definition_revisions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeathPolicyJson",
                table: "communities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeadUntil",
                table: "combat_sheets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeathFailures",
                table: "combat_sheets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "DeathSuccesses",
                table: "combat_sheets",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WeakUntil",
                table: "combat_sheets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "Weakness",
                table: "combat_sheets",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UseTarget",
                table: "definition_revisions");

            migrationBuilder.DropColumn(
                name: "DeathPolicyJson",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "DeadUntil",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "DeathFailures",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "DeathSuccesses",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "WeakUntil",
                table: "combat_sheets");

            migrationBuilder.DropColumn(
                name: "Weakness",
                table: "combat_sheets");
        }
    }
}
