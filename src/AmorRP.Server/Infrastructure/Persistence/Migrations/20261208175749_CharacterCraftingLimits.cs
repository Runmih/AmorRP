using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CharacterCraftingLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AlchemyLimit",
                table: "memberships",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BlacksmithingLimit",
                table: "memberships",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CookingLimit",
                table: "memberships",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GatheringLimit",
                table: "memberships",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlchemyLimit",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "BlacksmithingLimit",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "CookingLimit",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "GatheringLimit",
                table: "memberships");
        }
    }
}
