using Microsoft.EntityFrameworkCore.Migrations;

namespace AmorRP.Server.Infrastructure.Persistence.Migrations;

public partial class ClassArtwork : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => SetBounds(migrationBuilder, "(\"Purpose\" = 'currency' AND \"Width\" BETWEEN 1 AND 128 AND \"Height\" BETWEEN 1 AND 128 AND octet_length(\"Png\") <= 131072)\nOR (\"Purpose\" IN ('community_logo', 'group_logo') AND \"Width\" BETWEEN 1 AND 512 AND \"Height\" BETWEEN 1 AND 512 AND octet_length(\"Png\") <= 1048576)\nOR (\"Purpose\" = 'world_image' AND \"Width\" BETWEEN 1 AND 1024 AND \"Height\" BETWEEN 1 AND 1024 AND octet_length(\"Png\") <= 2097152)\nOR (\"Purpose\" = 'class_webp' AND \"Width\" BETWEEN 1 AND 1080 AND \"Height\" BETWEEN 1 AND 1080 AND octet_length(\"Png\") <= 2097152)");

    protected override void Down(MigrationBuilder migrationBuilder) => SetBounds(migrationBuilder, "(\"Purpose\" = 'currency' AND \"Width\" BETWEEN 1 AND 128 AND \"Height\" BETWEEN 1 AND 128 AND octet_length(\"Png\") <= 131072)\nOR (\"Purpose\" IN ('community_logo', 'group_logo') AND \"Width\" BETWEEN 1 AND 512 AND \"Height\" BETWEEN 1 AND 512 AND octet_length(\"Png\") <= 1048576)\nOR (\"Purpose\" = 'world_image' AND \"Width\" BETWEEN 1 AND 1024 AND \"Height\" BETWEEN 1 AND 1024 AND octet_length(\"Png\") <= 2097152)");

    private static void SetBounds(MigrationBuilder builder, string condition)
    {
        builder.DropCheckConstraint("ck_media_bounds", "media_assets");
        builder.AddCheckConstraint("ck_media_bounds", "media_assets", condition);
    }
}
