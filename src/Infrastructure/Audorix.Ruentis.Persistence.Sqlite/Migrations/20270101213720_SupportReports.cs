using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class SupportReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "support_reports",
                table: "ai_settings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "support_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    organization_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    user_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    days = table.Column<int>(type: "INTEGER", nullable: false),
                    language = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    model = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    cases = table.Column<int>(type: "INTEGER", nullable: false),
                    partial = table.Column<bool>(type: "INTEGER", nullable: false),
                    started_at_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    finished_at_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    error_code = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_support_reports", x => x.id);
                    table.ForeignKey(
                        name: "fk_support_reports_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "support_report_cases",
                columns: table => new
                {
                    report_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    conversation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    position = table.Column<int>(type: "INTEGER", nullable: false),
                    earlier = table.Column<bool>(type: "INTEGER", nullable: false),
                    sorted = table.Column<bool>(type: "INTEGER", nullable: false),
                    topic = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_support_report_cases", x => new { x.report_id, x.conversation_id });
                    table.ForeignKey(
                        name: "fk_support_report_cases_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_support_report_cases_support_reports_report_id",
                        column: x => x.report_id,
                        principalTable: "support_reports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "support_report_topics",
                columns: table => new
                {
                    report_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    topic = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    about = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_support_report_topics", x => new { x.report_id, x.topic });
                    table.ForeignKey(
                        name: "fk_support_report_topics_support_reports_report_id",
                        column: x => x.report_id,
                        principalTable: "support_reports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_support_report_cases_conversation_id",
                table: "support_report_cases",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_support_reports_organization_id_user_id",
                table: "support_reports",
                columns: new[] { "organization_id", "user_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "support_report_cases");

            migrationBuilder.DropTable(
                name: "support_report_topics");

            migrationBuilder.DropTable(
                name: "support_reports");

            migrationBuilder.DropColumn(
                name: "support_reports",
                table: "ai_settings");
        }
    }
}
