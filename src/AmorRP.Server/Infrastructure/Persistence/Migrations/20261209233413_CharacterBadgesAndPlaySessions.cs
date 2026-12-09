using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CharacterBadgesAndPlaySessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "badge_designs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Image = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_badge_designs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_badge_designs_characters_CreatorId",
                        column: x => x.CreatorId,
                        principalTable: "characters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "badge_settings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Limit = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_badge_settings", x => x.Id);
                    table.CheckConstraint("ck_badge_settings", "\"Id\" = 1 AND \"Limit\" BETWEEN 0 AND 100");
                });

            migrationBuilder.CreateTable(
                name: "play_sessions",
                columns: table => new
                {
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HostId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    BoardVersion = table.Column<int>(type: "integer", nullable: false),
                    Board = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_play_sessions", x => new { x.SeasonId, x.Id });
                    table.ForeignKey(
                        name: "FK_play_sessions_characters_HostId",
                        column: x => x.HostId,
                        principalTable: "characters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_play_sessions_communities_SeasonId",
                        column: x => x.SeasonId,
                        principalTable: "communities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "badge_awards",
                columns: table => new
                {
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    DesignId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipientId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_badge_awards", x => new { x.SeasonId, x.RecipientId, x.DesignId });
                    table.ForeignKey(
                        name: "FK_badge_awards_badge_designs_DesignId",
                        column: x => x.DesignId,
                        principalTable: "badge_designs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_badge_awards_memberships_SeasonId_RecipientId",
                        columns: x => new { x.SeasonId, x.RecipientId },
                        principalTable: "memberships",
                        principalColumns: new[] { "CommunityId", "CharacterId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "play_session_players",
                columns: table => new
                {
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    JoinedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_play_session_players", x => new { x.SeasonId, x.SessionId, x.CharacterId });
                    table.ForeignKey(
                        name: "FK_play_session_players_memberships_SeasonId_CharacterId",
                        columns: x => new { x.SeasonId, x.CharacterId },
                        principalTable: "memberships",
                        principalColumns: new[] { "CommunityId", "CharacterId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_play_session_players_play_sessions_SeasonId_SessionId",
                        columns: x => new { x.SeasonId, x.SessionId },
                        principalTable: "play_sessions",
                        principalColumns: new[] { "SeasonId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "play_session_rolls",
                columns: table => new
                {
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Result = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_play_session_rolls", x => new { x.SeasonId, x.SessionId, x.Id });
                    table.ForeignKey(
                        name: "FK_play_session_rolls_play_sessions_SeasonId_SessionId",
                        columns: x => new { x.SeasonId, x.SessionId },
                        principalTable: "play_sessions",
                        principalColumns: new[] { "SeasonId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "badge_settings",
                columns: new[] { "Id", "Limit", "Version" },
                values: new object[] { 1, 3, 1 });

            migrationBuilder.CreateIndex(
                name: "IX_badge_awards_DesignId",
                table: "badge_awards",
                column: "DesignId");

            migrationBuilder.CreateIndex(
                name: "IX_badge_designs_CreatorId_Id",
                table: "badge_designs",
                columns: new[] { "CreatorId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_play_session_players_SeasonId_CharacterId",
                table: "play_session_players",
                columns: new[] { "SeasonId", "CharacterId" },
                unique: true,
                filter: "\"JoinedAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_play_session_players_SeasonId_CharacterId_SessionId",
                table: "play_session_players",
                columns: new[] { "SeasonId", "CharacterId", "SessionId" });

            migrationBuilder.CreateIndex(
                name: "IX_play_session_rolls_SeasonId_SessionId_At_Id",
                table: "play_session_rolls",
                columns: new[] { "SeasonId", "SessionId", "At", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_play_sessions_HostId",
                table: "play_sessions",
                column: "HostId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "badge_awards");

            migrationBuilder.DropTable(
                name: "badge_settings");

            migrationBuilder.DropTable(
                name: "play_session_players");

            migrationBuilder.DropTable(
                name: "play_session_rolls");

            migrationBuilder.DropTable(
                name: "badge_designs");

            migrationBuilder.DropTable(
                name: "play_sessions");
        }
    }
}
