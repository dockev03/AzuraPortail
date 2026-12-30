using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStudioRecordings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "duration_ms",
                table: "recording_track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "isrc",
                table: "recording_track",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "declared_name",
                table: "recording_part",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "declared_sha256",
                table: "recording_part",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "declared_size",
                table: "recording_part",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "declared_hash",
                table: "recording",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "duration_ms",
                table: "declared_track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "isrc",
                table: "declared_track",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "owner_id",
                table: "audio_upload",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "device_id",
                table: "audio_upload",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "owner_id",
                table: "audio_asset",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "device_id",
                table: "audio_asset",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_recording_track_duration",
                table: "recording_track",
                sql: "duration_ms > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_recording_part_declared",
                table: "recording_part",
                sql: "num_nulls(declared_sha256, declared_size, declared_name) IN (0, 3)");

            migrationBuilder.CreateIndex(
                name: "ix_audio_upload_device_id",
                table: "audio_upload",
                column: "device_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_upload_owner",
                table: "audio_upload",
                sql: "num_nonnulls(owner_id, device_id) = 1");

            migrationBuilder.CreateIndex(
                name: "ix_audio_asset_device_id",
                table: "audio_asset",
                column: "device_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_asset_owner",
                table: "audio_asset",
                sql: "num_nonnulls(owner_id, device_id) = 1");

            migrationBuilder.AddForeignKey(
                name: "fk_audio_asset_devices_device_id",
                table: "audio_asset",
                column: "device_id",
                principalTable: "device",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_audio_upload_devices_device_id",
                table: "audio_upload",
                column: "device_id",
                principalTable: "device",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_audio_asset_devices_device_id",
                table: "audio_asset");

            migrationBuilder.DropForeignKey(
                name: "fk_audio_upload_devices_device_id",
                table: "audio_upload");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recording_track_duration",
                table: "recording_track");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recording_part_declared",
                table: "recording_part");

            migrationBuilder.DropIndex(
                name: "ix_audio_upload_device_id",
                table: "audio_upload");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_upload_owner",
                table: "audio_upload");

            migrationBuilder.DropIndex(
                name: "ix_audio_asset_device_id",
                table: "audio_asset");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_asset_owner",
                table: "audio_asset");

            migrationBuilder.DropColumn(
                name: "duration_ms",
                table: "recording_track");

            migrationBuilder.DropColumn(
                name: "isrc",
                table: "recording_track");

            migrationBuilder.DropColumn(
                name: "declared_name",
                table: "recording_part");

            migrationBuilder.DropColumn(
                name: "declared_sha256",
                table: "recording_part");

            migrationBuilder.DropColumn(
                name: "declared_size",
                table: "recording_part");

            migrationBuilder.DropColumn(
                name: "declared_hash",
                table: "recording");

            migrationBuilder.DropColumn(
                name: "duration_ms",
                table: "declared_track");

            migrationBuilder.DropColumn(
                name: "isrc",
                table: "declared_track");

            migrationBuilder.DropColumn(
                name: "device_id",
                table: "audio_upload");

            migrationBuilder.DropColumn(
                name: "device_id",
                table: "audio_asset");

            migrationBuilder.AlterColumn<Guid>(
                name: "owner_id",
                table: "audio_upload",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "owner_id",
                table: "audio_asset",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
