using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class AiParticipants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "groups",
                table: "bots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_ai",
                table: "bots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "support",
                table: "bots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "bot_places",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    channel_id = table.Column<Guid>(type: "uuid", nullable: true),
                    added_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    added_at_ticks = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bot_places", x => x.id);
                    table.ForeignKey(
                        name: "fk_bot_places_bots_bot_id",
                        column: x => x.bot_id,
                        principalTable: "bots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bot_places_conversations_channel_id",
                        column: x => x.channel_id,
                        principalTable: "conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bot_places_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bot_places_bot_id_channel_id",
                table: "bot_places",
                columns: new[] { "bot_id", "channel_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bot_places_bot_id_workspace_id",
                table: "bot_places",
                columns: new[] { "bot_id", "workspace_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bot_places_channel_id",
                table: "bot_places",
                column: "channel_id");

            migrationBuilder.CreateIndex(
                name: "ix_bot_places_workspace_id",
                table: "bot_places",
                column: "workspace_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bot_places");

            migrationBuilder.DropColumn(
                name: "groups",
                table: "bots");

            migrationBuilder.DropColumn(
                name: "is_ai",
                table: "bots");

            migrationBuilder.DropColumn(
                name: "support",
                table: "bots");
        }
    }
}
