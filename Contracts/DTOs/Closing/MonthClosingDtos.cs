namespace Contracts.DTOs.Closing;

public class MonthClosingSummaryDto
{
    public int Month { get; set; }
    public int Year { get; set; }
    public bool IsLocked { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? ClosedByUserName { get; set; }

    public decimal TotalInvoiced { get; set; }
    public decimal TotalCollected { get; set; }
    public decimal TotalUnpaid { get; set; }

    public decimal TotalCashIn { get; set; }
    public decimal TotalCashOut { get; set; }

    public decimal TotalPurchases { get; set; }
    public decimal TotalSupplierReturns { get; set; }
    public decimal TotalClientReturns { get; set; }
    public decimal NetSales => TotalInvoiced - TotalClientReturns;
    public decimal NetPurchases => TotalPurchases - TotalSupplierReturns;

    public decimal TotalClientReceivables { get; set; }
    public decimal TotalSupplierPayables { get; set; }

    public decimal TotalExpenses { get; set; }
    public decimal TotalDamageLoss { get; set; }
    public decimal ExpiryLoss { get; set; }
    public decimal NetProfit { get; set; }
    public decimal NetResult => TotalCollected - TotalExpenses - TotalDamageLoss - TotalPurchases;

    public decimal EstimatedPartsCost { get; set; }
    public decimal EstimatedGrossProfit { get; set; }

    public decimal StockValue { get; set; }
    public decimal PayrollTotal { get; set; }

    public List<UnpaidCustomerJobDto> UnpaidJobs { get; set; } = new();
    public List<ClosingExpenseItemDto> ExpensesBreakdown { get; set; } = new();
    public List<ClosingReturnItemDto> ReturnsBreakdown { get; set; } = new();
    public List<AccountReconciliationDto> AccountsReconciliation { get; set; } = new();
}

public class ClosingReturnItemDto
{
    public int ReturnId { get; set; }
    public string ReturnNumber { get; set; } = string.Empty;
    public int ReturnType { get; set; }
    public string ReturnTypeName => ReturnType == 1 ? "مرتجع مشتريات لمورد" : "مرتجع مبيعات لعميل";
    public DateTime ReturnDate { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public string? RelatedInvoiceNumber { get; set; }
    public decimal TotalAmount { get; set; }
    public string RefundMethodName { get; set; } = string.Empty;
    public string? Reason { get; set; }
}

public class UnpaidCustomerJobDto
{
    public int JobId { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public string? CarPlate { get; set; }
    public string? CarModel { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingBalance { get; set; }
    public string StatusName { get; set; } = string.Empty;
    public DateTime JobDate { get; set; }
    public bool IsDoneButUnpaid { get; set; }
}

public class ClosingExpenseItemDto
{
    public int ExpenseType { get; set; }
    public string TypeName { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public decimal Percentage { get; set; }
}

public class AccountReconciliationDto
{
    public int AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public string AccountTypeName { get; set; } = string.Empty;
    public decimal CurrentBalance { get; set; }
}

public class MonthCloseActionDto
{
    public int Month { get; set; }
    public int Year { get; set; }
    public string? Notes { get; set; }
}

public class MonthReopenActionDto
{
    public int Month { get; set; }
    public int Year { get; set; }
    public string? Reason { get; set; }
}

public class MonthClosingHistoryDto
{
    public int Id { get; set; }
    public int Month { get; set; }
    public int Year { get; set; }
    public decimal TotalInvoiced { get; set; }
    public decimal TotalCollected { get; set; }
    public decimal TotalUnpaid { get; set; }
    public decimal TotalExpenses { get; set; }
    public decimal NetProfit { get; set; }
    public decimal StockValueAtClosing { get; set; }
    public bool IsLocked { get; set; }
    public DateTime ClosedAt { get; set; }
    public string? ClosedByUserName { get; set; }
}
