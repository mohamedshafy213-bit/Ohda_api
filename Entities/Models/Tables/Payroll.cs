using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class Payroll : TenantBaseTable
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public int Month { get; set; }
    public int Year { get; set; }

    public SalaryType SalaryType { get; set; } = SalaryType.Monthly;
    public int DaysWorked { get; set; } = 0;
    public decimal DailyRate { get; set; } = 0;

    public decimal BaseSalary { get; set; }
    public decimal BonusAmount { get; set; } = 0;
    public decimal CommissionAmount { get; set; } = 0;
    public decimal DeductionsAmount { get; set; } = 0;
    public decimal AdvancesAmount { get; set; } = 0;
    public decimal NetSalary { get; set; }
    public decimal PaidAmount { get; set; } = 0;

    public bool IsPaid { get; set; } = false;
    public DateTime? PaymentDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    public int? ExpenseId { get; set; }
    public Expense? Expense { get; set; }

    public string? Notes { get; set; }
}
