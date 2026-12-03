using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public sealed class Period : TenantBaseTable
{
    public int Year { get; set; }
    public int Month { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public AccountingPeriodStatus Status { get; set; } = AccountingPeriodStatus.Open;
    public long? OpenedByUserId { get; set; }
    public string? OpenedByUserName { get; set; }
    public DateTime OpenedAt { get; set; }
    public long? ClosedByUserId { get; set; }
    public string? ClosedByUserName { get; set; }
    public DateTime? ClosedAt { get; set; }
}
