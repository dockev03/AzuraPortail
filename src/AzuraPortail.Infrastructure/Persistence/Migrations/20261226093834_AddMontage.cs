using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMontage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "delivered_at",
                table: "audio_version",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "montage_task_id",
                table: "audio_version",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "montage_task_id",
                table: "audio_upload",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "montage_task",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    show_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    editor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    open_to_all = table.Column<bool>(type: "boolean", nullable: false),
                    instructions = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    return_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    render_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    render_error = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    render_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    draft_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    draft_file_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    delivered_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    overdue_alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_montage_task", x => x.id);
                    table.CheckConstraint("ck_montage_task_render", "render_status IN ('processing', 'failed')");
                    table.CheckConstraint("ck_montage_task_status", "status IN ('open', 'assigned', 'delivered', 'returned', 'accepted', 'cancelled')");
                    table.ForeignKey(
                        name: "fk_montage_task_audio_asset_asset_id",
                        column: x => x.asset_id,
                        principalTable: "audio_asset",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_montage_task_show_show_id",
                        column: x => x.show_id,
                        principalTable: "show",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_montage_task_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_montage_task_users_editor_id",
                        column: x => x.editor_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_montage_task_users_requested_by_id",
                        column: x => x.requested_by_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "montage_comment",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position_ms = table.Column<int>(type: "integer", nullable: true),
                    text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_montage_comment", x => x.id);
                    table.ForeignKey(
                        name: "fk_montage_comment_montage_task_task_id",
                        column: x => x.task_id,
                        principalTable: "montage_task",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_montage_comment_station_station_id",
                        column: x => x.station_id,
                        principalTable: "station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_montage_comment_users_author_id",
                        column: x => x.author_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_audio_version_montage_task_id",
                table: "audio_version",
                column: "montage_task_id");

            migrationBuilder.CreateIndex(
                name: "ix_audio_upload_montage_task_id",
                table: "audio_upload",
                column: "montage_task_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload",
                sql: "num_nonnulls(show_id, campaign_id, NULLIF(is_jingle, false), montage_task_id) = 1");

            migrationBuilder.CreateIndex(
                name: "ix_montage_comment_author_id",
                table: "montage_comment",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ix_montage_comment_station_id",
                table: "montage_comment",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_montage_comment_task_id",
                table: "montage_comment",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ix_montage_task_asset_id",
                table: "montage_task",
                column: "asset_id",
                unique: true,
                filter: "status IN ('open', 'assigned', 'delivered', 'returned') AND deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_montage_task_editor_id",
                table: "montage_task",
                column: "editor_id");

            migrationBuilder.CreateIndex(
                name: "ix_montage_task_requested_by_id",
                table: "montage_task",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_montage_task_show_id",
                table: "montage_task",
                column: "show_id");

            migrationBuilder.CreateIndex(
                name: "ix_montage_task_station_id_created_at",
                table: "montage_task",
                columns: new[] { "station_id", "created_at" });

            migrationBuilder.AddForeignKey(
                name: "fk_audio_upload_montage_tasks_montage_task_id",
                table: "audio_upload",
                column: "montage_task_id",
                principalTable: "montage_task",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_audio_version_montage_tasks_montage_task_id",
                table: "audio_version",
                column: "montage_task_id",
                principalTable: "montage_task",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_audio_upload_montage_tasks_montage_task_id",
                table: "audio_upload");

            migrationBuilder.DropForeignKey(
                name: "fk_audio_version_montage_tasks_montage_task_id",
                table: "audio_version");

            migrationBuilder.DropTable(
                name: "montage_comment");

            migrationBuilder.DropTable(
                name: "montage_task");

            migrationBuilder.DropIndex(
                name: "ix_audio_version_montage_task_id",
                table: "audio_version");

            migrationBuilder.DropIndex(
                name: "ix_audio_upload_montage_task_id",
                table: "audio_upload");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload");

            migrationBuilder.DropColumn(
                name: "delivered_at",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "montage_task_id",
                table: "audio_version");

            migrationBuilder.DropColumn(
                name: "montage_task_id",
                table: "audio_upload");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audio_upload_target",
                table: "audio_upload",
                sql: "num_nonnulls(show_id, campaign_id, NULLIF(is_jingle, false)) = 1");
        }
    }
}
