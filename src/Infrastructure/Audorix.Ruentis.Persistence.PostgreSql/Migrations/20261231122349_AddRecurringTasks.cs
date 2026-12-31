using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AddRecurringTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "recurring_tasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    group_key = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: true),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    data = table.Column<string>(type: "text", nullable: false),
                    mention_user_ids = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    run_when_missed = table.Column<bool>(type: "boolean", nullable: false),
                    is_paused = table.Column<bool>(type: "boolean", nullable: false),
                    pause_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    next_run_ticks = table.Column<long>(type: "bigint", nullable: false),
                    failures = table.Column<int>(type: "integer", nullable: false),
                    lease_token = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until_ticks = table.Column<long>(type: "bigint", nullable: false),
                    created_ticks = table.Column<long>(type: "bigint", nullable: false),
                    day_of_month = table.Column<int>(type: "integer", nullable: false),
                    frequency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    minute_of_day = table.Column<int>(type: "integer", nullable: false),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    weekdays = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recurring_tasks", x => x.id);
                    table.ForeignKey(
                        name: "fk_recurring_tasks_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_recurring_tasks_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_recurring_tasks_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "recurring_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    due_ticks = table.Column<long>(type: "bigint", nullable: false),
                    finished_ticks = table.Column<long>(type: "bigint", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recurring_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_recurring_runs_recurring_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "recurring_tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_recurring_runs_task_id_due_ticks",
                table: "recurring_runs",
                columns: new[] { "task_id", "due_ticks" });

            migrationBuilder.CreateIndex(
                name: "ix_recurring_tasks_conversation_id",
                table: "recurring_tasks",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_recurring_tasks_group_key",
                table: "recurring_tasks",
                column: "group_key");

            migrationBuilder.CreateIndex(
                name: "ix_recurring_tasks_is_paused_next_run_ticks",
                table: "recurring_tasks",
                columns: new[] { "is_paused", "next_run_ticks" });

            migrationBuilder.CreateIndex(
                name: "ix_recurring_tasks_organization_id",
                table: "recurring_tasks",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_recurring_tasks_user_id",
                table: "recurring_tasks",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recurring_runs");

            migrationBuilder.DropTable(
                name: "recurring_tasks");
        }
    }
}
