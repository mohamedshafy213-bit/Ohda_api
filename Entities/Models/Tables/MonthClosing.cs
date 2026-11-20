using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class MonthClosing : TenantBaseTable
{
    public int Month { get; set; }
    public int Year { get; set; }

    public decimal TotalInvoiced { get; set; }
    public decimal TotalCollected { get; set; }
    public decimal TotalUnpaid { get; set; }

    public decimal TotalExpenses { get; set; }
    public decimal NetProfit { get; set; }

    public decimal EstimatedPartsCost { get; set; }
    public decimal EstimatedGrossProfit { get; set; }
    public decimal StockValueAtClosing { get; set; }

    public int UnpaidJobsCount { get; set; }
    public bool IsLocked { get; set; } = true;

    public DateTime ClosedAt { get; set; } = DateTime.UtcNow;
    public long? ClosedByUserId { get; set; }
    public string? ClosedByUserName { get; set; }

    public DateTime? ReopenedAt { get; set; }
    public string? ReopenedByUserName { get; set; }

    public string? Notes { get; set; }
}
