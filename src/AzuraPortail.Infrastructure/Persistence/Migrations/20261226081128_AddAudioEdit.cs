using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAudioEdit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "was_retained",
                table: "audio_version",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "edit_status",
                table: "audio_asset",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_asset_edit_status",
                table: "audio_asset",
                sql: "edit_status IN ('rendering', 'failed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_asset_edit_status",
                table: "audio_asset");

            migrationBuilder.DropColumn(
                name: "was_retained",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "edit_status",
                table: "audio_asset");
        }
    }
}
