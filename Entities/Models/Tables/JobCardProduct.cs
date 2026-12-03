using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class JobCardProduct : TenantBaseTable
{
    public int JobCardId { get; set; }
    public JobCard? JobCard { get; set; }

    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    public string ProductName { get; set; } = string.Empty;
    public string ProductSKU { get; set; } = string.Empty;
    public string Unit { get; set; } = "قطعة";
    public decimal Quantity { get; set; }
    public decimal ReturnedQuantity { get; set; } = 0;
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public decimal ReturnedAmount { get; set; } = 0;
    public string? SerialNumbersCsv { get; set; }
    public string? Notes { get; set; }
}
