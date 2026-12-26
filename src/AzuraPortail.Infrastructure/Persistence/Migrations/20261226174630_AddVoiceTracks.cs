using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVoiceTracks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_playout_item_source",
                table: "playout_item");

            migrationBuilder.AddColumn<Guid>(
                name: "voice_track_id",
                table: "playout_item",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "voice_track",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    audio_asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    audio_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: false),
                    days = table.Column<int[]>(type: "integer[]", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_voice_track", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_playout_item_voice_track_id_due_at",
                table: "playout_item",
                columns: new[] { "voice_track_id", "due_at" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_playout_item_source",
                table: "playout_item",
                sql: "source IN ('segment', 'ad_break', 'clock', 'fallback', 'voice_track')");

            migrationBuilder.CreateIndex(
                name: "ix_voice_track_audio_asset_id",
                table: "voice_track",
                column: "audio_asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_voice_track_station_id_valid_to",
                table: "voice_track",
                columns: new[] { "station_id", "valid_to" });

            migrationBuilder.AddForeignKey(
                name: "fk_playout_item_voice_track_voice_track_id",
                table: "playout_item",
                column: "voice_track_id",
                principalTable: "voice_track",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_playout_item_voice_track_voice_track_id",
                table: "playout_item");

            migrationBuilder.DropTable(
                name: "voice_track");

            migrationBuilder.DropIndex(
                name: "ix_playout_item_voice_track_id_due_at",
                table: "playout_item");

            migrationBuilder.DropCheckConstraint(
                name: "ck_playout_item_source",
                table: "playout_item");

            migrationBuilder.DropColumn(
                name: "voice_track_id",
                table: "playout_item");

            migrationBuilder.Sql("DELETE FROM playout_item WHERE source = 'voice_track'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_playout_item_source",
                table: "playout_item",
                sql: "source IN ('segment', 'ad_break', 'clock', 'fallback')");
        }
    }
}
