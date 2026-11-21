using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class EstimateProduct : TenantBaseTable
{
    public int EstimateId { get; set; }
    public Estimate? Estimate { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public string ProductName { get; set; } = string.Empty;
    public string ProductSKU { get; set; } = string.Empty;
    public string Unit { get; set; } = "قطعة";
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public string? Notes { get; set; }
}
