using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClocks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "clock_id",
                table: "template_slot",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "clock_id",
                table: "schedule_exception",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "title_rest_minutes",
                table: "music_category",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "clock",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock", x => x.id);
                    table.ForeignKey(
                        name: "fk_clock_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rotation_rule",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title_minutes = table.Column<int>(type: "integer", nullable: false),
                    artist_minutes = table.Column<int>(type: "integer", nullable: false),
                    album_minutes = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rotation_rule", x => x.id);
                    table.CheckConstraint("ck_rotation_rule_minutes", "title_minutes BETWEEN 0 AND 4320 AND artist_minutes BETWEEN 0 AND 1440 AND album_minutes BETWEEN 0 AND 1440");
                    table.ForeignKey(
                        name: "fk_rotation_rule_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "track_forbidden_window",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    track_id = table.Column<Guid>(type: "uuid", nullable: false),
                    days = table.Column<int>(type: "integer", nullable: false),
                    start = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_track_forbidden_window", x => x.id);
                    table.CheckConstraint("ck_track_forbidden_window_days", "days BETWEEN 1 AND 127");
                    table.ForeignKey(
                        name: "fk_track_forbidden_window_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_track_forbidden_window_track_track_id",
                        column: x => x.track_id,
                        principalTable: "track",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "clock_hour",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    clock_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    interruption_seconds = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock_hour", x => x.id);
                    table.CheckConstraint("ck_clock_hour_order", "ends_at > starts_at");
                    table.ForeignKey(
                        name: "fk_clock_hour_clock_clock_id",
                        column: x => x.clock_id,
                        principalTable: "clock",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_clock_hour_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "clock_slot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    clock_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock_slot", x => x.id);
                    table.ForeignKey(
                        name: "fk_clock_slot_clock_clock_id",
                        column: x => x.clock_id,
                        principalTable: "clock",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_clock_slot_music_category_category_id",
                        column: x => x.category_id,
                        principalTable: "music_category",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "clock_pick",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    hour_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    track_id = table.Column<Guid>(type: "uuid", nullable: true),
                    media_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    estimated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reserve = table.Column<bool>(type: "boolean", nullable: false),
                    relaxed = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    gap = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    last_played_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    candidates = table.Column<int>(type: "integer", nullable: false),
                    eligible = table.Column<int>(type: "integer", nullable: false),
                    pinned = table.Column<bool>(type: "boolean", nullable: false),
                    pin_lost = table.Column<bool>(type: "boolean", nullable: false),
                    playout_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock_pick", x => x.id);
                    table.CheckConstraint("ck_clock_pick_gap", "(media_ref IS NULL) = (gap IS NOT NULL)");
                    table.CheckConstraint("ck_clock_pick_relaxed", "relaxed IN ('none', 'album', 'artist', 'title')");
                    table.ForeignKey(
                        name: "fk_clock_pick_clock_hour_hour_id",
                        column: x => x.hour_id,
                        principalTable: "clock_hour",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_clock_pick_playout_item_playout_item_id",
                        column: x => x.playout_item_id,
                        principalTable: "playout_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_clock_pick_track_track_id",
                        column: x => x.track_id,
                        principalTable: "track",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_template_slot_clock_id",
                table: "template_slot",
                column: "clock_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_template_slot_clock",
                table: "template_slot",
                sql: "clock_id IS NULL OR kind = 'music'");

            migrationBuilder.CreateIndex(
                name: "ix_schedule_exception_clock_id",
                table: "schedule_exception",
                column: "clock_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_schedule_exception_clock",
                table: "schedule_exception",
                sql: "clock_id IS NULL OR (kind IS NOT NULL AND kind = 'music')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_music_category_rest",
                table: "music_category",
                sql: "title_rest_minutes BETWEEN 0 AND 4320");

            migrationBuilder.CreateIndex(
                name: "ix_clock_station_id_name",
                table: "clock",
                columns: new[] { "station_id", "name" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_clock_hour_clock_id",
                table: "clock_hour",
                column: "clock_id");

            migrationBuilder.CreateIndex(
                name: "ix_clock_hour_station_id_starts_at",
                table: "clock_hour",
                columns: new[] { "station_id", "starts_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clock_pick_hour_id_position",
                table: "clock_pick",
                columns: new[] { "hour_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clock_pick_playout_item_id",
                table: "clock_pick",
                column: "playout_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_clock_pick_track_id",
                table: "clock_pick",
                column: "track_id");

            migrationBuilder.CreateIndex(
                name: "ix_clock_slot_category_id",
                table: "clock_slot",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_clock_slot_clock_id_position",
                table: "clock_slot",
                columns: new[] { "clock_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rotation_rule_station_id",
                table: "rotation_rule",
                column: "station_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_track_forbidden_window_station_id",
                table: "track_forbidden_window",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_track_forbidden_window_track_id",
                table: "track_forbidden_window",
                column: "track_id");

            migrationBuilder.AddForeignKey(
                name: "fk_schedule_exception_music_clocks_clock_id",
                table: "schedule_exception",
                column: "clock_id",
                principalTable: "clock",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_template_slot_music_clocks_clock_id",
                table: "template_slot",
                column: "clock_id",
                principalTable: "clock",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_schedule_exception_music_clocks_clock_id",
                table: "schedule_exception");

            migrationBuilder.DropForeignKey(
                name: "fk_template_slot_music_clocks_clock_id",
                table: "template_slot");

            migrationBuilder.DropTable(
                name: "clock_pick");

            migrationBuilder.DropTable(
                name: "clock_slot");

            migrationBuilder.DropTable(
                name: "rotation_rule");

            migrationBuilder.DropTable(
                name: "track_forbidden_window");

            migrationBuilder.DropTable(
                name: "clock_hour");

            migrationBuilder.DropTable(
                name: "clock");

            migrationBuilder.DropIndex(
                name: "ix_template_slot_clock_id",
                table: "template_slot");

            migrationBuilder.DropCheckConstraint(
                name: "ck_template_slot_clock",
                table: "template_slot");

            migrationBuilder.DropIndex(
                name: "ix_schedule_exception_clock_id",
                table: "schedule_exception");

            migrationBuilder.DropCheckConstraint(
                name: "ck_schedule_exception_clock",
                table: "schedule_exception");

            migrationBuilder.DropCheckConstraint(
                name: "ck_music_category_rest",
                table: "music_category");

            migrationBuilder.DropColumn(
                name: "clock_id",
                table: "template_slot");

            migrationBuilder.DropColumn(
                name: "clock_id",
                table: "schedule_exception");

            migrationBuilder.DropColumn(
                name: "title_rest_minutes",
                table: "music_category");
        }
    }
}
