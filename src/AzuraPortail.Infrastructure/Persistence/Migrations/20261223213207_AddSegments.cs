using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSegments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "azuracast_media_id",
                table: "audio_asset");

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "show",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "review_mode",
                table: "show",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "review");

            migrationBuilder.AddColumn<string>(
                name: "azuracast_media_id",
                table: "audio_version",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "segment_slot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    days = table.Column<int>(type: "integer", nullable: false),
                    time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    tolerance_minutes = table.Column<int>(type: "integer", nullable: false),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_segment_slot", x => x.id);
                    table.CheckConstraint("ck_segment_slot_days", "days BETWEEN 1 AND 127");
                    table.CheckConstraint("ck_segment_slot_mode", "mode IN ('soft', 'strict')");
                    table.ForeignKey(
                        name: "fk_segment_slot_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_segment_slot_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "show_member_policy",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    review_mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    can_approve = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_show_member_policy", x => x.id);
                    table.CheckConstraint("ck_show_member_policy_mode", "review_mode IN ('direct', 'review')");
                    table.ForeignKey(
                        name: "fk_show_member_policy_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_show_member_policy_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_show_member_policy_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "segment",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    audio_asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    intro = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    slot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    approved_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    playout_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_segment", x => x.id);
                    table.CheckConstraint("ck_segment_mode", "mode IN ('soft', 'strict')");
                    table.CheckConstraint("ck_segment_status", "status IN ('submitted', 'approved', 'scheduled', 'rejected', 'withdrawn')");
                    table.CheckConstraint("ck_segment_window", "window_end >= due_at");
                    table.ForeignKey(
                        name: "fk_segment_audio_asset_audio_asset_id",
                        column: x => x.audio_asset_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_segment_audio_version_approved_version_id",
                        column: x => x.approved_version_id,
                        principalTable: "audio_version",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_segment_playout_items_playout_item_id",
                        column: x => x.playout_item_id,
                        principalTable: "playout_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_segment_segment_slots_slot_id",
                        column: x => x.slot_id,
                        principalTable: "segment_slot",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_segment_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_segment_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_segment_users_author_id",
                        column: x => x.author_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_segment_approved_version_id",
                table: "segment",
                column: "approved_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_segment_audio_asset_id",
                table: "segment",
                column: "audio_asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_segment_author_id",
                table: "segment",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ix_segment_playout_item_id",
                table: "segment",
                column: "playout_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_segment_show_id",
                table: "segment",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_segment_slot_id",
                table: "segment",
                column: "slot_id");

            migrationBuilder.CreateIndex(
                name: "ix_segment_station_id_due_at",
                table: "segment",
                columns: new[] { "station_id", "due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_segment_slot_show_id",
                table: "segment_slot",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_segment_slot_station_id",
                table: "segment_slot",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_show_member_policy_show_id_user_id",
                table: "show_member_policy",
                columns: new[] { "show_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_show_member_policy_station_id",
                table: "show_member_policy",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_show_member_policy_user_id",
                table: "show_member_policy",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "segment");

            migrationBuilder.DropTable(
                name: "show_member_policy");

            migrationBuilder.DropTable(
                name: "segment_slot");

            migrationBuilder.DropColumn(
                name: "description",
                table: "show");

            migrationBuilder.DropColumn(
                name: "review_mode",
                table: "show");

            migrationBuilder.DropColumn(
                name: "azuracast_media_id",
                table: "audio_version");

            migrationBuilder.AddColumn<string>(
                name: "azuracast_media_id",
                table: "audio_asset",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }
    }
}
