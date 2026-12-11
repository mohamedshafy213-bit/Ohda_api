using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class EmployeeLeaveRequest : TenantBaseTable
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public bool IsPaid { get; set; }
    public string? Reason { get; set; }
    public string Status { get; set; } = "Pending";
    public string? DecidedBy { get; set; }
    public DateTime? DecisionDate { get; set; }
}
