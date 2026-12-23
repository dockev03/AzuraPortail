using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSoundCorrection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_version_origin",
                table: "audio_version");

            migrationBuilder.AddColumn<double>(
                name: "target_lufs",
                table: "station",
                type: "double precision",
                nullable: false,
                defaultValue: -16.0);

            migrationBuilder.AddColumn<double>(
                name: "target_peak_db",
                table: "station",
                type: "double precision",
                nullable: false,
                defaultValue: -1.0);

            migrationBuilder.AddColumn<int>(
                name: "expected_seconds",
                table: "show",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_clipped",
                table: "audio_version",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "leading_silence_ms",
                table: "audio_version",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "lufs",
                table: "audio_version",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "peak_db",
                table: "audio_version",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "silent_channel",
                table: "audio_version",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "target_lufs",
                table: "audio_version",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "trailing_silence_ms",
                table: "audio_version",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "current_version_id",
                table: "audio_asset",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_version_origin",
                table: "audio_version",
                sql: "origin IN ('upload', 'recording', 'edit', 'montage', 'correction')");

            migrationBuilder.CreateIndex(
                name: "ix_audio_asset_current_version_id",
                table: "audio_asset",
                column: "current_version_id");

            migrationBuilder.AddForeignKey(
                name: "fk_audio_asset_audio_versions_current_version_id",
                table: "audio_asset",
                column: "current_version_id",
                principalTable: "audio_version",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            // Sons déposés avant cette étape : mesurés et corrigés comme les autres.
            migrationBuilder.Sql(
                """
                INSERT INTO job (id, station_id, type, payload, status, run_at, attempts, max_attempts,
                                 dedup_key, created_at, updated_at)
                SELECT gen_random_uuid(), a.station_id, 'audio.analyze', jsonb_build_object('versionId', v.id),
                       'pending', now(), 0, 5, 'audio.analyze:' || v.id || ':measure', now(), now()
                FROM audio_asset a JOIN audio_version v ON v.asset_id = a.id
                WHERE a.status = 'ready' AND a.deleted_at IS NULL;

                UPDATE audio_asset SET status = 'processing' WHERE status = 'ready' AND deleted_at IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_audio_asset_audio_versions_current_version_id",
                table: "audio_asset");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_version_origin",
                table: "audio_version");

            migrationBuilder.DropIndex(
                name: "ix_audio_asset_current_version_id",
                table: "audio_asset");

            migrationBuilder.DropColumn(
                name: "target_lufs",
                table: "station");

            migrationBuilder.DropColumn(
                name: "target_peak_db",
                table: "station");

            migrationBuilder.DropColumn(
                name: "expected_seconds",
                table: "show");

            migrationBuilder.DropColumn(
                name: "is_clipped",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "leading_silence_ms",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "lufs",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "peak_db",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "silent_channel",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "target_lufs",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "trailing_silence_ms",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "current_version_id",
                table: "audio_asset");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_version_origin",
                table: "audio_version",
                sql: "origin IN ('upload', 'recording', 'edit', 'montage')");
        }
    }
}
