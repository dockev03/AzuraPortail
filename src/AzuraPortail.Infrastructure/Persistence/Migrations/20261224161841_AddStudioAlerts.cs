using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStudioAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "air_event",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    device_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_air_event", x => x.id);
                    table.CheckConstraint("ck_air_event_type", "type IN ('marker')");
                    table.ForeignKey(
                        name: "fk_air_event_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "studio_alert",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    playout_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    segment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    change = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    removed_version_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    removed_media_refs = table.Column<string[]>(type: "text[]", nullable: false),
                    seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    applied_h24at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    applied_studio_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_studio_alert", x => x.id);
                    table.CheckConstraint("ck_studio_alert_change", "change IN ('added', 'replaced', 'withdrawn')");
                    table.ForeignKey(
                        name: "fk_studio_alert_playout_item_playout_item_id",
                        column: x => x.playout_item_id,
                        principalTable: "playout_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_studio_alert_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_air_event_station_id_at",
                table: "air_event",
                columns: new[] { "station_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_air_event_station_id_event_id",
                table: "air_event",
                columns: new[] { "station_id", "event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_studio_alert_playout_item_id",
                table: "studio_alert",
                column: "playout_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_studio_alert_segment_id",
                table: "studio_alert",
                column: "segment_id");

            migrationBuilder.CreateIndex(
                name: "ix_studio_alert_station_id_window_end",
                table: "studio_alert",
                columns: new[] { "station_id", "window_end" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "air_event");

            migrationBuilder.DropTable(
                name: "studio_alert");
        }
    }
}
