using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdPlacement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ad_break",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    window_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    mode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    max_seconds = table.Column<int>(type: "integer", nullable: false),
                    opening_jingle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    closing_jingle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ad_break", x => x.id);
                    table.CheckConstraint("ck_ad_break_mode", "mode IN ('soft', 'strict')");
                    table.ForeignKey(
                        name: "fk_ad_break_ad_break_template_template_id",
                        column: x => x.template_id,
                        principalTable: "ad_break_template",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ad_break_audio_assets_closing_jingle_id",
                        column: x => x.closing_jingle_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ad_break_audio_assets_opening_jingle_id",
                        column: x => x.opening_jingle_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ad_break_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ad_shortfall",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    missing = table.Column<int>(type: "integer", nullable: false),
                    reasons = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ad_shortfall", x => x.id);
                    table.ForeignKey(
                        name: "fk_ad_shortfall_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalTable: "campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_ad_shortfall_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ad_placement",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ad_break_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    spot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ad_placement", x => x.id);
                    table.CheckConstraint("ck_ad_placement_status", "status IN ('planned', 'cancelled')");
                    table.ForeignKey(
                        name: "fk_ad_placement_ad_break_ad_break_id",
                        column: x => x.ad_break_id,
                        principalTable: "ad_break",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_ad_placement_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalTable: "campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ad_placement_spot_spot_id",
                        column: x => x.spot_id,
                        principalTable: "spot",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ad_break_closing_jingle_id",
                table: "ad_break",
                column: "closing_jingle_id");

            migrationBuilder.CreateIndex(
                name: "ix_ad_break_opening_jingle_id",
                table: "ad_break",
                column: "opening_jingle_id");

            migrationBuilder.CreateIndex(
                name: "ix_ad_break_station_id_due_at",
                table: "ad_break",
                columns: new[] { "station_id", "due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ad_break_template_id_date",
                table: "ad_break",
                columns: new[] { "template_id", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ad_placement_ad_break_id_campaign_id",
                table: "ad_placement",
                columns: new[] { "ad_break_id", "campaign_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ad_placement_campaign_id",
                table: "ad_placement",
                column: "campaign_id");

            migrationBuilder.CreateIndex(
                name: "ix_ad_placement_spot_id",
                table: "ad_placement",
                column: "spot_id");

            migrationBuilder.CreateIndex(
                name: "ix_ad_shortfall_campaign_id",
                table: "ad_shortfall",
                column: "campaign_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ad_shortfall_station_id",
                table: "ad_shortfall",
                column: "station_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ad_placement");

            migrationBuilder.DropTable(
                name: "ad_shortfall");

            migrationBuilder.DropTable(
                name: "ad_break");
        }
    }
}
