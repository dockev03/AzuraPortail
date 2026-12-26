using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTrackCues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "cue_in_ms",
                table: "track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "cue_out_ms",
                table: "track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "fade_in_ms",
                table: "track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "fade_out_ms",
                table: "track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "intro_end_ms",
                table: "track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "outro_start_ms",
                table: "track",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "start_next_ms",
                table: "track",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cue_in_ms",
                table: "track");

            migrationBuilder.DropColumn(
                name: "cue_out_ms",
                table: "track");

            migrationBuilder.DropColumn(
                name: "fade_in_ms",
                table: "track");

            migrationBuilder.DropColumn(
                name: "fade_out_ms",
                table: "track");

            migrationBuilder.DropColumn(
                name: "intro_end_ms",
                table: "track");

            migrationBuilder.DropColumn(
                name: "outro_start_ms",
                table: "track");

            migrationBuilder.DropColumn(
                name: "start_next_ms",
                table: "track");
        }
    }
}
