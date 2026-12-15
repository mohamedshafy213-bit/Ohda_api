using Entities.Models.Databases.SqlDb;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Entities.Migrations;

[DbContext(typeof(SqlServerContext))]
[Migration("20261215090000_ExitPrintFields")]
public class ExitPrintFields : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("RecipientPosition", "ProductExitRequests", nullable: true);
        migrationBuilder.AddColumn<string>("IssuerPosition", "ProductExitRequests", nullable: true);
        migrationBuilder.AddColumn<string>("Unit", "ProductExitRequestItems", nullable: true);
        migrationBuilder.AddColumn<string>("SerialDisplay", "ProductExitRequestItems", nullable: true);
        migrationBuilder.AddColumn<string>("IssuedSerials", "ProductExitRequestItems", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("RecipientPosition", "ProductExitRequests");
        migrationBuilder.DropColumn("IssuerPosition", "ProductExitRequests");
        migrationBuilder.DropColumn("Unit", "ProductExitRequestItems");
        migrationBuilder.DropColumn("SerialDisplay", "ProductExitRequestItems");
        migrationBuilder.DropColumn("IssuedSerials", "ProductExitRequestItems");
    }
}
