using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVoiceTrackChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "next_track_id",
                table: "voice_track",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "previous_track_id",
                table: "voice_track",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_voice_track_next_track_id",
                table: "voice_track",
                column: "next_track_id");

            migrationBuilder.CreateIndex(
                name: "ix_voice_track_previous_track_id",
                table: "voice_track",
                column: "previous_track_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_voice_track_chain",
                table: "voice_track",
                sql: "(previous_track_id IS NULL) = (next_track_id IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_voice_track_tracks_next_track_id",
                table: "voice_track",
                column: "next_track_id",
                principalTable: "track",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_voice_track_tracks_previous_track_id",
                table: "voice_track",
                column: "previous_track_id",
                principalTable: "track",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_voice_track_tracks_next_track_id",
                table: "voice_track");

            migrationBuilder.DropForeignKey(
                name: "fk_voice_track_tracks_previous_track_id",
                table: "voice_track");

            migrationBuilder.DropIndex(
                name: "ix_voice_track_next_track_id",
                table: "voice_track");

            migrationBuilder.DropIndex(
                name: "ix_voice_track_previous_track_id",
                table: "voice_track");

            migrationBuilder.DropCheckConstraint(
                name: "ck_voice_track_chain",
                table: "voice_track");

            migrationBuilder.DropColumn(
                name: "next_track_id",
                table: "voice_track");

            migrationBuilder.DropColumn(
                name: "previous_track_id",
                table: "voice_track");
        }
    }
}
