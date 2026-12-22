using Entities.Models.Databases;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Entities.Migrations.Postgres;

[DbContext(typeof(RepositoryContext))]
[Migration("20261215100000_AddBranchInvoiceProfiles")]
public sealed class AddBranchInvoiceProfiles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "ALTER TABLE branches ADD COLUMN IF NOT EXISTS invoice_profiles_json text;");

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "ALTER TABLE branches DROP COLUMN IF EXISTS invoice_profiles_json;");
}
