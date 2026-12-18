using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MultiplePlaySessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_play_session_players_SeasonId_CharacterId",
                table: "play_session_players");

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "play_sessions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "NotesVersion",
                table: "play_sessions",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "Selected",
                table: "play_session_players",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""
                UPDATE play_session_players
                SET "Selected" = TRUE
                WHERE "JoinedAt" IS NOT NULL
                """);

            migrationBuilder.CreateIndex(
                name: "IX_play_session_players_SeasonId_CharacterId",
                table: "play_session_players",
                columns: new[] { "SeasonId", "CharacterId" },
                unique: true,
                filter: "\"Selected\"");

            migrationBuilder.AddCheckConstraint(
                name: "ck_play_session_selected_joined",
                table: "play_session_players",
                sql: "NOT \"Selected\" OR \"JoinedAt\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_play_session_players_SeasonId_CharacterId",
                table: "play_session_players");

            migrationBuilder.DropCheckConstraint(
                name: "ck_play_session_selected_joined",
                table: "play_session_players");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "play_sessions");

            migrationBuilder.DropColumn(
                name: "NotesVersion",
                table: "play_sessions");

            migrationBuilder.DropColumn(
                name: "Selected",
                table: "play_session_players");

            migrationBuilder.CreateIndex(
                name: "IX_play_session_players_SeasonId_CharacterId",
                table: "play_session_players",
                columns: new[] { "SeasonId", "CharacterId" },
                unique: true,
                filter: "\"JoinedAt\" IS NOT NULL");
        }
    }
}
