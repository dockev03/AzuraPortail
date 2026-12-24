using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExpiryAndSlots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_segment_status",
                table: "segment");

            migrationBuilder.AddColumn<int>(
                name: "empty_slot_alert_minutes",
                table: "station",
                type: "integer",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.AddColumn<int>(
                name: "validity_hours",
                table: "show",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "fallback_version_id",
                table: "segment_slot",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expires_at",
                table: "audio_asset",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "slot_occurrence",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    slot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    author_alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    manager_alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    fallback_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_slot_occurrence", x => x.id);
                    table.ForeignKey(
                        name: "fk_slot_occurrence_playout_items_fallback_item_id",
                        column: x => x.fallback_item_id,
                        principalTable: "playout_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_slot_occurrence_segment_slot_slot_id",
                        column: x => x.slot_id,
                        principalTable: "segment_slot",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_slot_occurrence_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_segment_slot_fallback_version_id",
                table: "segment_slot",
                column: "fallback_version_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_segment_status",
                table: "segment",
                sql: "status IN ('submitted', 'approved', 'scheduled', 'rejected', 'withdrawn', 'expired')");

            migrationBuilder.CreateIndex(
                name: "ix_slot_occurrence_fallback_item_id",
                table: "slot_occurrence",
                column: "fallback_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_slot_occurrence_slot_id_due_at",
                table: "slot_occurrence",
                columns: new[] { "slot_id", "due_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_slot_occurrence_station_id",
                table: "slot_occurrence",
                column: "station_id");

            migrationBuilder.AddForeignKey(
                name: "fk_segment_slot_audio_version_fallback_version_id",
                table: "segment_slot",
                column: "fallback_version_id",
                principalTable: "audio_version",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_segment_slot_audio_version_fallback_version_id",
                table: "segment_slot");

            migrationBuilder.DropTable(
                name: "slot_occurrence");

            migrationBuilder.DropIndex(
                name: "ix_segment_slot_fallback_version_id",
                table: "segment_slot");

            migrationBuilder.DropCheckConstraint(
                name: "ck_segment_status",
                table: "segment");

            migrationBuilder.DropColumn(
                name: "empty_slot_alert_minutes",
                table: "station");

            migrationBuilder.DropColumn(
                name: "validity_hours",
                table: "show");

            migrationBuilder.DropColumn(
                name: "fallback_version_id",
                table: "segment_slot");

            migrationBuilder.DropColumn(
                name: "expires_at",
                table: "audio_asset");

            migrationBuilder.AddCheckConstraint(
                name: "ck_segment_status",
                table: "segment",
                sql: "status IN ('submitted', 'approved', 'scheduled', 'rejected', 'withdrawn')");
        }
    }
}
