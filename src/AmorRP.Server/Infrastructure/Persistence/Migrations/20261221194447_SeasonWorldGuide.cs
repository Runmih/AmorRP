using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeasonWorldGuide : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_media_bounds",
                table: "media_assets");

            migrationBuilder.AddColumn<string>(
                name: "WorldGuideJson",
                table: "communities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "WorldImageAssetId",
                table: "communities",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WorldImageVersion",
                table: "communities",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddCheckConstraint(
                name: "ck_media_bounds",
                table: "media_assets",
                sql: "(\"Purpose\" = 'currency' AND \"Width\" BETWEEN 1 AND 128 AND \"Height\" BETWEEN 1 AND 128 AND octet_length(\"Png\") <= 131072)\nOR (\"Purpose\" IN ('community_logo', 'group_logo') AND \"Width\" BETWEEN 1 AND 512 AND \"Height\" BETWEEN 1 AND 512 AND octet_length(\"Png\") <= 1048576)\nOR (\"Purpose\" = 'world_image' AND \"Width\" BETWEEN 1 AND 1024 AND \"Height\" BETWEEN 1 AND 1024 AND octet_length(\"Png\") <= 2097152)");

            migrationBuilder.CreateIndex(
                name: "IX_communities_Id_WorldImageAssetId",
                table: "communities",
                columns: new[] { "Id", "WorldImageAssetId" });

            migrationBuilder.AddForeignKey(
                name: "FK_communities_media_assets_Id_WorldImageAssetId",
                table: "communities",
                columns: new[] { "Id", "WorldImageAssetId" },
                principalTable: "media_assets",
                principalColumns: new[] { "CommunityId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_communities_media_assets_Id_WorldImageAssetId",
                table: "communities");

            migrationBuilder.DropCheckConstraint(
                name: "ck_media_bounds",
                table: "media_assets");

            migrationBuilder.DropIndex(
                name: "IX_communities_Id_WorldImageAssetId",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "WorldGuideJson",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "WorldImageAssetId",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "WorldImageVersion",
                table: "communities");

            migrationBuilder.Sql("""DELETE FROM media_assets WHERE "Purpose" = 'world_image'""");

            migrationBuilder.AddCheckConstraint(
                name: "ck_media_bounds",
                table: "media_assets",
                sql: "(\"Purpose\" = 'currency' AND \"Width\" BETWEEN 1 AND 128 AND \"Height\" BETWEEN 1 AND 128 AND octet_length(\"Png\") <= 131072) OR (\"Purpose\" IN ('community_logo', 'group_logo') AND \"Width\" BETWEEN 1 AND 512 AND \"Height\" BETWEEN 1 AND 512 AND octet_length(\"Png\") <= 1048576)");
        }
    }
}
