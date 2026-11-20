using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class ProductReturnItem : TenantBaseTable
{
    public int ProductReturnId { get; set; }
    public ProductReturn? ProductReturn { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public string? Notes { get; set; }
}
