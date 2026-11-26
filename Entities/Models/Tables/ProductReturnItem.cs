using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class ProductReturnItem : TenantBaseTable
{
    public int ProductReturnId { get; set; }
    public ProductReturn? ProductReturn { get; set; }

    public ReturnLineType LineType { get; set; } = ReturnLineType.Product;
    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    public int? JobCardProductId { get; set; }
    public int? JobCardServiceId { get; set; }
    public int? PosInvoiceItemId { get; set; }
    public int? BatchId { get; set; }

    public string Description { get; set; } = string.Empty;
    public bool RestockToInventory { get; set; } = true;
    public string? SerialNumbersJson { get; set; }
    public string? Reason { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public string? Notes { get; set; }
}
