using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class StockMovement : TenantBaseTable
{
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public int? BatchId { get; set; }
    public ProductBatch? Batch { get; set; }

    public int? DocumentId { get; set; }
    public string? DocumentType { get; set; }

    public StockMovementType MovementType { get; set; } = StockMovementType.ManualAdjustment;
    public decimal Quantity { get; set; }
    public decimal QuantityBefore { get; set; }
    public decimal QuantityAfter { get; set; }

    public decimal? UnitPrice { get; set; } // Selling price at the time of movement
    public decimal? CostPrice { get; set; } // Purchase cost at the time of movement

    public string? Reference { get; set; } // e.g. "أمر صيانة #102", "فاتورة شراء #44", "تسوية جردية"
    public string? Notes { get; set; }
    public DateTime MovementDate { get; set; } = DateTime.UtcNow;

    public long? UserId { get; set; }
    public string? UserName { get; set; }
}
