using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class PurchaseItem : TenantBaseTable
{
    public int PurchaseId { get; set; }
    public Purchase? Purchase { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public int? BatchId { get; set; }
    public ProductBatch? Batch { get; set; }

    public decimal Quantity { get; set; }
    public decimal BaseQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal CostPerBaseUnit { get; set; }
    public string? PurchaseUnit { get; set; }
    public decimal TotalCost { get; set; }
    public string? Notes { get; set; }
}
