using Entities.Models.Enums;
using Contracts.DTOs.Finance;

namespace Contracts.DTOs.HR;

public class EmployeeDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string JobTitle { get; set; } = string.Empty;
    public DateTime HireDate { get; set; }
    public decimal BaseSalary { get; set; }
    public decimal CommissionRate { get; set; }
    public int AnnualPaidLeaveDays { get; set; } = 21;
    public bool IsActive { get; set; }
    public string? NationalId { get; set; }
    public string? Notes { get; set; }
    public int? BranchId { get; set; }
    public DateTime InsertDate { get; set; }

    public SalaryType SalaryType { get; set; } = SalaryType.Monthly;
    public string SalaryTypeName => SalaryType == SalaryType.Daily ? "يومي" : "شهري";

    public long? UserId { get; set; }
    public string? UserName { get; set; }
    public string? UserPersonName { get; set; }
}

public class EmployeeCreateDto
{
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string JobTitle { get; set; } = "فني صيانة";
    public DateTime? HireDate { get; set; }
    public decimal BaseSalary { get; set; } = 0;
    public decimal CommissionRate { get; set; } = 0;
    public int AnnualPaidLeaveDays { get; set; } = 21;
    public bool IsActive { get; set; } = true;
    public string? NationalId { get; set; }
    public string? Notes { get; set; }
    public int? BranchId { get; set; }

    public SalaryType SalaryType { get; set; } = SalaryType.Monthly;
    public long? UserId { get; set; }
}

public class EmployeeUpdateDto
{
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string JobTitle { get; set; } = string.Empty;
    public DateTime? HireDate { get; set; }
    public decimal BaseSalary { get; set; }
    public decimal CommissionRate { get; set; }
    public int AnnualPaidLeaveDays { get; set; } = 21;
    public bool IsActive { get; set; }
    public string? NationalId { get; set; }
    public string? Notes { get; set; }

    public SalaryType SalaryType { get; set; } = SalaryType.Monthly;
    public long? UserId { get; set; }
}

public class AttendanceRecordDto
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public string JobTitle { get; set; } = string.Empty;
    public DateTime AttendanceDate { get; set; }
    public AttendanceStatus Status { get; set; }
    public string StatusName => Status switch
    {
        AttendanceStatus.Present => "حاضر",
        AttendanceStatus.Absent => "غائب",
        AttendanceStatus.Late => "متأخر",
        AttendanceStatus.OnLeave => "إجازة",
        _ => "غير محدد"
    };
    public string? CheckInTime { get; set; }
    public string? CheckOutTime { get; set; }
    public int LateMinutes { get; set; }
    public int EarlyLeaveMinutes { get; set; }
    public decimal WorkedHours { get; set; }
    public decimal OvertimeHours { get; set; }
    public string? EnteredBy { get; set; }
    public string? Notes { get; set; }
}

public class AttendanceBatchDto
{
    public DateTime Date { get; set; } = DateTime.UtcNow.Date;
    public List<AttendanceItemDto> Records { get; set; } = new();
}

public class AttendanceScanDto
{
    public string Type { get; set; } = "";
    public int Version { get; set; }
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public string Action { get; set; } = "";
}

public class AttendanceItemDto
{
    public int EmployeeId { get; set; }
    public AttendanceStatus Status { get; set; } = AttendanceStatus.Present;
    public string? CheckInTime { get; set; }
    public string? CheckOutTime { get; set; }
    public string? Notes { get; set; }
}

public class PayrollDto
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public string JobTitle { get; set; } = string.Empty;
    public int Month { get; set; }
    public int Year { get; set; }
    public SalaryType SalaryType { get; set; } = SalaryType.Monthly;
    public string SalaryTypeName => SalaryType == SalaryType.Daily ? "يومي" : "شهري";
    public int DaysWorked { get; set; } = 0;
    public decimal DailyRate { get; set; } = 0;
    public decimal BaseSalary { get; set; }
    public decimal BonusAmount { get; set; }
    public decimal CommissionAmount { get; set; }
    public decimal DeductionsAmount { get; set; }
    public decimal AdvancesAmount { get; set; }
    public decimal NetSalary { get; set; }
    public decimal PaidAmount { get; set; }
    public bool IsPaid { get; set; }
    public DateTime? PaymentDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public string PaymentMethodName => PaymentMethod switch
    {
        PaymentMethod.Cash => "كاش",
        PaymentMethod.Card => "بطاقة بنكية",
        PaymentMethod.InstaPay => "إنستاباي",
        PaymentMethod.BankTransfer => "تحويل بنكي",
        _ => "أخرى"
    };
    public int? ExpenseId { get; set; }
    public string? Notes { get; set; }
}

