using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupervision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "artist",
                table: "live_signal",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "mic_open",
                table: "live_signal",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "title",
                table: "live_signal",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "component_state",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    component = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    value = table.Column<int>(type: "integer", nullable: true),
                    since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    fault_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_component_state", x => x.id);
                    table.CheckConstraint("ck_component_state_status", "status IN ('ok', 'down', 'offline')");
                    table.ForeignKey(
                        name: "fk_component_state_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "encoder_state",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    streaming = table.Column<bool>(type: "boolean", nullable: false),
                    silence = table.Column<bool>(type: "boolean", nullable: false),
                    clipping = table.Column<bool>(type: "boolean", nullable: false),
                    lufs = table.Column<double>(type: "double precision", nullable: true),
                    recording = table.Column<bool>(type: "boolean", nullable: false),
                    standby = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_encoder_state", x => x.id);
                    table.ForeignKey(
                        name: "fk_encoder_state_device_device_id",
                        column: x => x.device_id,
                        principalTable: "device",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_encoder_state_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_component_state_station_id_component",
                table: "component_state",
                columns: new[] { "station_id", "component" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_encoder_state_device_id",
                table: "encoder_state",
                column: "device_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_encoder_state_station_id",
                table: "encoder_state",
                column: "station_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "component_state");

            migrationBuilder.DropTable(
                name: "encoder_state");

            migrationBuilder.DropColumn(
                name: "artist",
                table: "live_signal");

            migrationBuilder.DropColumn(
                name: "mic_open",
                table: "live_signal");

            migrationBuilder.DropColumn(
                name: "title",
                table: "live_signal");
        }
    }
}
