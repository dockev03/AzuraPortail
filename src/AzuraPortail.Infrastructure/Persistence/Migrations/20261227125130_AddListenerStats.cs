using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddListenerStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "listener_stat_period",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: true),
                    span = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    cause = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    coverage = table.Column<double>(type: "double precision", nullable: false),
                    air_seconds = table.Column<long>(type: "bigint", nullable: false),
                    listeners = table.Column<int>(type: "integer", nullable: true),
                    connections = table.Column<int>(type: "integer", nullable: true),
                    listen_seconds = table.Column<long>(type: "bigint", nullable: true),
                    bot_listeners = table.Column<int>(type: "integer", nullable: true),
                    bot_connections = table.Column<int>(type: "integer", nullable: true),
                    bot_seconds = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_listener_stat_period", x => x.id);
                    table.CheckConstraint("ck_listener_stat_period_span", "span IN ('day', 'week', 'month')");
                    table.CheckConstraint("ck_listener_stat_period_status", "(status = 'collected' AND cause IS NULL AND num_nulls(listeners, connections, listen_seconds, bot_listeners, bot_connections, bot_seconds) = 0) OR (status = 'missing' AND cause IN ('expired', 'purged', 'unproven') AND num_nonnulls(listeners, connections, listen_seconds, bot_listeners, bot_connections, bot_seconds) = 0)");
                    table.ForeignKey(
                        name: "fk_listener_stat_period_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_listener_stat_period_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "listener_stat_line",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dimension = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    region = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    value = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    listeners = table.Column<int>(type: "integer", nullable: false),
                    connections = table.Column<int>(type: "integer", nullable: false),
                    listen_seconds = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_listener_stat_line", x => x.id);
                    table.CheckConstraint("ck_listener_stat_line_dimension", "dimension IN ('country', 'region', 'city', 'device', 'os', 'client', 'bot')");
                    table.ForeignKey(
                        name: "fk_listener_stat_line_listener_stat_period_period_id",
                        column: x => x.period_id,
                        principalTable: "listener_stat_period",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_listener_stat_line_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_listener_stat_line_period_id",
                table: "listener_stat_line",
                column: "period_id");

            migrationBuilder.CreateIndex(
                name: "ix_listener_stat_line_station_id",
                table: "listener_stat_line",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_listener_stat_period_show_id",
                table: "listener_stat_period",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_listener_stat_period_station_id_show_id_span_starts_on",
                table: "listener_stat_period",
                columns: new[] { "station_id", "show_id", "span", "starts_on" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "listener_stat_line");

            migrationBuilder.DropTable(
                name: "listener_stat_period");
        }
    }
}
