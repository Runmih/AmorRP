using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ShopPresentation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ResetPotionDescription",
                table: "communities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ResetPotionHidden",
                table: "communities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ResetPotionName",
                table: "communities",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ResetPotionDescription",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "ResetPotionHidden",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "ResetPotionName",
                table: "communities");
        }
    }
}
