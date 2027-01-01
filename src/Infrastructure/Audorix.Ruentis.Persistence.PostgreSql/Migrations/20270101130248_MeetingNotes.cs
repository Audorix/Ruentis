using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class MeetingNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "meeting_notes",
                table: "ai_settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "recording_notes",
                columns: table => new
                {
                    attachment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content = table.Column<string>(type: "text", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    written_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    edited_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    edited_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    shared_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    shared_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    was_shared = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recording_notes", x => x.attachment_id);
                    table.ForeignKey(
                        name: "fk_recording_notes_attachment_transcripts_attachment_id",
                        column: x => x.attachment_id,
                        principalTable: "attachment_transcripts",
                        principalColumn: "attachment_id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recording_notes");

            migrationBuilder.DropColumn(
                name: "meeting_notes",
                table: "ai_settings");
        }
    }
}
