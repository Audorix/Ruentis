using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class Phase169IncomingMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "automated",
                table: "conversation_events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "incoming_addresses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sender_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    secret_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    secret_ending = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_ticks = table.Column<long>(type: "bigint", nullable: false),
                    last_used_at_ticks = table.Column<long>(type: "bigint", nullable: true),
                    removed_at_ticks = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_incoming_addresses", x => x.id);
                    table.ForeignKey(
                        name: "fk_incoming_addresses_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_incoming_addresses_conversation_id",
                table: "incoming_addresses",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_incoming_addresses_organization_id",
                table: "incoming_addresses",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_incoming_addresses_secret_hash",
                table: "incoming_addresses",
                column: "secret_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "incoming_addresses");

            migrationBuilder.DropColumn(
                name: "automated",
                table: "conversation_events");
        }
    }
}
