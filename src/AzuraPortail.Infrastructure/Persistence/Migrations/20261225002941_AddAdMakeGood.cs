using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdMakeGood : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "alerted_at",
                table: "ad_placement",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "makes_good_id",
                table: "ad_placement",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_ad_placement_makes_good_id",
                table: "ad_placement",
                column: "makes_good_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement",
                sql: "status IN ('planned', 'cancelled', 'aired', 'missed', 'made_good')");

            migrationBuilder.AddForeignKey(
                name: "fk_ad_placement_ad_placement_makes_good_id",
                table: "ad_placement",
                column: "makes_good_id",
                principalTable: "ad_placement",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_ad_placement_ad_placement_makes_good_id",
                table: "ad_placement");

            migrationBuilder.DropIndex(
                name: "ix_ad_placement_makes_good_id",
                table: "ad_placement");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement");

            migrationBuilder.DropColumn(
                name: "alerted_at",
                table: "ad_placement");

            migrationBuilder.DropColumn(
                name: "makes_good_id",
                table: "ad_placement");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ad_placement_status",
                table: "ad_placement",
                sql: "status IN ('planned', 'cancelled', 'aired', 'missed')");
        }
    }
}
