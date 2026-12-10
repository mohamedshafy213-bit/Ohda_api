using Entities.Models.Databases;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Entities.Migrations.Postgres;

[DbContext(typeof(RepositoryContext))]
[Migration("20261210140000_ScopeJobNumbersToBranch")]
public sealed class ScopeJobNumbersToBranch : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_constraint
                    WHERE conname = 'ix_job_cards_job_number'
                      AND conrelid = 'job_cards'::regclass) THEN
                    ALTER TABLE job_cards DROP CONSTRAINT ix_job_cards_job_number;
                END IF;
            END $$;
            DROP INDEX IF EXISTS ix_job_cards_job_number;
            CREATE UNIQUE INDEX IF NOT EXISTS ix_job_cards_branch_id_job_number
                ON job_cards (branch_id, job_number);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            DROP INDEX IF EXISTS ix_job_cards_branch_id_job_number;
            CREATE UNIQUE INDEX IF NOT EXISTS ix_job_cards_job_number
                ON job_cards (job_number);");
    }
}
