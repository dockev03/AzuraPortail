using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPreparedShows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "prepared_show",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    block_key = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    clock_id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: true),
                    prepared_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_prepared_show", x => x.id);
                    table.CheckConstraint("ck_prepared_show_order", "ends_at > starts_at");
                    table.ForeignKey(
                        name: "fk_prepared_show_music_clocks_clock_id",
                        column: x => x.clock_id,
                        principalTable: "clock",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_prepared_show_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "prepared_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    prepared_show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    track_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    gap = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    reserve = table.Column<bool>(type: "boolean", nullable: false),
                    manual = table.Column<bool>(type: "boolean", nullable: false),
                    sound_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sound_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    voice_title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    voice_ms = table.Column<int>(type: "integer", nullable: true),
                    voice_lead_ms = table.Column<int>(type: "integer", nullable: true),
                    next_lead_ms = table.Column<int>(type: "integer", nullable: true),
                    music_duck_db = table.Column<int>(type: "integer", nullable: true),
                    needs_listening = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_prepared_item", x => x.id);
                    table.CheckConstraint("ck_prepared_item_mix", "num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 3 OR (sound_id IS NOT NULL AND num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 0 AND voice_lead_ms >= 0 AND next_lead_ms >= 0 AND music_duck_db BETWEEN -24 AND 0)");
                    table.CheckConstraint("ck_prepared_item_voice", "num_nulls(sound_id, sound_version_id, voice_title, voice_ms) IN (0, 4) AND (sound_id IS NULL OR (track_id IS NULL AND gap IS NULL))");
                    table.ForeignKey(
                        name: "fk_prepared_item_prepared_show_prepared_show_id",
                        column: x => x.prepared_show_id,
                        principalTable: "prepared_show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_prepared_item_tracks_track_id",
                        column: x => x.track_id,
                        principalTable: "track",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_prepared_item_prepared_show_id_position",
                table: "prepared_item",
                columns: new[] { "prepared_show_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_prepared_item_track_id",
                table: "prepared_item",
                column: "track_id");

            migrationBuilder.CreateIndex(
                name: "ix_prepared_show_clock_id",
                table: "prepared_show",
                column: "clock_id");

            migrationBuilder.CreateIndex(
                name: "ix_prepared_show_station_id_date_block_key",
                table: "prepared_show",
                columns: new[] { "station_id", "date", "block_key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "prepared_item");

            migrationBuilder.DropTable(
                name: "prepared_show");
        }
    }
}
