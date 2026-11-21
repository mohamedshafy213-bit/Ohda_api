using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class FollowUpTask : TenantBaseTable
{
    public int ClientId { get; set; }
    public Client? Client { get; set; }

    public string Title { get; set; } = string.Empty;
    public DateTime DueDate { get; set; } = DateTime.UtcNow;

    public long? AssignedUserId { get; set; }
    public User? AssignedUser { get; set; }

    public FollowUpStatus Status { get; set; } = FollowUpStatus.Open;

    public string? Notes { get; set; }
    public DateTime? CompletedAt { get; set; }
}
