using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Croft.Api.Migrations;

/// <inheritdoc />
public partial class _20261225184919_MediaVariants : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Height",
            table: "MediaAssets",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "VariantAttempts",
            table: "MediaAssets",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "VariantsClaimedAt",
            table: "MediaAssets",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "VariantsProcessedAt",
            table: "MediaAssets",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Width",
            table: "MediaAssets",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "MediaVariants",
            columns: table => new
            {
                MediaAssetId = table.Column<Guid>(type: "uuid", nullable: false),
                Width = table.Column<int>(type: "integer", nullable: false),
                Height = table.Column<int>(type: "integer", nullable: false),
                FilePath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MediaVariants", x => new { x.MediaAssetId, x.Width });
                table.ForeignKey(
                    name: "FK_MediaVariants_MediaAssets_MediaAssetId",
                    column: x => x.MediaAssetId,
                    principalTable: "MediaAssets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MediaVariants");

        migrationBuilder.DropColumn(
            name: "Height",
            table: "MediaAssets");

        migrationBuilder.DropColumn(
            name: "VariantAttempts",
            table: "MediaAssets");

        migrationBuilder.DropColumn(
            name: "VariantsClaimedAt",
            table: "MediaAssets");

        migrationBuilder.DropColumn(
            name: "VariantsProcessedAt",
            table: "MediaAssets");

        migrationBuilder.DropColumn(
            name: "Width",
            table: "MediaAssets");
    }
}
