using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class Inventory : TenantBaseTable
{
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public decimal Quantity { get; set; }
    public decimal MinStock { get; set; }
    public decimal MaxStock { get; set; }

    public int? BinId { get; set; }
    public WarehouseBin? Bin { get; set; }
}
