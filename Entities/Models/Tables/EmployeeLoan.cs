using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class EmployeeLoan : TenantBaseTable
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public decimal Amount { get; set; }
    public decimal RemainingBalance { get; set; }
    public decimal MonthlyInstallment { get; set; }
    public DateTime LoanDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public string? Reason { get; set; }
    public string Status { get; set; } = "Active";
    public string? CreatedBy { get; set; }
    public ICollection<EmployeeLoanInstallment> Installments { get; set; } = new List<EmployeeLoanInstallment>();
}

public class EmployeeLoanInstallment : TenantBaseTable
{
    public int EmployeeLoanId { get; set; }
    public EmployeeLoan? Loan { get; set; }
    public decimal Amount { get; set; }
    public DateTime InstallmentDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public string Type { get; set; } = "Repayment";
    public string? Notes { get; set; }
}
