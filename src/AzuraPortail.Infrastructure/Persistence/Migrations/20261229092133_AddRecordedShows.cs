using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRecordedShows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_asset_kind",
                table: "audio_asset");

            migrationBuilder.AddColumn<Guid>(
                name: "recording_part_id",
                table: "audio_upload",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "recording",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    block_key = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recording", x => x.id);
                    table.ForeignKey(
                        name: "fk_recording_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_recording_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "recording_alert",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    author_alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    manager_alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recording_alert", x => x.id);
                    table.ForeignKey(
                        name: "fk_recording_alert_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_recording_alert_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "recording_part",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    recording_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    audio_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ad_break_after = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recording_part", x => x.id);
                    table.ForeignKey(
                        name: "fk_recording_part_audio_asset_audio_asset_id",
                        column: x => x.audio_asset_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_recording_part_recording_recording_id",
                        column: x => x.recording_id,
                        principalTable: "recording",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_recording_part_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "recording_track",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    part_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offset_ms = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    artist = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recording_track", x => x.id);
                    table.CheckConstraint("ck_recording_track_offset", "offset_ms >= 0");
                    table.ForeignKey(
                        name: "fk_recording_track_recording_part_part_id",
                        column: x => x.part_id,
                        principalTable: "recording_part",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_audio_upload_recording_part_id",
                table: "audio_upload",
                column: "recording_part_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload",
                sql: "num_nonnulls(show_id, campaign_id, NULLIF(is_jingle, false), montage_task_id, recording_part_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_asset_kind",
                table: "audio_asset",
                sql: "kind IN ('segment', 'spot', 'jingle', 'music', 'fallback', 'recorded')");

            migrationBuilder.CreateIndex(
                name: "ix_recording_show_id",
                table: "recording",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_recording_station_id_date_block_key",
                table: "recording",
                columns: new[] { "station_id", "date", "block_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_recording_alert_show_id",
                table: "recording_alert",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_recording_alert_station_id_show_id_starts_at",
                table: "recording_alert",
                columns: new[] { "station_id", "show_id", "starts_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_recording_part_audio_asset_id",
                table: "recording_part",
                column: "audio_asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_recording_part_recording_id_position",
                table: "recording_part",
                columns: new[] { "recording_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_recording_part_station_id",
                table: "recording_part",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_recording_track_part_id_offset_ms",
                table: "recording_track",
                columns: new[] { "part_id", "offset_ms" });

            migrationBuilder.AddForeignKey(
                name: "fk_audio_upload_recording_parts_recording_part_id",
                table: "audio_upload",
                column: "recording_part_id",
                principalTable: "recording_part",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_audio_upload_recording_parts_recording_part_id",
                table: "audio_upload");

            migrationBuilder.DropTable(
                name: "recording_alert");

            migrationBuilder.DropTable(
                name: "recording_track");

            migrationBuilder.DropTable(
                name: "recording_part");

            migrationBuilder.DropTable(
                name: "recording");

            migrationBuilder.DropIndex(
                name: "ix_audio_upload_recording_part_id",
                table: "audio_upload");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_asset_kind",
                table: "audio_asset");

            migrationBuilder.DropColumn(
                name: "recording_part_id",
                table: "audio_upload");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload",
                sql: "num_nonnulls(show_id, campaign_id, NULLIF(is_jingle, false), montage_task_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_asset_kind",
                table: "audio_asset",
                sql: "kind IN ('segment', 'spot', 'jingle', 'music', 'fallback')");
        }
    }
}
