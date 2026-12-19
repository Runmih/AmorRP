using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RectangularSessionBoards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GridRows",
                table: "play_sessions",
                type: "integer",
                nullable: false,
                defaultValue: 8);

            migrationBuilder.Sql("""
                UPDATE play_sessions SET "GridRows" = "GridSize" WHERE "GridRows" <> "GridSize";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM play_sessions WHERE "GridRows" <> "GridSize") THEN
                        RAISE EXCEPTION 'Rectangular session boards cannot be downgraded. Resize them to squares first or restore a matching backup.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropColumn(
                name: "GridRows",
                table: "play_sessions");
        }
    }
}
