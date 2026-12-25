using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdBroadcast : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement");

            migrationBuilder.AddColumn<int>(
                name: "ad_min_aired_percent",
                table: "station",
                type: "integer",
                nullable: false,
                defaultValue: 95);

            migrationBuilder.AddColumn<Guid>(
                name: "audio_version_id",
                table: "ad_placement",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "played_ms",
                table: "ad_placement",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "locked_at",
                table: "ad_break",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "playout_item_id",
                table: "ad_break",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "settled_at",
                table: "ad_break",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_ad_placement_audio_version_id",
                table: "ad_placement",
                column: "audio_version_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement",
                sql: "status IN ('planned', 'cancelled', 'aired', 'missed')");

            migrationBuilder.CreateIndex(
                name: "ix_ad_break_playout_item_id",
                table: "ad_break",
                column: "playout_item_id");

            migrationBuilder.AddForeignKey(
                name: "fk_ad_break_playout_items_playout_item_id",
                table: "ad_break",
                column: "playout_item_id",
                principalTable: "playout_item",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_ad_placement_audio_versions_audio_version_id",
                table: "ad_placement",
                column: "audio_version_id",
                principalTable: "audio_version",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Écrans déjà placés : le fichier était celui de la version validée.
            migrationBuilder.Sql(
                """
                UPDATE ad_placement SET audio_version_id = spot.approved_version_id
                FROM spot WHERE spot.id = ad_placement.spot_id AND spot.approved_version_id IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_ad_break_playout_items_playout_item_id",
                table: "ad_break");

            migrationBuilder.DropForeignKey(
                name: "fk_ad_placement_audio_versions_audio_version_id",
                table: "ad_placement");

            migrationBuilder.DropIndex(
                name: "ix_ad_placement_audio_version_id",
                table: "ad_placement");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement");

            migrationBuilder.DropIndex(
                name: "ix_ad_break_playout_item_id",
                table: "ad_break");

            migrationBuilder.DropColumn(
                name: "ad_min_aired_percent",
                table: "station");

            migrationBuilder.DropColumn(
                name: "audio_version_id",
                table: "ad_placement");

            migrationBuilder.DropColumn(
                name: "played_ms",
                table: "ad_placement");

            migrationBuilder.DropColumn(
                name: "locked_at",
                table: "ad_break");

            migrationBuilder.DropColumn(
                name: "playout_item_id",
                table: "ad_break");

            migrationBuilder.DropColumn(
                name: "settled_at",
                table: "ad_break");

            migrationBuilder.Sql("UPDATE ad_placement SET status = 'planned' WHERE status IN ('aired', 'missed');");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement",
                sql: "status IN ('planned', 'cancelled')");
        }
    }
}
