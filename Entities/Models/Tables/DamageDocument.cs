using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

[Table("damage_documents")]
public class DamageDocument : TenantBaseTable
{
    public string DocumentNumber { get; set; } = string.Empty;
    public DateTime DamageDate { get; set; } = DateTime.UtcNow;

    public int ProductId { get; set; }
    public virtual Product? Product { get; set; }

    public int BatchId { get; set; }
    public virtual ProductBatch? Batch { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCostValue { get; set; }

    public DamageReason Reason { get; set; } = DamageReason.BrokenInStorage;
    public string? Notes { get; set; }
    public string? AttachmentUrl { get; set; }
    public string? SerialNumbersJson { get; set; }

    public DamageDocumentStatus Status { get; set; } = DamageDocumentStatus.Posted;
    public bool RequiresApproval { get; set; } = false;
    public bool IsApproved { get; set; } = true;
    public string? ApprovedByUserName { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public bool IsAutoWriteOff { get; set; } = false;
    public string? CreatedByUserName { get; set; }
    public string? CancelledByUserName { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }
}
