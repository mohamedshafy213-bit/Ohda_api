using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class FinancialTransaction : TenantBaseTable
{
    public int AccountId { get; set; }
    public FinancialAccount? Account { get; set; }

    public FinancialTransactionType TransactionType { get; set; }
    public decimal Amount { get; set; }
    public decimal BalanceBefore { get; set; }
    public decimal BalanceAfter { get; set; }
    public DateTime TransactionDate { get; set; } = DateTime.UtcNow;

    public string Reference { get; set; } = string.Empty;
    public int? JobCardId { get; set; }
    public JobCard? JobCard { get; set; }

    public int? ExpenseId { get; set; }
    public Expense? Expense { get; set; }

    public int? PurchaseId { get; set; }
    public Purchase? Purchase { get; set; }

    public int? ProductReturnId { get; set; }
    public ProductReturn? ProductReturn { get; set; }

    public string? Notes { get; set; }
    public long? UserId { get; set; }
    public string? UserName { get; set; }
}
