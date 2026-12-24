using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "schedule_version",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_schedule_version", x => x.id);
                    table.CheckConstraint("ck_schedule_version_status", "(status = 'draft' AND number IS NULL AND published_at IS NULL)\nOR (status = 'published' AND number IS NOT NULL AND published_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_schedule_version_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_schedule_version_users_author_id",
                        column: x => x.author_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "schedule_exception",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    slot_key = table.Column<Guid>(type: "uuid", nullable: true),
                    time = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    duration_minutes = table.Column<int>(type: "integer", nullable: true),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    show_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_schedule_exception", x => x.id);
                    table.CheckConstraint("ck_schedule_exception_action", "(action = 'cancel' AND slot_key IS NOT NULL AND time IS NULL AND duration_minutes IS NULL\n    AND kind IS NULL AND show_id IS NULL)\nOR (((action = 'replace' AND slot_key IS NOT NULL) OR (action = 'add' AND slot_key IS NULL))\n    AND time IS NOT NULL AND duration_minutes IS NOT NULL AND kind IS NOT NULL\n    AND (show_id IS NOT NULL OR kind = 'music'))");
                    table.CheckConstraint("ck_schedule_exception_duration", "duration_minutes BETWEEN 5 AND 1440");
                    table.CheckConstraint("ck_schedule_exception_kind", "kind IN ('live', 'recorded', 'music')");
                    table.ForeignKey(
                        name: "fk_schedule_exception_schedule_version_version_id",
                        column: x => x.version_id,
                        principalTable: "schedule_version",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_schedule_exception_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_schedule_exception_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "template_slot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<int>(type: "integer", nullable: false),
                    time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_slot", x => x.id);
                    table.CheckConstraint("ck_template_slot_day", "day BETWEEN 0 AND 6");
                    table.CheckConstraint("ck_template_slot_duration", "duration_minutes BETWEEN 5 AND 1440");
                    table.CheckConstraint("ck_template_slot_kind", "kind IN ('live', 'recorded', 'music')");
                    table.CheckConstraint("ck_template_slot_show", "show_id IS NOT NULL OR kind = 'music'");
                    table.ForeignKey(
                        name: "fk_template_slot_schedule_version_version_id",
                        column: x => x.version_id,
                        principalTable: "schedule_version",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_template_slot_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_template_slot_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_schedule_exception_show_id",
                table: "schedule_exception",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_schedule_exception_station_id",
                table: "schedule_exception",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_schedule_exception_version_id_date_slot_key",
                table: "schedule_exception",
                columns: new[] { "version_id", "date", "slot_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_schedule_exception_version_id_key",
                table: "schedule_exception",
                columns: new[] { "version_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_schedule_version_author_id",
                table: "schedule_version",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ix_schedule_version_station_id",
                table: "schedule_version",
                column: "station_id",
                unique: true,
                filter: "status = 'draft' AND deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_schedule_version_station_id_number",
                table: "schedule_version",
                columns: new[] { "station_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_template_slot_show_id",
                table: "template_slot",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_template_slot_station_id",
                table: "template_slot",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_template_slot_version_id_key",
                table: "template_slot",
                columns: new[] { "version_id", "key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "schedule_exception");

            migrationBuilder.DropTable(
                name: "template_slot");

            migrationBuilder.DropTable(
                name: "schedule_version");
        }
    }
}
