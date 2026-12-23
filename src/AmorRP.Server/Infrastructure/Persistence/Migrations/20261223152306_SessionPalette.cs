using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SessionPalette : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InviteCode",
                table: "play_sessions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TerrainPalette",
                table: "play_sessions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TerrainLibraryJson",
                table: "communities",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_play_sessions_SeasonId_InviteCode",
                table: "play_sessions",
                columns: new[] { "SeasonId", "InviteCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_play_sessions_SeasonId_InviteCode",
                table: "play_sessions");

            migrationBuilder.DropColumn(
                name: "InviteCode",
                table: "play_sessions");

            migrationBuilder.DropColumn(
                name: "TerrainPalette",
                table: "play_sessions");

            migrationBuilder.DropColumn(
                name: "TerrainLibraryJson",
                table: "communities");
        }
    }
}
