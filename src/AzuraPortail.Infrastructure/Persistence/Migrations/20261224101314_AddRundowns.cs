using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRundowns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rundown",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    block_key = table.Column<Guid>(type: "uuid", nullable: false),
                    time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rundown", x => x.id);
                    table.CheckConstraint("ck_rundown_duration", "duration_minutes BETWEEN 5 AND 1440");
                    table.ForeignKey(
                        name: "fk_rundown_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rundown_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rundown_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rundown_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    label = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    artist = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    duration_seconds = table.Column<int>(type: "integer", nullable: false),
                    fixed_time = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    to_cut = table.Column<bool>(type: "boolean", nullable: false),
                    audio_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    playout_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pinned = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    locked_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rundown_item", x => x.id);
                    table.CheckConstraint("ck_rundown_item_duration", "duration_seconds >= 0");
                    table.CheckConstraint("ck_rundown_item_screen", "(type = 'ad_break') = (playout_item_id IS NOT NULL)");
                    table.CheckConstraint("ck_rundown_item_type", "type IN ('sound', 'mic', 'title', 'ad_break', 'note')");
                    table.ForeignKey(
                        name: "fk_rundown_item_audio_asset_audio_asset_id",
                        column: x => x.audio_asset_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rundown_item_playout_items_playout_item_id",
                        column: x => x.playout_item_id,
                        principalTable: "playout_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_rundown_item_rundown_rundown_id",
                        column: x => x.rundown_id,
                        principalTable: "rundown",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_rundown_item_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rundown_item_users_locked_by_id",
                        column: x => x.locked_by_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_rundown_show_id",
                table: "rundown",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_rundown_station_id_date_block_key_show_id",
                table: "rundown",
                columns: new[] { "station_id", "date", "block_key", "show_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rundown_item_audio_asset_id",
                table: "rundown_item",
                column: "audio_asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_rundown_item_locked_by_id",
                table: "rundown_item",
                column: "locked_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_rundown_item_playout_item_id",
                table: "rundown_item",
                column: "playout_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_rundown_item_rundown_id_playout_item_id",
                table: "rundown_item",
                columns: new[] { "rundown_id", "playout_item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rundown_item_rundown_id_position",
                table: "rundown_item",
                columns: new[] { "rundown_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_rundown_item_station_id",
                table: "rundown_item",
                column: "station_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rundown_item");

            migrationBuilder.DropTable(
                name: "rundown");
        }
    }
}
