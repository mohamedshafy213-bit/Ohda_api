using Entities.Models.Enums;

namespace Contracts.DTOs.Finance;

public class FinancialAccountDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public FinancialAccountType AccountType { get; set; }
    public string AccountTypeName => AccountType switch
    {
        FinancialAccountType.CashBox => "خزينة نقدية (كاش)",
        FinancialAccountType.BankAccount => "حساب بنكي",
        FinancialAccountType.InstaPay => "محفظة إنستاباي",
        FinancialAccountType.DigitalWallet => "محفظة إلكترونية",
        _ => "أخرى"
    };
    public string? AccountNumber { get; set; }
    public decimal CurrentBalance { get; set; }
    public bool IsActive { get; set; }
    public string? Notes { get; set; }
}

public class FinancialAccountCreateDto
{
    public string Name { get; set; } = string.Empty;
    public FinancialAccountType AccountType { get; set; } = FinancialAccountType.CashBox;
    public string? AccountNumber { get; set; }
    public decimal InitialBalance { get; set; } = 0;
    public string? Notes { get; set; }
}

public class FinancialAccountUpdateDto
{
    public string Name { get; set; } = string.Empty;
    public FinancialAccountType AccountType { get; set; } = FinancialAccountType.CashBox;
    public string? AccountNumber { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

public class FinancialTransactionDto
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public FinancialTransactionType TransactionType { get; set; }
    public string TransactionTypeName => TransactionType switch
    {
        FinancialTransactionType.Income => "إيراد / تحصيل",
        FinancialTransactionType.Expense => "صرف / مصروف",
        FinancialTransactionType.Transfer => "تحويل مالي",
        FinancialTransactionType.Adjustment => "تسوية رصيد",
        _ => "أخرى"
    };
    public decimal Amount { get; set; }
    public decimal BalanceBefore { get; set; }
    public decimal BalanceAfter { get; set; }
    public DateTime TransactionDate { get; set; }
    public string Reference { get; set; } = string.Empty;
    public int? JobCardId { get; set; }
    public int? ExpenseId { get; set; }
    public string? Notes { get; set; }
    public string? UserName { get; set; }
}

public class AccountTransferDto
{
    public int FromAccountId { get; set; }
    public int ToAccountId { get; set; }
    public decimal Amount { get; set; }
    public DateTime? TransferDate { get; set; }
    public string? Notes { get; set; }
}

public class DailyClosingCalculationDto
{
    public DateTime ClosingDate { get; set; }
    public int AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public decimal OpeningBalance { get; set; }
    public decimal TotalCashIn { get; set; }
    public decimal TotalCashOut { get; set; }
    public decimal ExpectedCash { get; set; }
}

public class DailyClosingSubmitDto
{
    public DateTime ClosingDate { get; set; } = DateTime.UtcNow.Date;
    public int AccountId { get; set; }
    public decimal ActualCash { get; set; }
    public string? Notes { get; set; }
}

public class DailyClosingDto
{
    public int Id { get; set; }
    public DateTime ClosingDate { get; set; }
    public int AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public CashDrawerStatus Status { get; set; } = CashDrawerStatus.Closed;
    public DateTime? OpenedAt { get; set; }
    public string? OpenedByUserName { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal TotalCashIn { get; set; }
    public decimal TotalCashOut { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal ActualCash { get; set; }
    public decimal Difference { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? Notes { get; set; }
    public string? ClosingNotes { get; set; }
    public string? ClosedByUserName { get; set; }
    public bool IsSettled { get; set; }
    public DateTime InsertDate { get; set; }
}

public class CashDrawerSessionDto
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public CashDrawerStatus Status { get; set; }
    public string StatusName => Status == CashDrawerStatus.Open ? "مفتوح (يوم العمل جاري)" : "مغلق (تم التقفيل)";
    public DateTime OpenedAt { get; set; }
    public string? OpenedByUserName { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal TotalCashIn { get; set; }
    public decimal TotalCashOut { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal ActualCash { get; set; }
    public decimal Difference { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? ClosedByUserName { get; set; }
    public string? Notes { get; set; }
    public string? ClosingNotes { get; set; }
}

public class OpenCashDrawerDto
{
    public int? AccountId { get; set; }
    public decimal OpeningBalance { get; set; } = 0;
    public string? Notes { get; set; }
}

public class CloseCashDrawerDto
{
    public int? SessionId { get; set; }
    public decimal ActualCash { get; set; }
    public string? Notes { get; set; }
}
