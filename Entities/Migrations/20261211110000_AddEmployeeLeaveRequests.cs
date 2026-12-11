using Entities.Models.Databases.SqlDb;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Entities.Migrations;

[DbContext(typeof(SqlServerContext))]
[Migration("20261211110000_AddEmployeeLeaveRequests")]
public sealed class AddEmployeeLeaveRequests : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(@"
IF COL_LENGTH(N'Employees', N'AnnualPaidLeaveDays') IS NULL ALTER TABLE [Employees] ADD [AnnualPaidLeaveDays] int NOT NULL CONSTRAINT [DF_Employees_AnnualPaidLeaveDays] DEFAULT 21;
IF OBJECT_ID(N'[EmployeeLeaveRequests]', N'U') IS NULL
BEGIN
 CREATE TABLE [EmployeeLeaveRequests] ([Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_EmployeeLeaveRequests] PRIMARY KEY, [BranchId] int NOT NULL, [EmployeeId] int NOT NULL, [FromDate] date NOT NULL, [ToDate] date NOT NULL, [IsPaid] bit NOT NULL, [Reason] nvarchar(500) NULL, [Status] nvarchar(20) NOT NULL, [DecidedBy] nvarchar(100) NULL, [DecisionDate] datetime2 NULL, [InsertDate] datetime2 NULL, [LastUpdate] datetime2 NULL, [IsDeleted] bit NOT NULL CONSTRAINT [DF_EmployeeLeaveRequests_IsDeleted] DEFAULT 0, [InsertUserCode] nvarchar(max) NULL, [UpdateUserCode] nvarchar(max) NULL, [DeleteUserCode] nvarchar(max) NULL, [DeleteDate] datetime2 NULL);
 CREATE INDEX [IX_EmployeeLeaveRequests_BranchId_EmployeeId_FromDate_ToDate] ON [EmployeeLeaveRequests] ([BranchId],[EmployeeId],[FromDate],[ToDate]);
 ALTER TABLE [EmployeeLeaveRequests] ADD CONSTRAINT [FK_EmployeeLeaveRequests_Employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [Employees] ([Id]);
END;");

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(@"IF OBJECT_ID(N'[EmployeeLeaveRequests]', N'U') IS NOT NULL DROP TABLE [EmployeeLeaveRequests]; IF COL_LENGTH(N'Employees', N'AnnualPaidLeaveDays') IS NOT NULL ALTER TABLE [Employees] DROP COLUMN [AnnualPaidLeaveDays];");
}
