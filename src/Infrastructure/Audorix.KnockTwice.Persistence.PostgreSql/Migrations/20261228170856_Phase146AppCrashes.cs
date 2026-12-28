using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.KnockTwice.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class Phase146AppCrashes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "app_crashes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    count = table.Column<int>(type: "integer", nullable: false),
                    first_seen_ticks = table.Column<long>(type: "bigint", nullable: false),
                    last_seen_ticks = table.Column<long>(type: "bigint", nullable: false),
                    platform = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    app_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    build = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    os_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    device = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    screen = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    stack = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_crashes", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_app_crashes_fingerprint",
                table: "app_crashes",
                column: "fingerprint",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_app_crashes_last_seen_ticks",
                table: "app_crashes",
                column: "last_seen_ticks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "app_crashes");
        }
    }
}
