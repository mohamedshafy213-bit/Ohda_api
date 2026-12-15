using Entities.Models.Databases.PostgresDb;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Entities.Migrations.Postgres;

[DbContext(typeof(PostgresContext))]
[Migration("20261215090000_ExitPrintFields")]
public class ExitPrintFields : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("recipient_position", "product_exit_requests", nullable: true);
        migrationBuilder.AddColumn<string>("issuer_position", "product_exit_requests", nullable: true);
        migrationBuilder.AddColumn<string>("unit", "product_exit_request_items", nullable: true);
        migrationBuilder.AddColumn<string>("serial_display", "product_exit_request_items", nullable: true);
        migrationBuilder.AddColumn<string>("issued_serials", "product_exit_request_items", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("recipient_position", "product_exit_requests");
        migrationBuilder.DropColumn("issuer_position", "product_exit_requests");
        migrationBuilder.DropColumn("unit", "product_exit_request_items");
        migrationBuilder.DropColumn("serial_display", "product_exit_request_items");
        migrationBuilder.DropColumn("issued_serials", "product_exit_request_items");
    }
}
