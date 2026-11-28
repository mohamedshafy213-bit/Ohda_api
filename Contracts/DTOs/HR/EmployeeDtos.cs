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
    public string? Notes { get; set; }
}

public class AttendanceBatchDto
{
    public DateTime Date { get; set; } = DateTime.UtcNow.Date;
    public List<AttendanceItemDto> Records { get; set; } = new();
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
