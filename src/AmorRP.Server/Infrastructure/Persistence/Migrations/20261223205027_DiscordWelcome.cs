using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DiscordWelcome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "WelcomeBadge",
                table: "discord_reward_policies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WelcomeCoins",
                table: "discord_reward_policies",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "WelcomeItem",
                table: "discord_reward_policies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuildId",
                table: "discord_players",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LinkedRole",
                table: "discord_guilds",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WelcomeBadge",
                table: "discord_reward_policies");

            migrationBuilder.DropColumn(
                name: "WelcomeCoins",
                table: "discord_reward_policies");

            migrationBuilder.DropColumn(
                name: "WelcomeItem",
                table: "discord_reward_policies");

            migrationBuilder.DropColumn(
                name: "GuildId",
                table: "discord_players");

            migrationBuilder.DropColumn(
                name: "LinkedRole",
                table: "discord_guilds");
        }
    }
}
