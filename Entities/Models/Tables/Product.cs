using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class Product : TenantBaseTable
{
    public string Name { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;

    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public decimal? UnitPrice { get; set; }
    public InventoryType InventoryType { get; set; } = InventoryType.Purchased;
    public decimal? PurchasePrice { get; set; }
    public decimal? AssetValue { get; set; }

    // Workshop enhancements
    public string Unit { get; set; } = "قطعة";
    public decimal CurrentQuantity { get; set; } = 0;
    public decimal MinQuantity { get; set; } = 5;

    // Convenient aliases (Unmapped to prevent EF Core from querying nonexistent columns)
    [NotMapped]
    public decimal CostPrice
    {
        get => PurchasePrice ?? 0;
        set => PurchasePrice = value;
    }

    [NotMapped]
    public decimal SellingPrice
    {
        get => UnitPrice ?? 0;
        set => UnitPrice = value;
    }
}
