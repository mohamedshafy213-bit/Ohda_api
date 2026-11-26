using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class FinancialAccount : TenantBaseTable
{
    public string Name { get; set; } = string.Empty;
    public FinancialAccountType AccountType { get; set; } = FinancialAccountType.CashBox;
    public string? AccountNumber { get; set; }
    public decimal CurrentBalance { get; set; } = 0;
    public decimal OpeningBalance { get; set; } = 0;
    public bool IsOpeningBalanceLocked { get; set; } = false;
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    public ICollection<FinancialTransaction> Transactions { get; set; } = new List<FinancialTransaction>();
}
