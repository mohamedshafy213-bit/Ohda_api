using Entities.Models.Databases.SqlDb;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Entities.Migrations;

[DbContext(typeof(SqlServerContext))]
[Migration("20261203110000_EnforceJobBookingAndCairoDefault")]
public sealed class EnforceJobBookingAndCairoDefault : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF OBJECT_ID(N'[JobCards]', N'U') IS NOT NULL
               AND COL_LENGTH(N'JobCards', N'BookingId') IS NOT NULL
               AND OBJECT_ID(N'[bookings]', N'U') IS NOT NULL
            BEGIN
                IF EXISTS (
                    SELECT 1
                    FROM [JobCards] j
                    OUTER APPLY (
                        SELECT TOP (1) c.[Id]
                        FROM [Clients] c
                        WHERE c.[BranchId] = j.[BranchId] AND c.[IsDeleted] = 0
                        ORDER BY c.[Id]
                    ) client
                    OUTER APPLY (
                        SELECT TOP (1) b.[Id]
                        FROM [bays] b
                        WHERE b.[BranchId] = j.[BranchId] AND b.[IsDeleted] = 0
                        ORDER BY b.[Id]
                    ) bay
                    WHERE (j.[BookingId] IS NULL OR j.[BookingId] = 0 OR NOT EXISTS (
                        SELECT 1 FROM [bookings] linked
                        WHERE linked.[Id] = j.[BookingId] AND linked.[BranchId] = j.[BranchId]
                    ))
                      AND (client.[Id] IS NULL OR bay.[Id] IS NULL)
                )
                    THROW 51000, 'Create at least one client and one bay for each branch with unlinked jobs, then rerun the migration.', 1;

                INSERT INTO [bookings]
                    ([booking_number], [client_id], [vehicle_id], [bay_id], [booking_date],
                     [start_time], [end_time], [duration_minutes], [status], [source],
                     [notes], [InsertDate], [IsDeleted], [BranchId])
                SELECT
                    CONCAT(N'MIG-', j.[BranchId], N'-', j.[Id]),
                    COALESCE(ownClient.[Id], fallbackClient.[Id]),
                    j.[VehicleId],
                    bay.[Id],
                    CAST(COALESCE(j.[ClosedDate], j.[InsertDate], SYSUTCDATETIME()) AS date),
                    CAST('00:00:00' AS time),
                    CAST('00:01:00' AS time),
                    1,
                    6,
                    5,
                    CONCAT(N'حجز ترحيل غير تشغيلي لأمر الشغل التاريخي ', j.[JobNumber]),
                    COALESCE(j.[InsertDate], SYSUTCDATETIME()),
                    1,
                    j.[BranchId]
                FROM [JobCards] j
                OUTER APPLY (
                    SELECT TOP (1) c.[Id]
                    FROM [Clients] c
                    WHERE c.[Id] = j.[ClientId]
                      AND c.[BranchId] = j.[BranchId]
                      AND c.[IsDeleted] = 0
                ) ownClient
                OUTER APPLY (
                    SELECT TOP (1) c.[Id]
                    FROM [Clients] c
                    WHERE c.[BranchId] = j.[BranchId] AND c.[IsDeleted] = 0
                    ORDER BY c.[Id]
                ) fallbackClient
                OUTER APPLY (
                    SELECT TOP (1) b.[Id]
                    FROM [bays] b
                    WHERE b.[BranchId] = j.[BranchId] AND b.[IsDeleted] = 0
                    ORDER BY b.[Id]
                ) bay
                WHERE NOT EXISTS (
                      SELECT 1 FROM [bookings] existing
                      WHERE existing.[BranchId] = j.[BranchId]
                        AND existing.[booking_number] = CONCAT(N'MIG-', j.[BranchId], N'-', j.[Id])
                  )
                  AND (j.[BookingId] IS NULL OR j.[BookingId] = 0 OR NOT EXISTS (
                      SELECT 1 FROM [bookings] linked
                      WHERE linked.[Id] = j.[BookingId] AND linked.[BranchId] = j.[BranchId]
                  ));

                UPDATE j
                SET j.[BookingId] = b.[Id]
                FROM [JobCards] j
                INNER JOIN [bookings] b
                    ON b.[BranchId] = j.[BranchId]
                   AND b.[booking_number] = CONCAT(N'MIG-', j.[BranchId], N'-', j.[Id])
                WHERE j.[BookingId] IS NULL
                   OR j.[BookingId] = 0
                   OR NOT EXISTS (
                       SELECT 1 FROM [bookings] linked
                       WHERE linked.[Id] = j.[BookingId] AND linked.[BranchId] = j.[BranchId]
                   );

                IF EXISTS (
                    SELECT 1
                    FROM [JobCards]
                    GROUP BY [BranchId], [BookingId]
                    HAVING COUNT(*) > 1
                )
                    THROW 51001, 'Multiple jobs are linked to the same booking; resolve the duplicates before enforcing the unique constraint.', 1;

                IF NOT EXISTS (
                    SELECT 1 FROM sys.indexes
                    WHERE [object_id] = OBJECT_ID(N'[JobCards]')
                      AND [name] = N'IX_JobCards_BranchId_BookingId'
                )
                    CREATE UNIQUE INDEX [IX_JobCards_BranchId_BookingId] ON [JobCards] ([BranchId], [BookingId]);

                DECLARE @bookingFk sysname;
                SELECT TOP (1) @bookingFk = fk.[name]
                FROM sys.foreign_keys fk
                INNER JOIN sys.foreign_key_columns fkc ON fk.[object_id] = fkc.[constraint_object_id]
                WHERE fkc.[parent_object_id] = OBJECT_ID(N'[JobCards]')
                  AND fkc.[parent_column_id] = COLUMNPROPERTY(OBJECT_ID(N'[JobCards]'), N'BookingId', 'ColumnId');

                IF @bookingFk IS NOT NULL
                    EXEC(N'ALTER TABLE [JobCards] DROP CONSTRAINT ' + QUOTENAME(@bookingFk));

                ALTER TABLE [JobCards] ALTER COLUMN [BookingId] int NOT NULL;

                ALTER TABLE [JobCards] WITH CHECK
                    ADD CONSTRAINT [FK_JobCards_bookings_BookingId]
                    FOREIGN KEY ([BookingId]) REFERENCES [bookings] ([Id]) ON DELETE NO ACTION;
            END;

            IF OBJECT_ID(N'[Branches]', N'U') IS NOT NULL
               AND COL_LENGTH(N'Branches', N'TimeZone') IS NOT NULL
            BEGIN
                DECLARE @timeZoneDefault sysname;
                SELECT @timeZoneDefault = dc.[name]
                FROM sys.default_constraints dc
                INNER JOIN sys.columns c
                    ON c.[default_object_id] = dc.[object_id]
                WHERE c.[object_id] = OBJECT_ID(N'[Branches]')
                  AND c.[name] = N'TimeZone';

                IF @timeZoneDefault IS NOT NULL
                    EXEC(N'ALTER TABLE [Branches] DROP CONSTRAINT ' + QUOTENAME(@timeZoneDefault));

                ALTER TABLE [Branches]
                    ADD CONSTRAINT [DF_Branches_TimeZone] DEFAULT N'Africa/Cairo' FOR [TimeZone];

                UPDATE [Branches]
                SET [TimeZone] = N'Africa/Cairo'
                WHERE [TimeZone] IS NULL OR LTRIM(RTRIM([TimeZone])) = N''
                   OR [TimeZone] = N'Asia/Riyadh';
            END;

            IF OBJECT_ID(N'[Branches]', N'U') IS NOT NULL
               AND COL_LENGTH(N'Branches', N'AllowOvernightShifts') IS NULL
                ALTER TABLE [Branches] ADD [AllowOvernightShifts] bit NOT NULL CONSTRAINT [DF_Branches_AllowOvernightShifts] DEFAULT 0;

            IF OBJECT_ID(N'[Periods]', N'U') IS NULL
            BEGIN
                CREATE TABLE [Periods] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Periods] PRIMARY KEY,
                    [BranchId] int NOT NULL,
                    [Year] int NOT NULL,
                    [Month] int NOT NULL,
                    [StartDate] datetime2 NOT NULL,
                    [EndDate] datetime2 NOT NULL,
                    [Status] int NOT NULL,
                    [OpenedByUserId] bigint NULL,
                    [OpenedByUserName] nvarchar(max) NULL,
                    [OpenedAt] datetime2 NOT NULL,
                    [ClosedByUserId] bigint NULL,
                    [ClosedByUserName] nvarchar(max) NULL,
                    [ClosedAt] datetime2 NULL,
                    [InsertUserCode] nvarchar(max) NULL,
                    [InsertDate] datetime2 NULL,
                    [UpdateUserCode] nvarchar(max) NULL,
                    [LastUpdate] datetime2 NULL,
                    [IsDeleted] bit NOT NULL CONSTRAINT [DF_Periods_IsDeleted] DEFAULT 0,
                    [DeleteUserCode] nvarchar(max) NULL,
                    [DeleteDate] datetime2 NULL,
                    CONSTRAINT [FK_Periods_Branches_BranchId] FOREIGN KEY ([BranchId]) REFERENCES [Branches] ([Id])
                );
            END;

            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_Periods_BranchId_Year_Month')
                CREATE UNIQUE INDEX [IX_Periods_BranchId_Year_Month] ON [Periods] ([BranchId], [Year], [Month]);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_Periods_BranchId_Status')
                CREATE INDEX [IX_Periods_BranchId_Status] ON [Periods] ([BranchId], [Status]);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_Periods_BranchId_StartDate_EndDate')
                CREATE INDEX [IX_Periods_BranchId_StartDate_EndDate] ON [Periods] ([BranchId], [StartDate], [EndDate]);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_Periods_OneOpenPerBranch')
                CREATE UNIQUE INDEX [IX_Periods_OneOpenPerBranch] ON [Periods] ([BranchId]) WHERE [Status] = 1;
            IF OBJECT_ID(N'[DailyClosings]', N'U') IS NOT NULL
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_DailyClosings_BranchId_ClosingDate')
                    CREATE INDEX [IX_DailyClosings_BranchId_ClosingDate] ON [DailyClosings] ([BranchId], [ClosingDate]);
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_DailyClosings_BranchId_Status')
                    CREATE INDEX [IX_DailyClosings_BranchId_Status] ON [DailyClosings] ([BranchId], [Status]);
            END;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS (
                SELECT 1 FROM sys.foreign_keys
                WHERE [name] = N'FK_JobCards_bookings_BookingId'
                  AND [parent_object_id] = OBJECT_ID(N'[JobCards]')
            )
                ALTER TABLE [JobCards] DROP CONSTRAINT [FK_JobCards_bookings_BookingId];

            IF EXISTS (
                SELECT 1 FROM sys.indexes
                WHERE [name] = N'IX_JobCards_BranchId_BookingId'
                  AND [object_id] = OBJECT_ID(N'[JobCards]')
            )
                DROP INDEX [IX_JobCards_BranchId_BookingId] ON [JobCards];

            IF OBJECT_ID(N'[JobCards]', N'U') IS NOT NULL
               AND COL_LENGTH(N'JobCards', N'BookingId') IS NOT NULL
                ALTER TABLE [JobCards] ALTER COLUMN [BookingId] int NULL;

            IF OBJECT_ID(N'[Branches]', N'U') IS NOT NULL
               AND COL_LENGTH(N'Branches', N'TimeZone') IS NOT NULL
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM sys.default_constraints
                    WHERE [name] = N'DF_Branches_TimeZone'
                      AND [parent_object_id] = OBJECT_ID(N'[Branches]')
                )
                    ALTER TABLE [Branches] DROP CONSTRAINT [DF_Branches_TimeZone];

                ALTER TABLE [Branches]
                    ADD CONSTRAINT [DF_Branches_TimeZone] DEFAULT N'Asia/Riyadh' FOR [TimeZone];
            END;

            IF OBJECT_ID(N'[Periods]', N'U') IS NOT NULL DROP TABLE [Periods];
            IF OBJECT_ID(N'[Branches]', N'U') IS NOT NULL
               AND COL_LENGTH(N'Branches', N'AllowOvernightShifts') IS NOT NULL
                ALTER TABLE [Branches] DROP COLUMN [AllowOvernightShifts];
            """);
    }
}
