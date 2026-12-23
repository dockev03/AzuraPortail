using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlayout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "live_session",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_live_session", x => x.id);
                    table.CheckConstraint("ck_live_session_order", "ended_at >= started_at");
                    table.CheckConstraint("ck_live_session_source", "source IN ('studio', 'azuracast')");
                    table.ForeignKey(
                        name: "fk_live_session_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "live_signal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    live = table.Column<bool>(type: "boolean", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_live_signal", x => x.id);
                    table.CheckConstraint("ck_live_signal_source", "source IN ('studio', 'azuracast')");
                    table.ForeignKey(
                        name: "fk_live_signal_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "playout_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: true),
                    issue = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    interrupted = table.Column<bool>(type: "boolean", nullable: false),
                    studio_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    settled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_playout_item", x => x.id);
                    table.CheckConstraint("ck_playout_item_mode", "mode IN ('soft', 'strict')");
                    table.CheckConstraint("ck_playout_item_source", "source IN ('segment', 'ad_break', 'clock', 'fallback')");
                    table.CheckConstraint("ck_playout_item_status", "status IN ('planned', 'synced', 'aired', 'partial', 'missed', 'cancelled')");
                    table.CheckConstraint("ck_playout_item_window", "window_end >= due_at");
                    table.ForeignKey(
                        name: "fk_playout_item_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "playout_state",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    has_changes = table.Column<bool>(type: "boolean", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_playout_state", x => x.id);
                    table.ForeignKey(
                        name: "fk_playout_state_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "playout_item_media",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    media_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    artist = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    played_ms = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_playout_item_media", x => x.id);
                    table.CheckConstraint("ck_playout_item_media_duration", "duration_ms > 0");
                    table.CheckConstraint("ck_playout_item_media_status", "status IN ('aired', 'partial', 'missed')");
                    table.ForeignKey(
                        name: "fk_playout_item_media_playout_item_item_id",
                        column: x => x.item_id,
                        principalTable: "playout_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_play_plan_item_id",
                table: "play",
                column: "plan_item_id",
                filter: "plan_item_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_live_session_station_id",
                table: "live_session",
                column: "station_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_live_session_station_id_started_at",
                table: "live_session",
                columns: new[] { "station_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_live_signal_station_id_source",
                table: "live_signal",
                columns: new[] { "station_id", "source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_playout_item_station_id_due_at",
                table: "playout_item",
                columns: new[] { "station_id", "due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_playout_item_station_id_status",
                table: "playout_item",
                columns: new[] { "station_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_playout_item_media_item_id_position",
                table: "playout_item_media",
                columns: new[] { "item_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_playout_state_station_id",
                table: "playout_state",
                column: "station_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "live_session");

            migrationBuilder.DropTable(
                name: "live_signal");

            migrationBuilder.DropTable(
                name: "playout_item_media");

            migrationBuilder.DropTable(
                name: "playout_state");

            migrationBuilder.DropTable(
                name: "playout_item");

            migrationBuilder.DropIndex(
                name: "ix_play_plan_item_id",
                table: "play");
        }
    }
}
