using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PotionStacksAndStatusRetirement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_holdings_CommunityId_CharacterId_DefinitionId_DefinitionRev~",
                table: "holdings");

            migrationBuilder.AddColumn<bool>(
                name: "Retired",
                table: "status_effect_revisions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaxStackSize",
                table: "definition_revisions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_holdings_CommunityId_CharacterId_DefinitionId_DefinitionRev~",
                table: "holdings",
                columns: new[] { "CommunityId", "CharacterId", "DefinitionId", "DefinitionRevision" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_holdings_CommunityId_CharacterId_DefinitionId_DefinitionRev~",
                table: "holdings");

            migrationBuilder.DropColumn(
                name: "Retired",
                table: "status_effect_revisions");

            migrationBuilder.DropColumn(
                name: "MaxStackSize",
                table: "definition_revisions");

            migrationBuilder.CreateIndex(
                name: "IX_holdings_CommunityId_CharacterId_DefinitionId_DefinitionRev~",
                table: "holdings",
                columns: new[] { "CommunityId", "CharacterId", "DefinitionId", "DefinitionRevision" },
                unique: true);
        }
    }
}
