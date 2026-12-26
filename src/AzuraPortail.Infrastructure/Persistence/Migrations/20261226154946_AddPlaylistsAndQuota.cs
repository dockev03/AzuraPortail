using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlaylistsAndQuota : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<int>>(
                name: "folder_playlist_ids",
                table: "track",
                type: "integer[]",
                nullable: false,
                defaultValueSql: "'{}'"); // La bibliothèque est déjà remplie.

            migrationBuilder.AddColumn<List<int>>(
                name: "playlist_ids",
                table: "track",
                type: "integer[]",
                nullable: false,
                defaultValueSql: "'{}'"); // La bibliothèque est déjà remplie.

            migrationBuilder.AddColumn<bool>(
                name: "excluded_from_quota",
                table: "music_category",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "playlist",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    azuracast_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    weight = table.Column<int>(type: "integer", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    jingle = table.Column<bool>(type: "boolean", nullable: false),
                    options = table.Column<List<string>>(type: "text[]", nullable: false),
                    schedule = table.Column<string>(type: "jsonb", nullable: false),
                    attached = table.Column<bool>(type: "boolean", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    feed_error = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    fed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_playlist", x => x.id);
                    table.CheckConstraint("ck_playlist_feed", "category_id IS NULL OR attached");
                    table.ForeignKey(
                        name: "fk_playlist_music_category_category_id",
                        column: x => x.category_id,
                        principalTable: "music_category",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_playlist_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "quota_slot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    days = table.Column<int>(type: "integer", nullable: false),
                    start = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    threshold = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quota_slot", x => x.id);
                    table.CheckConstraint("ck_quota_slot_days", "days BETWEEN 1 AND 127");
                    table.CheckConstraint("ck_quota_slot_threshold", "threshold BETWEEN 1 AND 100");
                    table.ForeignKey(
                        name: "fk_quota_slot_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_playlist_category_id",
                table: "playlist",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_playlist_station_id_azuracast_id",
                table: "playlist",
                columns: new[] { "station_id", "azuracast_id" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_playlist_station_id_category_id",
                table: "playlist",
                columns: new[] { "station_id", "category_id" },
                unique: true,
                filter: "category_id IS NOT NULL AND deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_quota_slot_station_id",
                table: "quota_slot",
                column: "station_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "playlist");

            migrationBuilder.DropTable(
                name: "quota_slot");

            migrationBuilder.DropColumn(
                name: "folder_playlist_ids",
                table: "track");

            migrationBuilder.DropColumn(
                name: "playlist_ids",
                table: "track");

            migrationBuilder.DropColumn(
                name: "excluded_from_quota",
                table: "music_category");
        }
    }
}
