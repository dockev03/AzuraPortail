using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPreparedShowAiring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_playout_item_media_status",
                table: "playout_item_media");

            migrationBuilder.DropCheckConstraint(
                name: "ck_playout_item_source",
                table: "playout_item");

            migrationBuilder.AddColumn<string>(
                name: "air_state",
                table: "prepared_show",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "alerted_at",
                table: "prepared_show",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "hold",
                table: "prepared_show",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "music_duck_db",
                table: "playout_item_media",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "next_lead_ms",
                table: "playout_item_media",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "prepared_item_id",
                table: "playout_item_media",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "voice_lead_ms",
                table: "playout_item_media",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "prepared_show_id",
                table: "playout_item",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_prepared_show_air_state",
                table: "prepared_show",
                sql: "air_state IN ('waiting', 'open', 'live', 'unavailable', 'ended')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_prepared_show_hold",
                table: "prepared_show",
                sql: "hold IN ('slot', 'empty', 'plugin')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_playout_item_media_mix",
                table: "playout_item_media",
                sql: "num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 3 OR (audio_version_id IS NOT NULL AND num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 0 AND voice_lead_ms >= 0 AND next_lead_ms >= 0 AND music_duck_db BETWEEN -24 AND 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_playout_item_media_status",
                table: "playout_item_media",
                sql: "status IN ('aired', 'partial', 'missed', 'cancelled')");

            migrationBuilder.CreateIndex(
                name: "ix_playout_item_prepared_show_id",
                table: "playout_item",
                column: "prepared_show_id",
                unique: true,
                filter: "status <> 'cancelled'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_playout_item_source",
                table: "playout_item",
                sql: "source IN ('segment', 'ad_break', 'clock', 'fallback', 'voice_track', 'show')");

            migrationBuilder.AddForeignKey(
                name: "fk_playout_item_prepared_show_prepared_show_id",
                table: "playout_item",
                column: "prepared_show_id",
                principalTable: "prepared_show",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_playout_item_prepared_show_prepared_show_id",
                table: "playout_item");

            migrationBuilder.DropCheckConstraint(
                name: "ck_prepared_show_air_state",
                table: "prepared_show");

            migrationBuilder.DropCheckConstraint(
                name: "ck_prepared_show_hold",
                table: "prepared_show");

            migrationBuilder.DropCheckConstraint(
                name: "ck_playout_item_media_mix",
                table: "playout_item_media");

            migrationBuilder.DropCheckConstraint(
                name: "ck_playout_item_media_status",
                table: "playout_item_media");

            migrationBuilder.DropIndex(
                name: "ix_playout_item_prepared_show_id",
                table: "playout_item");

            migrationBuilder.DropCheckConstraint(
                name: "ck_playout_item_source",
                table: "playout_item");

            migrationBuilder.DropColumn(
                name: "air_state",
                table: "prepared_show");

            migrationBuilder.DropColumn(
                name: "alerted_at",
                table: "prepared_show");

            migrationBuilder.DropColumn(
                name: "hold",
                table: "prepared_show");

            migrationBuilder.DropColumn(
                name: "music_duck_db",
                table: "playout_item_media");

            migrationBuilder.DropColumn(
                name: "next_lead_ms",
                table: "playout_item_media");

            migrationBuilder.DropColumn(
                name: "prepared_item_id",
                table: "playout_item_media");

            migrationBuilder.DropColumn(
                name: "voice_lead_ms",
                table: "playout_item_media");

            migrationBuilder.DropColumn(
                name: "prepared_show_id",
                table: "playout_item");

            migrationBuilder.AddCheckConstraint(
                name: "ck_playout_item_media_status",
                table: "playout_item_media",
                sql: "status IN ('aired', 'partial', 'missed')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_playout_item_source",
                table: "playout_item",
                sql: "source IN ('segment', 'ad_break', 'clock', 'fallback', 'voice_track')");
        }
    }
}
