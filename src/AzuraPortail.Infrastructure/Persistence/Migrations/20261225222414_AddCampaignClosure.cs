using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignClosure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_campaign_status",
                table: "campaign");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "closed_at",
                table: "campaign",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "api_key",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: true),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_key", x => x.id);
                    table.ForeignKey(
                        name: "fk_api_key_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "campaign_closure",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_campaign_closure", x => x.id);
                    table.ForeignKey(
                        name: "fk_campaign_closure_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalTable: "campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_campaign_closure_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "campaign_adjustment",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    closure_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    placement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    airing = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_campaign_adjustment", x => x.id);
                    table.CheckConstraint("ck_campaign_adjustment_kind", "kind IN ('late_proof', 'withdrawal')");
                    table.ForeignKey(
                        name: "fk_campaign_adjustment_campaign_closure_closure_id",
                        column: x => x.closure_id,
                        principalTable: "campaign_closure",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_campaign_adjustment_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_campaign_status",
                table: "campaign",
                sql: "status IN ('draft', 'approved', 'paused', 'cancelled', 'closed')");

            migrationBuilder.CreateIndex(
                name: "ix_api_key_station_id",
                table: "api_key",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_api_key_token_hash",
                table: "api_key",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_campaign_adjustment_closure_id_number",
                table: "campaign_adjustment",
                columns: new[] { "closure_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_campaign_adjustment_closure_id_placement_id_kind",
                table: "campaign_adjustment",
                columns: new[] { "closure_id", "placement_id", "kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_campaign_adjustment_station_id",
                table: "campaign_adjustment",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_campaign_closure_campaign_id",
                table: "campaign_closure",
                column: "campaign_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_campaign_closure_station_id",
                table: "campaign_closure",
                column: "station_id");

            // Un bilan de clôture et ses ajustements ne se réécrivent pas, quel que soit le code appelant.
            migrationBuilder.Sql("""
                CREATE FUNCTION campaign_closure_protect() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION '% est en ajout seulement', TG_TABLE_NAME;
                END
                $$;
                CREATE TRIGGER campaign_closure_rows BEFORE UPDATE OR DELETE ON campaign_closure
                    FOR EACH ROW EXECUTE FUNCTION campaign_closure_protect();
                CREATE TRIGGER campaign_closure_truncate BEFORE TRUNCATE ON campaign_closure
                    FOR EACH STATEMENT EXECUTE FUNCTION campaign_closure_protect();
                CREATE TRIGGER campaign_adjustment_rows BEFORE UPDATE OR DELETE ON campaign_adjustment
                    FOR EACH ROW EXECUTE FUNCTION campaign_closure_protect();
                CREATE TRIGGER campaign_adjustment_truncate BEFORE TRUNCATE ON campaign_adjustment
                    FOR EACH STATEMENT EXECUTE FUNCTION campaign_closure_protect();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "api_key");

            migrationBuilder.DropTable(
                name: "campaign_adjustment");

            migrationBuilder.DropTable(
                name: "campaign_closure");

            migrationBuilder.DropCheckConstraint(
                name: "ck_campaign_status",
                table: "campaign");

            migrationBuilder.Sql("""
                DROP FUNCTION campaign_closure_protect();
                UPDATE campaign SET status = 'cancelled' WHERE status = 'closed';
                """);

            migrationBuilder.DropColumn(
                name: "closed_at",
                table: "campaign");

            migrationBuilder.AddCheckConstraint(
                name: "ck_campaign_status",
                table: "campaign",
                sql: "status IN ('draft', 'approved', 'paused', 'cancelled')");
        }
    }
}
