using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class TicketUpdates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "update_sent_at_ticks",
                table: "external_tickets",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ticket_updates",
                columns: table => new
                {
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload = table.Column<string>(type: "text", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_ticks = table.Column<long>(type: "bigint", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_ticks = table.Column<long>(type: "bigint", nullable: false),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ticket_updates", x => x.conversation_id);
                    table.ForeignKey(
                        name: "fk_ticket_updates_external_tickets_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "external_tickets",
                        principalColumn: "conversation_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ticket_updates_next_attempt_ticks",
                table: "ticket_updates",
                column: "next_attempt_ticks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ticket_updates");

            migrationBuilder.DropColumn(
                name: "update_sent_at_ticks",
                table: "external_tickets");
        }
    }
}
