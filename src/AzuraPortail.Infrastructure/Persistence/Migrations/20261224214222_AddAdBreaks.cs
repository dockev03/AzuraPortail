using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdBreaks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload");

            migrationBuilder.AddColumn<bool>(
                name: "is_jingle",
                table: "audio_upload",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ad_break_template",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    days = table.Column<int>(type: "integer", nullable: false),
                    time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    mode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    tolerance_minutes = table.Column<int>(type: "integer", nullable: false),
                    max_seconds = table.Column<int>(type: "integer", nullable: false),
                    opening_jingle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    closing_jingle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ad_break_template", x => x.id);
                    table.CheckConstraint("ck_ad_break_template_mode", "mode IN ('soft', 'strict')");
                    table.ForeignKey(
                        name: "fk_ad_break_template_audio_assets_closing_jingle_id",
                        column: x => x.closing_jingle_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ad_break_template_audio_assets_opening_jingle_id",
                        column: x => x.opening_jingle_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ad_break_template_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ad_sector_rule",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sector = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    mention = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    confirmed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ad_sector_rule", x => x.id);
                    table.ForeignKey(
                        name: "fk_ad_sector_rule_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ad_forbidden_window",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    days = table.Column<int>(type: "integer", nullable: false),
                    start = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ad_forbidden_window", x => x.id);
                    table.ForeignKey(
                        name: "fk_ad_forbidden_window_ad_sector_rule_rule_id",
                        column: x => x.rule_id,
                        principalTable: "ad_sector_rule",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload",
                sql: "num_nonnulls(show_id, campaign_id, NULLIF(is_jingle, false)) = 1");

            migrationBuilder.CreateIndex(
                name: "ix_ad_break_template_closing_jingle_id",
                table: "ad_break_template",
                column: "closing_jingle_id");

            migrationBuilder.CreateIndex(
                name: "ix_ad_break_template_opening_jingle_id",
                table: "ad_break_template",
                column: "opening_jingle_id");

            migrationBuilder.CreateIndex(
                name: "ix_ad_break_template_station_id",
                table: "ad_break_template",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_ad_forbidden_window_rule_id",
                table: "ad_forbidden_window",
                column: "rule_id");

            migrationBuilder.CreateIndex(
                name: "ix_ad_sector_rule_station_id_sector",
                table: "ad_sector_rule",
                columns: new[] { "station_id", "sector" },
                unique: true);

            // Aucune mention n'avait été vérifiée : les spots d'alcool déjà validés repassent en attente.
            migrationBuilder.Sql("""
                UPDATE spot SET status = 'pending', approved_version_id = NULL, decided_by_id = NULL,
                    decided_at = NULL, updated_at = now()
                WHERE status = 'approved' AND campaign_id IN (
                    SELECT c.id FROM campaign c JOIN advertiser a ON a.id = c.advertiser_id
                    WHERE a.sector = 'alcohol');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ad_break_template");

            migrationBuilder.DropTable(
                name: "ad_forbidden_window");

            migrationBuilder.DropTable(
                name: "ad_sector_rule");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload");

            migrationBuilder.DropColumn(
                name: "is_jingle",
                table: "audio_upload");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload",
                sql: "(show_id IS NULL) <> (campaign_id IS NULL)");
        }
    }
}
