using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class TranscriptCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "approved_at_utc",
                table: "attachment_transcripts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "approved_by_user_id",
                table: "attachment_transcripts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "corrected_at_utc",
                table: "attachment_transcripts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "corrected_by_user_id",
                table: "attachment_transcripts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "revision",
                table: "attachment_transcripts",
                type: "integer",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "approved_at_utc",
                table: "attachment_transcripts");

            migrationBuilder.DropColumn(
                name: "approved_by_user_id",
                table: "attachment_transcripts");

            migrationBuilder.DropColumn(
                name: "corrected_at_utc",
                table: "attachment_transcripts");

            migrationBuilder.DropColumn(
                name: "corrected_by_user_id",
                table: "attachment_transcripts");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "attachment_transcripts");
        }
    }
}
