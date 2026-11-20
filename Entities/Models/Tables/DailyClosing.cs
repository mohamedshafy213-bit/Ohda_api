using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class DailyClosing : TenantBaseTable
{
    public DateTime ClosingDate { get; set; } = DateTime.UtcNow.Date;
    public int AccountId { get; set; }
    public FinancialAccount? Account { get; set; }

    public decimal OpeningBalance { get; set; } = 0;
    public decimal TotalCashIn { get; set; } = 0;
    public decimal TotalCashOut { get; set; } = 0;
    public decimal ExpectedCash { get; set; } = 0;
    public decimal ActualCash { get; set; } = 0;
    public decimal Difference { get; set; } = 0;

    public string? Notes { get; set; }
    public long? ClosedByUserId { get; set; }
    public string? ClosedByUserName { get; set; }
    public bool IsSettled { get; set; } = true;
}
