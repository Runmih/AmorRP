using Microsoft.EntityFrameworkCore.Migrations;

namespace AmorRP.Server.Infrastructure.Persistence.Migrations;

public partial class OfficialDiscord : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""ALTER TABLE discord_guilds ALTER COLUMN "GroupId" DROP NOT NULL""");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DELETE FROM discord_guilds WHERE "GroupId" IS NULL;
            ALTER TABLE discord_guilds ALTER COLUMN "GroupId" SET NOT NULL;
            """);
}
