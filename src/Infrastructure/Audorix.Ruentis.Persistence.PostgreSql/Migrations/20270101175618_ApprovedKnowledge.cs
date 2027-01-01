using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class ApprovedKnowledge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "knowledge",
                table: "bots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "knowledge_sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_at_ticks = table.Column<long>(type: "bigint", nullable: false),
                    changed_at_ticks = table.Column<long>(type: "bigint", nullable: false),
                    checked_at_ticks = table.Column<long>(type: "bigint", nullable: true),
                    next_check_ticks = table.Column<long>(type: "bigint", nullable: true),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_knowledge_sources", x => x.id);
                    table.ForeignKey(
                        name: "fk_knowledge_sources_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_sources_next_check_ticks",
                table: "knowledge_sources",
                column: "next_check_ticks");

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_sources_organization_id_address",
                table: "knowledge_sources",
                columns: new[] { "organization_id", "address" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "knowledge_sources");

            migrationBuilder.DropColumn(
                name: "knowledge",
                table: "bots");
        }
    }
}
