using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddManualPlacement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "manual_at",
                table: "ad_placement",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement",
                sql: "status IN ('planned', 'cancelled', 'aired', 'missed', 'made_good', 'excluded')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement");

            migrationBuilder.DropColumn(
                name: "manual_at",
                table: "ad_placement");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement",
                sql: "status IN ('planned', 'cancelled', 'aired', 'missed', 'made_good')");
        }
    }
}
