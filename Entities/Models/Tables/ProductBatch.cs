using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

[Table("product_batches")]
public class ProductBatch : TenantBaseTable
{
    public int ProductId { get; set; }
    public virtual Product? Product { get; set; }

    public virtual PurchaseItem? PurchaseItem { get; set; }

    public string BatchCode { get; set; } = string.Empty;
    public DateTime ReceivedDate { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiryDate { get; set; }

    public decimal CostPerBaseUnit { get; set; }
    public decimal QuantityReceived { get; set; }
    public decimal QuantityRemaining { get; set; }

    public string? ShelfLocation { get; set; }
    public string? Notes { get; set; }
}
