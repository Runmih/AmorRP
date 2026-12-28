using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AmorRP.Server.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AmorDbContext))]
[Migration("20261227000100_WritingBonus")]
public sealed class WritingBonus : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<int>("WritingBonus", "memberships", "integer", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("WritingBonus", "memberships");
}
