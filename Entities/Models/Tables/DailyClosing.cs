using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class DailyClosing : TenantBaseTable
{
    public DateTime ClosingDate { get; set; } = DateTime.UtcNow.Date;
    public int AccountId { get; set; }
    public FinancialAccount? Account { get; set; }

    public CashDrawerStatus Status { get; set; } = CashDrawerStatus.Open;
    public DateTime OpenedAt { get; set; } = DateTime.UtcNow;
    public long? OpenedByUserId { get; set; }
    public string? OpenedByUserName { get; set; }

    public decimal OpeningBalance { get; set; } = 0;
    public decimal TotalCashIn { get; set; } = 0;
    public decimal TotalCashOut { get; set; } = 0;
    public decimal ExpectedCash { get; set; } = 0;
    public decimal ActualCash { get; set; } = 0;
    public decimal Difference { get; set; } = 0;

    // Multi-Channel Breakdown (Cash, Visa, InstaPay)
    public decimal OpeningCash { get; set; } = 0;
    public decimal OpeningVisa { get; set; } = 0;
    public decimal OpeningInstaPay { get; set; } = 0;

    public decimal TotalVisaIn { get; set; } = 0;
    public decimal TotalVisaOut { get; set; } = 0;
    public decimal ExpectedVisa { get; set; } = 0;
    public decimal ActualVisa { get; set; } = 0;
    public decimal DifferenceVisa { get; set; } = 0;

    public decimal TotalInstaPayIn { get; set; } = 0;
    public decimal TotalInstaPayOut { get; set; } = 0;
    public decimal ExpectedInstaPay { get; set; } = 0;
    public decimal ActualInstaPay { get; set; } = 0;
    public decimal DifferenceInstaPay { get; set; } = 0;

    public decimal TotalDayIncome { get; set; } = 0;
    public decimal TotalDayOutflow { get; set; } = 0;
    public decimal TotalDayNet { get; set; } = 0;

    public string? ReportJson { get; set; }

    public DateTime? ClosedAt { get; set; }
    public string? Notes { get; set; }
    public string? ClosingNotes { get; set; }
    public long? ClosedByUserId { get; set; }
    public string? ClosedByUserName { get; set; }
    public bool IsSettled { get; set; } = true;
    public bool IsBackdatedWorkingDay { get; set; } = false;
}
