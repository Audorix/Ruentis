using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class RecordingTranscripts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "lines",
                table: "attachment_transcripts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "recordings",
                table: "ai_settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "progress",
                table: "ai_jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "lines",
                table: "attachment_transcripts");

            migrationBuilder.DropColumn(
                name: "recordings",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "progress",
                table: "ai_jobs");
        }
    }
}
