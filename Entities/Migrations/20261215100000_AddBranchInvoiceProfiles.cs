using Entities.Models.Databases.SqlDb;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Entities.Migrations;

[DbContext(typeof(SqlServerContext))]
[Migration("20261215100000_AddBranchInvoiceProfiles")]
public sealed class AddBranchInvoiceProfiles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(@"
IF COL_LENGTH(N'Branches', N'InvoiceProfilesJson') IS NULL ALTER TABLE [Branches] ADD [InvoiceProfilesJson] nvarchar(max) NULL;");

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(@"
IF COL_LENGTH(N'Branches', N'InvoiceProfilesJson') IS NOT NULL ALTER TABLE [Branches] DROP COLUMN [InvoiceProfilesJson];");
}
