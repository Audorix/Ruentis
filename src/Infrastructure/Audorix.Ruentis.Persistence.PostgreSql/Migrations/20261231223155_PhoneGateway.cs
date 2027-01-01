using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Ruentis.Persistence.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class PhoneGateway : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "key_hash",
                table: "native_push_devices",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "push_gateway_registration",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    server_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    protected_key = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    registered_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_sent_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    problem = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    wait_until_ticks = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_push_gateway_registration", x => x.id);
                    table.CheckConstraint("ck_push_gateway_registration_single", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "pushed_notices",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    protected_content = table.Column<string>(type: "text", nullable: false),
                    next_attempt_ticks = table.Column<long>(type: "bigint", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    claimed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    expires_at_ticks = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pushed_notices", x => x.id);
                    table.ForeignKey(
                        name: "fk_pushed_notices_native_push_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "native_push_devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pushed_notices_device_id",
                table: "pushed_notices",
                column: "device_id");

            migrationBuilder.CreateIndex(
                name: "ix_pushed_notices_expires_at_ticks",
                table: "pushed_notices",
                column: "expires_at_ticks");

            migrationBuilder.CreateIndex(
                name: "ix_pushed_notices_next_attempt_ticks",
                table: "pushed_notices",
                column: "next_attempt_ticks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "push_gateway_registration");

            migrationBuilder.DropTable(
                name: "pushed_notices");

            migrationBuilder.DropColumn(
                name: "key_hash",
                table: "native_push_devices");
        }
    }
}
