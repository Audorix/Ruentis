using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class WebsiteAssistants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "assistant_module",
                table: "widgets",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "assistant_user_id",
                table: "widgets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "details",
                table: "visitors",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "from_assistant",
                table: "support_events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "assistant_ended_at_utc",
                table: "conversations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "assistant_user_id",
                table: "conversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "widget_id",
                table: "bots",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "assistant_turns",
                columns: table => new
                {
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    enqueued_ticks = table.Column<long>(type: "bigint", nullable: false),
                    lease_token = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until_ticks = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assistant_turns", x => x.conversation_id);
                    table.ForeignKey(
                        name: "fk_assistant_turns_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bots_widget_id_name",
                table: "bots",
                columns: new[] { "widget_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_assistant_turns_enqueued_ticks",
                table: "assistant_turns",
                column: "enqueued_ticks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_turns");

            migrationBuilder.DropIndex(
                name: "ix_bots_widget_id_name",
                table: "bots");

            migrationBuilder.DropColumn(
                name: "assistant_module",
                table: "widgets");

            migrationBuilder.DropColumn(
                name: "assistant_user_id",
                table: "widgets");

            migrationBuilder.DropColumn(
                name: "details",
                table: "visitors");

            migrationBuilder.DropColumn(
                name: "from_assistant",
                table: "support_events");

            migrationBuilder.DropColumn(
                name: "assistant_ended_at_utc",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "assistant_user_id",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "widget_id",
                table: "bots");
        }
    }
}
