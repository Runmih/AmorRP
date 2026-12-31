using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersonalOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SlaveDebt",
                table: "trades",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SlaveId",
                table: "trades",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SlavePrice",
                table: "trades",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AlterColumn<Guid>(
                name: "SellerGroupId",
                table: "permit_transfers",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "BuyerGroupId",
                table: "permit_transfers",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "GroupId",
                table: "permit_offers",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "GroupId",
                table: "ownership_permits",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerId",
                table: "ownership_permits",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.Sql("""
                UPDATE ownership_permits p SET "OwnerId" = g."OwnerCharacterId"
                  FROM groups g WHERE g."CommunityId" = p."CommunityId" AND g."Id" = p."GroupId";
                ALTER TABLE ownership_permits ALTER COLUMN "OwnerId" DROP DEFAULT;
                UPDATE group_trusts SET "PermitLocked" = FALSE, "Trusted" = FALSE, "Version" = "Version" + 1 WHERE "PermitLocked";
                UPDATE permit_offers SET "Status" = 'withdrawn' WHERE "Status" = 'pending';
                UPDATE permit_transfers SET "State" = 'cancelled' WHERE "State" IN ('pending','approved');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ownership_permits_CommunityId_OwnerId",
                table: "ownership_permits",
                columns: new[] { "CommunityId", "OwnerId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ownership_permits_memberships_CommunityId_OwnerId",
                table: "ownership_permits",
                columns: new[] { "CommunityId", "OwnerId" },
                principalTable: "memberships",
                principalColumns: new[] { "CommunityId", "CharacterId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ownership_permits_memberships_CommunityId_OwnerId",
                table: "ownership_permits");

            migrationBuilder.DropIndex(
                name: "IX_ownership_permits_CommunityId_OwnerId",
                table: "ownership_permits");

            migrationBuilder.DropColumn(
                name: "SlaveDebt",
                table: "trades");

            migrationBuilder.DropColumn(
                name: "SlaveId",
                table: "trades");

            migrationBuilder.DropColumn(
                name: "SlavePrice",
                table: "trades");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "ownership_permits");

            migrationBuilder.AlterColumn<Guid>(
                name: "SellerGroupId",
                table: "permit_transfers",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "BuyerGroupId",
                table: "permit_transfers",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "GroupId",
                table: "permit_offers",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "GroupId",
                table: "ownership_permits",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
