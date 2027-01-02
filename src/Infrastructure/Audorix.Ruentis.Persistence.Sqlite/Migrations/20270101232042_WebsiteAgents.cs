using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class WebsiteAgents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_bots_widget_id_name",
                table: "bots");

            migrationBuilder.AddColumn<Guid>(
                name: "supervised_assistant_id",
                table: "conversations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "website_agent",
                table: "ai_settings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "proposed_answers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    conversation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    sequence = table.Column<long>(type: "INTEGER", nullable: false),
                    text = table.Column<string>(type: "TEXT", nullable: true),
                    missing = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    sources = table.Column<string>(type: "TEXT", nullable: false),
                    source_ids = table.Column<string>(type: "TEXT", nullable: false),
                    created_at_ticks = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposed_answers", x => x.id);
                    table.ForeignKey(
                        name: "fk_proposed_answers_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "website_agents",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    questions = table.Column<string>(type: "TEXT", nullable: false),
                    language = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_website_agents", x => x.organization_id);
                    table.ForeignKey(
                        name: "fk_website_agents_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bots_widget_id_name_is_ai",
                table: "bots",
                columns: new[] { "widget_id", "name", "is_ai" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_proposed_answers_conversation_id",
                table: "proposed_answers",
                column: "conversation_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "proposed_answers");

            migrationBuilder.DropTable(
                name: "website_agents");

            migrationBuilder.DropIndex(
                name: "ix_bots_widget_id_name_is_ai",
                table: "bots");

            migrationBuilder.DropColumn(
                name: "supervised_assistant_id",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "website_agent",
                table: "ai_settings");

            migrationBuilder.CreateIndex(
                name: "ix_bots_widget_id_name",
                table: "bots",
                columns: new[] { "widget_id", "name" },
                unique: true);
        }
    }
}
