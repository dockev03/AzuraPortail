using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSetupProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "setup_dismissed",
                table: "station",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "setup_done",
                table: "station",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "setup_dismissed",
                table: "station");

            migrationBuilder.DropColumn(
                name: "setup_done",
                table: "station");
        }
    }
}
