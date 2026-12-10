using Entities.Models.Databases.SqlDb;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Entities.Migrations;

[DbContext(typeof(SqlServerContext))]
[Migration("20261210140000_ScopeJobNumbersToBranch")]
public sealed class ScopeJobNumbersToBranch : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            IF OBJECT_ID(N'[JobCards]', N'U') IS NOT NULL
            BEGIN
                IF EXISTS (SELECT 1 FROM sys.indexes
                    WHERE [name] = N'IX_JobCards_JobNumber'
                      AND [object_id] = OBJECT_ID(N'[JobCards]'))
                    DROP INDEX [IX_JobCards_JobNumber] ON [JobCards];

                IF NOT EXISTS (SELECT 1 FROM sys.indexes
                    WHERE [name] = N'IX_JobCards_BranchId_JobNumber'
                      AND [object_id] = OBJECT_ID(N'[JobCards]'))
                    CREATE UNIQUE INDEX [IX_JobCards_BranchId_JobNumber]
                        ON [JobCards] ([BranchId], [JobNumber]);
            END;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            IF OBJECT_ID(N'[JobCards]', N'U') IS NOT NULL
            BEGIN
                IF EXISTS (SELECT 1 FROM sys.indexes
                    WHERE [name] = N'IX_JobCards_BranchId_JobNumber'
                      AND [object_id] = OBJECT_ID(N'[JobCards]'))
                    DROP INDEX [IX_JobCards_BranchId_JobNumber] ON [JobCards];

                IF NOT EXISTS (SELECT 1 FROM sys.indexes
                    WHERE [name] = N'IX_JobCards_JobNumber'
                      AND [object_id] = OBJECT_ID(N'[JobCards]'))
                    CREATE UNIQUE INDEX [IX_JobCards_JobNumber] ON [JobCards] ([JobNumber]);
            END;");
    }
}
