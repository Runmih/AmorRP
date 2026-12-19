using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HuntsRewardsAndPrivateAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid[]>(
                name: "LearnedClassIds",
                table: "memberships",
                type: "uuid[]",
                nullable: false,
                defaultValue: new Guid[0]);

            migrationBuilder.AddColumn<Guid[]>(
                name: "LearnedRecipeIds",
                table: "memberships",
                type: "uuid[]",
                nullable: false,
                defaultValue: new Guid[0]);

            migrationBuilder.AddColumn<bool>(
                name: "Private",
                table: "item_definitions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "TomeUnlockJson",
                table: "definition_revisions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HuntingPolicyJson",
                table: "communities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HuntingVersion",
                table: "communities",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LearnedClassIds",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "LearnedRecipeIds",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "Private",
                table: "item_definitions");

            migrationBuilder.DropColumn(
                name: "TomeUnlockJson",
                table: "definition_revisions");

            migrationBuilder.DropColumn(
                name: "HuntingPolicyJson",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "HuntingVersion",
                table: "communities");
        }
    }
}
