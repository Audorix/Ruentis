using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class Phase131Reports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "abuse_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    reporter_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    reported_user_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    organization_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    for_installation = table.Column<bool>(type: "INTEGER", nullable: false),
                    reason = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    comment = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    conversation_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    message_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    message_body = table.Column<string>(type: "TEXT", nullable: true),
                    message_files_json = table.Column<string>(type: "TEXT", nullable: true),
                    message_sent_ticks = table.Column<long>(type: "INTEGER", nullable: true),
                    created_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                    closed_ticks = table.Column<long>(type: "INTEGER", nullable: true),
                    closed_by_user_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    close_note = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    message_deleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    member_removed = table.Column<bool>(type: "INTEGER", nullable: false),
                    account_disabled = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_abuse_reports", x => x.id);
                    table.ForeignKey(
                        name: "fk_abuse_reports_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_abuse_reports_for_installation_closed_ticks_created_ticks",
                table: "abuse_reports",
                columns: new[] { "for_installation", "closed_ticks", "created_ticks" });

            migrationBuilder.CreateIndex(
                name: "ix_abuse_reports_organization_id_closed_ticks_created_ticks",
                table: "abuse_reports",
                columns: new[] { "organization_id", "closed_ticks", "created_ticks" });

            migrationBuilder.CreateIndex(
                name: "ix_abuse_reports_reporter_id_reported_user_id",
                table: "abuse_reports",
                columns: new[] { "reporter_id", "reported_user_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "abuse_reports");
        }
    }
}
