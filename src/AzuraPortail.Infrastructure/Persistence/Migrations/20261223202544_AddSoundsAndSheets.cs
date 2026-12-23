using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSoundsAndSheets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "color",
                table: "show");

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "show",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "show",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "program");

            migrationBuilder.AddColumn<Guid>(
                name: "audio_version_id",
                table: "playout_item_media",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "audio_asset",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    rejection = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    lufs = table.Column<double>(type: "double precision", nullable: true),
                    peak_db = table.Column<double>(type: "double precision", nullable: true),
                    azuracast_media_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audio_asset", x => x.id);
                    table.CheckConstraint("ck_audio_asset_kind", "kind IN ('segment', 'spot', 'jingle', 'music', 'fallback')");
                    table.CheckConstraint("ck_audio_asset_status", "status IN ('processing', 'ready', 'rejected')");
                    table.ForeignKey(
                        name: "fk_audio_asset_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audio_asset_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audio_asset_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "audio_upload",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    received_bytes = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audio_upload", x => x.id);
                    table.ForeignKey(
                        name: "fk_audio_upload_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_audio_upload_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audio_upload_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "show_image",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    data = table.Column<byte[]>(type: "bytea", nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_show_image", x => x.id);
                    table.ForeignKey(
                        name: "fk_show_image_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_show_image_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "audio_version",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    origin = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    original_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    peaks = table.Column<byte[]>(type: "bytea", nullable: true),
                    edits = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audio_version", x => x.id);
                    table.CheckConstraint("ck_audio_version_origin", "origin IN ('upload', 'recording', 'edit', 'montage')");
                    table.ForeignKey(
                        name: "fk_audio_version_audio_asset_asset_id",
                        column: x => x.asset_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_show_kind",
                table: "show",
                sql: "kind IN ('program', 'segment')");

            migrationBuilder.CreateIndex(
                name: "ix_playout_item_media_audio_version_id",
                table: "playout_item_media",
                column: "audio_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_audio_asset_owner_id",
                table: "audio_asset",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_audio_asset_show_id",
                table: "audio_asset",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_audio_asset_station_id_created_at",
                table: "audio_asset",
                columns: new[] { "station_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audio_upload_owner_id_show_id_fingerprint",
                table: "audio_upload",
                columns: new[] { "owner_id", "show_id", "fingerprint" });

            migrationBuilder.CreateIndex(
                name: "ix_audio_upload_show_id",
                table: "audio_upload",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_audio_upload_station_id",
                table: "audio_upload",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_audio_version_asset_id_number",
                table: "audio_version",
                columns: new[] { "asset_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_show_image_show_id",
                table: "show_image",
                column: "show_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_show_image_station_id",
                table: "show_image",
                column: "station_id");

            migrationBuilder.AddForeignKey(
                name: "fk_playout_item_media_audio_version_audio_version_id",
                table: "playout_item_media",
                column: "audio_version_id",
                principalTable: "audio_version",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_playout_item_media_audio_version_audio_version_id",
                table: "playout_item_media");

            migrationBuilder.DropTable(
                name: "audio_upload");

            migrationBuilder.DropTable(
                name: "audio_version");

            migrationBuilder.DropTable(
                name: "show_image");

            migrationBuilder.DropTable(
                name: "audio_asset");

            migrationBuilder.DropCheckConstraint(
                name: "ck_show_kind",
                table: "show");

            migrationBuilder.DropIndex(
                name: "ix_playout_item_media_audio_version_id",
                table: "playout_item_media");

            migrationBuilder.DropColumn(
                name: "is_active",
                table: "show");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "show");

            migrationBuilder.DropColumn(
                name: "audio_version_id",
                table: "playout_item_media");

            migrationBuilder.AddColumn<string>(
                name: "color",
                table: "show",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);
        }
    }
}
