using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVoiceTrackMix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "music_duck_db",
                table: "voice_track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "next_lead_ms",
                table: "voice_track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "voice_lead_ms",
                table: "voice_track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_voice_track_mix",
                table: "voice_track",
                sql: "num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 3 OR (previous_track_id IS NOT NULL AND num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 0 AND voice_lead_ms >= 0 AND next_lead_ms >= 0 AND music_duck_db BETWEEN -24 AND 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_voice_track_mix",
                table: "voice_track");

            migrationBuilder.DropColumn(
                name: "music_duck_db",
                table: "voice_track");

            migrationBuilder.DropColumn(
                name: "next_lead_ms",
                table: "voice_track");

            migrationBuilder.DropColumn(
                name: "voice_lead_ms",
                table: "voice_track");
        }
    }
}