public class PayrollGenerateDto
{
    public int Month { get; set; }
    public int Year { get; set; }
}

public class PayrollPayDto
{
    public int PayrollId { get; set; }
    public decimal? Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public List<PaymentSplitDto>? Splits { get; set; }
    public DateTime? PaymentDate { get; set; }
    public string? Notes { get; set; }
}

public class EmployeeQuickPayDto
{
    public int EmployeeId { get; set; }
    public int Month { get; set; }
    public int Year { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public List<PaymentSplitDto>? Splits { get; set; }
    public DateTime? PaymentDate { get; set; }
    public string? Notes { get; set; }
}

public class EmployeeLoanCreateDto
{
    public decimal Amount { get; set; }
    public decimal MonthlyInstallment { get; set; }
    public DateTime? LoanDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public string? Reason { get; set; }
}

public class EmployeeLoanRepaymentDto
{
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public DateTime? PaymentDate { get; set; }
    public string? Notes { get; set; }
}

public class EmployeeLoanDto
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal RemainingBalance { get; set; }
    public decimal MonthlyInstallment { get; set; }
    public DateTime LoanDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public string? Reason { get; set; }
    public string Status { get; set; } = string.Empty;
    public List<EmployeeLoanInstallmentDto> Installments { get; set; } = new();
}

public class EmployeeLoanInstallmentDto
{
    public decimal Amount { get; set; }
    public DateTime InstallmentDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public string Type { get; set; } = string.Empty;
    public string? Notes { get; set; }
}

public class EmployeeLeaveRequestDto
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public bool IsPaid { get; set; }
    public string? Reason { get; set; }
    public string Status { get; set; } = "Pending";
    public string? DecidedBy { get; set; }
    public DateTime? DecisionDate { get; set; }
}

public class EmployeeLeaveRequestCreateDto
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public bool IsPaid { get; set; } = true;
    public string? Reason { get; set; }
}

public class EmployeeLeaveDecisionDto
{
    public bool Approve { get; set; }
}

public class EmployeeLeaveReturnDto
{
    public DateTime ReturnDate { get; set; }
}

public class EmployeeJobCardsHistoryDto
{
    public int EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public string JobTitle { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public decimal BaseSalary { get; set; }
    public int? SelectedMonth { get; set; }
    public int? SelectedYear { get; set; }
    public int TotalJobsCount { get; set; }
    public decimal TotalLaborRevenue { get; set; }
    public decimal TotalCommissionEarned { get; set; }
    public int LateDays { get; set; }
    public int LateMinutes { get; set; }
    public int AbsenceDays { get; set; }
    public decimal TotalPaidSalary { get; set; }
    public decimal TotalLoanAmount { get; set; }
    public decimal TotalLoanRepaid { get; set; }
    public decimal OutstandingLoanBalance { get; set; }
    public List<EmployeeLoanDto> Loans { get; set; } = new();
    public List<EmployeeJobCardDetailDto> JobCards { get; set; } = new();
}

public class EmployeeJobCardDetailDto
{
    public int JobCardId { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public DateTime JobDate { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public string? CarPlate { get; set; }
    public string? CarModel { get; set; }
    public decimal TotalLaborAmount { get; set; }
    public decimal TotalCommissionAmount { get; set; }
    public string StatusName { get; set; } = string.Empty;
    public List<EmployeeJobCardServiceDto> Services { get; set; } = new();
}

public class EmployeeJobCardServiceDto
{
    public int ServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public decimal CommissionRate { get; set; }
    public decimal CommissionAmount { get; set; }
}
