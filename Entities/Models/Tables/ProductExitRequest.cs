using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class ProductExitRequest : TenantBaseTable
{
    public ICollection<ProductExitRequestItem> Items { get; set; } = new List<ProductExitRequestItem>();
    public RequestStatus Status { get; set; } = RequestStatus.Pending;

    public long? RecipientMilitaryNumber { get; set; }
    public MilitaryRank? RecipientRank { get; set; }
    public string? RecipientPosition { get; set; }
    public string? IssuerPosition { get; set; }
    public string RecipientName { get; set; } = string.Empty;
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public string? Purpose { get; set; }

    public long RequestedByUserId { get; set; }
    public User? RequestedByUser { get; set; }

    public long? SupervisorId { get; set; }
    public User? Supervisor { get; set; }

    public long? ManagerId { get; set; }
    public User? Manager { get; set; }

    public string? RejectionReason { get; set; }

    public int CurrentStep { get; set; } = 1;
    public bool IsRequesterConfirmed { get; set; } = false;
    public DateTime? RequesterConfirmedDate { get; set; }
    public string? ApprovalTrail { get; set; }
}
