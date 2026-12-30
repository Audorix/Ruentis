using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class Phase165DirectoryGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "revision",
                table: "organization_directories",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "directory_grants",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_directory_grants", x => new { x.organization_id, x.user_id, x.kind, x.target_id });
                    table.ForeignKey(
                        name: "fk_directory_grants_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_directory_grants_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "directory_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    display_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    external_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    gives_administrator = table.Column<bool>(type: "boolean", nullable: false),
                    access_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at_ticks = table.Column<long>(type: "bigint", nullable: false),
                    updated_at_ticks = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_directory_groups", x => x.id);
                    table.ForeignKey(
                        name: "fk_directory_groups_access_groups_access_group_id",
                        column: x => x.access_group_id,
                        principalTable: "access_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_directory_groups_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "directory_group_members",
                columns: table => new
                {
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_directory_group_members", x => new { x.group_id, x.person_id });
                    table.ForeignKey(
                        name: "fk_directory_group_members_directory_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "directory_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_directory_group_members_directory_people_person_id",
                        column: x => x.person_id,
                        principalTable: "directory_people",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "directory_group_workspaces",
                columns: table => new
                {
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_administrator = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_directory_group_workspaces", x => new { x.group_id, x.workspace_id });
                    table.ForeignKey(
                        name: "fk_directory_group_workspaces_directory_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "directory_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_directory_group_workspaces_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_directory_grants_user_id",
                table: "directory_grants",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_directory_group_members_person_id",
                table: "directory_group_members",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "ix_directory_group_workspaces_workspace_id",
                table: "directory_group_workspaces",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_directory_groups_access_group_id",
                table: "directory_groups",
                column: "access_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_directory_groups_organization_id_normalized_name",
                table: "directory_groups",
                columns: new[] { "organization_id", "normalized_name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "directory_grants");

            migrationBuilder.DropTable(
                name: "directory_group_members");

            migrationBuilder.DropTable(
                name: "directory_group_workspaces");

            migrationBuilder.DropTable(
                name: "directory_groups");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "organization_directories");
        }
    }
}
