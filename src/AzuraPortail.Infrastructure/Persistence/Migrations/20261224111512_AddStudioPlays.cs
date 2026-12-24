using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzuraPortail.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStudioPlays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "audio_version_id",
                table: "play",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fingerprint",
                table: "play",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "isrc",
                table: "play",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "audio_version_id",
                table: "play");

            migrationBuilder.DropColumn(
                name: "fingerprint",
                table: "play");

            migrationBuilder.DropColumn(
                name: "isrc",
                table: "play");
        }
    }
}
