using Entities.Models.Databases.SqlDb;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Entities.Migrations;

[DbContext(typeof(SqlServerContext))]
[Migration("20261211100000_AddEmployeeLoans")]
public sealed class AddEmployeeLoans : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(@"
IF COL_LENGTH(N'Payrolls', N'PaidAmount') IS NULL ALTER TABLE [Payrolls] ADD [PaidAmount] decimal(18,2) NOT NULL CONSTRAINT [DF_Payrolls_PaidAmount] DEFAULT 0;
UPDATE [Payrolls] SET [PaidAmount] = [NetSalary] WHERE [IsPaid] = 1 AND [PaidAmount] = 0;
IF COL_LENGTH(N'EmployeeAttendances', N'LateMinutes') IS NULL ALTER TABLE [EmployeeAttendances] ADD [LateMinutes] int NOT NULL CONSTRAINT [DF_EmployeeAttendances_LateMinutes] DEFAULT 0;
IF COL_LENGTH(N'EmployeeAttendances', N'EarlyLeaveMinutes') IS NULL ALTER TABLE [EmployeeAttendances] ADD [EarlyLeaveMinutes] int NOT NULL CONSTRAINT [DF_EmployeeAttendances_EarlyLeaveMinutes] DEFAULT 0;
IF COL_LENGTH(N'EmployeeAttendances', N'WorkedHours') IS NULL ALTER TABLE [EmployeeAttendances] ADD [WorkedHours] decimal(5,2) NOT NULL CONSTRAINT [DF_EmployeeAttendances_WorkedHours] DEFAULT 0;
IF COL_LENGTH(N'EmployeeAttendances', N'OvertimeHours') IS NULL ALTER TABLE [EmployeeAttendances] ADD [OvertimeHours] decimal(5,2) NOT NULL CONSTRAINT [DF_EmployeeAttendances_OvertimeHours] DEFAULT 0;
IF COL_LENGTH(N'EmployeeAttendances', N'EnteredBy') IS NULL ALTER TABLE [EmployeeAttendances] ADD [EnteredBy] nvarchar(100) NULL;
IF OBJECT_ID(N'[EmployeeLoans]', N'U') IS NULL
BEGIN
 CREATE TABLE [EmployeeLoans] ([Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_EmployeeLoans] PRIMARY KEY, [BranchId] int NOT NULL, [EmployeeId] int NOT NULL, [Amount] decimal(18,2) NOT NULL, [RemainingBalance] decimal(18,2) NOT NULL, [MonthlyInstallment] decimal(18,2) NOT NULL, [LoanDate] datetime2 NOT NULL, [PaymentMethod] int NOT NULL, [Reason] nvarchar(500) NULL, [Status] nvarchar(20) NOT NULL, [CreatedBy] nvarchar(100) NULL, [InsertDate] datetime2 NULL, [LastUpdate] datetime2 NULL, [IsDeleted] bit NOT NULL CONSTRAINT [DF_EmployeeLoans_IsDeleted] DEFAULT 0, [InsertUserCode] nvarchar(max) NULL, [UpdateUserCode] nvarchar(max) NULL, [DeleteUserCode] nvarchar(max) NULL, [DeleteDate] datetime2 NULL);
 CREATE INDEX [IX_EmployeeLoans_BranchId_EmployeeId_Status] ON [EmployeeLoans] ([BranchId],[EmployeeId],[Status]);
END;
IF OBJECT_ID(N'[EmployeeLoanInstallments]', N'U') IS NULL
BEGIN
 CREATE TABLE [EmployeeLoanInstallments] ([Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_EmployeeLoanInstallments] PRIMARY KEY, [BranchId] int NOT NULL, [EmployeeLoanId] int NOT NULL, [Amount] decimal(18,2) NOT NULL, [InstallmentDate] datetime2 NOT NULL, [PaymentMethod] int NOT NULL, [Type] nvarchar(30) NOT NULL, [Notes] nvarchar(500) NULL, [InsertDate] datetime2 NULL, [LastUpdate] datetime2 NULL, [IsDeleted] bit NOT NULL CONSTRAINT [DF_EmployeeLoanInstallments_IsDeleted] DEFAULT 0, [InsertUserCode] nvarchar(max) NULL, [UpdateUserCode] nvarchar(max) NULL, [DeleteUserCode] nvarchar(max) NULL, [DeleteDate] datetime2 NULL);
 CREATE INDEX [IX_EmployeeLoanInstallments_BranchId_EmployeeLoanId_InstallmentDate] ON [EmployeeLoanInstallments] ([BranchId],[EmployeeLoanId],[InstallmentDate]);
 ALTER TABLE [EmployeeLoanInstallments] ADD CONSTRAINT [FK_EmployeeLoanInstallments_EmployeeLoans_EmployeeLoanId] FOREIGN KEY ([EmployeeLoanId]) REFERENCES [EmployeeLoans] ([Id]);
END;");

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(@"
IF OBJECT_ID(N'[EmployeeLoanInstallments]', N'U') IS NOT NULL DROP TABLE [EmployeeLoanInstallments];
IF OBJECT_ID(N'[EmployeeLoans]', N'U') IS NOT NULL DROP TABLE [EmployeeLoans];
IF COL_LENGTH(N'Payrolls', N'PaidAmount') IS NOT NULL ALTER TABLE [Payrolls] DROP COLUMN [PaidAmount];
IF COL_LENGTH(N'EmployeeAttendances', N'LateMinutes') IS NOT NULL ALTER TABLE [EmployeeAttendances] DROP COLUMN [LateMinutes];
IF COL_LENGTH(N'EmployeeAttendances', N'EarlyLeaveMinutes') IS NOT NULL ALTER TABLE [EmployeeAttendances] DROP COLUMN [EarlyLeaveMinutes];
IF COL_LENGTH(N'EmployeeAttendances', N'WorkedHours') IS NOT NULL ALTER TABLE [EmployeeAttendances] DROP COLUMN [WorkedHours];
IF COL_LENGTH(N'EmployeeAttendances', N'OvertimeHours') IS NOT NULL ALTER TABLE [EmployeeAttendances] DROP COLUMN [OvertimeHours];
IF COL_LENGTH(N'EmployeeAttendances', N'EnteredBy') IS NOT NULL ALTER TABLE [EmployeeAttendances] DROP COLUMN [EnteredBy];");
}


