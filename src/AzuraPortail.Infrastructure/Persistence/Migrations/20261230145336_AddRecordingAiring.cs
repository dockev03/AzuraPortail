using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRecordingAiring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "air_state",
                table: "recording",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "alerted_at",
                table: "recording",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "hold",
                table: "recording",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "warned_at",
                table: "recording",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "recording_part_id",
                table: "playout_item_media",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "airing",
                table: "playout_item",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "recording_id",
                table: "playout_item",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "declared_track",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    playout_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recording_track_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    part_ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    artist = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_declared_track", x => x.id);
                    table.CheckConstraint("ck_declared_track_order", "part_ended_at > started_at");
                    table.ForeignKey(
                        name: "fk_declared_track_playout_items_playout_item_id",
                        column: x => x.playout_item_id,
                        principalTable: "playout_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_declared_track_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_recording_air_state",
                table: "recording",
                sql: "air_state IN ('waiting', 'open', 'live', 'unavailable', 'ended')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_recording_hold",
                table: "recording",
                sql: "hold IN ('slot', 'empty', 'plugin')");

            migrationBuilder.CreateIndex(
                name: "ix_playout_item_recording_id",
                table: "playout_item",
                column: "recording_id",
                unique: true,
                filter: "status <> 'cancelled'");

            migrationBuilder.CreateIndex(
                name: "ix_declared_track_playout_item_id_recording_track_id",
                table: "declared_track",
                columns: new[] { "playout_item_id", "recording_track_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_declared_track_station_id_started_at",
                table: "declared_track",
                columns: new[] { "station_id", "started_at" });

            migrationBuilder.AddForeignKey(
                name: "fk_playout_item_recording_recording_id",
                table: "playout_item",
                column: "recording_id",
                principalTable: "recording",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_playout_item_recording_recording_id",
                table: "playout_item");

            migrationBuilder.DropTable(
                name: "declared_track");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recording_air_state",
                table: "recording");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recording_hold",
                table: "recording");

            migrationBuilder.DropIndex(
                name: "ix_playout_item_recording_id",
                table: "playout_item");

            migrationBuilder.DropColumn(
                name: "air_state",
                table: "recording");

            migrationBuilder.DropColumn(
                name: "alerted_at",
                table: "recording");

            migrationBuilder.DropColumn(
                name: "hold",
                table: "recording");

            migrationBuilder.DropColumn(
                name: "warned_at",
                table: "recording");

            migrationBuilder.DropColumn(
                name: "recording_part_id",
                table: "playout_item_media");

            migrationBuilder.DropColumn(
                name: "airing",
                table: "playout_item");

            migrationBuilder.DropColumn(
                name: "recording_id",
                table: "playout_item");
        }
    }
}
