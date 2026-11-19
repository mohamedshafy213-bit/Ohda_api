using Contracts.BaseDtos;
using Entities.Models.Enums;

namespace Contracts.DTOs.Product;

public class ProductDto : BaseDto
{
    public string Name { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public decimal? UnitPrice { get; set; }
    public InventoryType InventoryType { get; set; }
    public decimal? PurchasePrice { get; set; }
    public decimal? AssetValue { get; set; }
    public int Amount { get; set; }
    public int Quantity { get; set; }

    // Workshop fields
    public string Unit { get; set; } = "قطعة";
    public decimal CurrentQuantity { get; set; } = 0;
    public decimal MinQuantity { get; set; } = 5;
    public decimal CostPrice => PurchasePrice ?? 0;
    public decimal SellingPrice => UnitPrice ?? 0;
    public bool IsLowStock => CurrentQuantity <= MinQuantity;
}

public class ProductCreateDto : BaseCreateDto
{
    public string Name { get; set; } = string.Empty;
    public string? SKU { get; set; }
    public string? Barcode { get; set; }
    public int CategoryId { get; set; }
    public int? SupplierId { get; set; }
    public decimal? UnitPrice { get; set; }
    public InventoryType InventoryType { get; set; } = InventoryType.Purchased;
    public decimal? PurchasePrice { get; set; }
    public decimal? AssetValue { get; set; }
    public int Amount { get; set; }
    public int Quantity { get; set; }
    public List<string>? SerialNumbers { get; set; }
    public bool HasCustomSerials { get; set; } = false;

    // Workshop fields
    public string Unit { get; set; } = "قطعة";
    public decimal? CostPrice { get; set; }
    public decimal? SellingPrice { get; set; }
    public decimal? InitialQuantity { get; set; }
    public decimal MinQuantity { get; set; } = 5;
}

public class ProductUpdateDto : BaseUpdateDto
{
    public string Name { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public int? SupplierId { get; set; }
    public decimal? UnitPrice { get; set; }
    public InventoryType InventoryType { get; set; }
    public decimal? PurchasePrice { get; set; }
    public decimal? AssetValue { get; set; }
    public int Amount { get; set; }
    public int Quantity { get; set; }
    public List<string>? SerialNumbers { get; set; }

    // Workshop fields
    public string Unit { get; set; } = "قطعة";
    public decimal? CostPrice { get; set; }
    public decimal? SellingPrice { get; set; }
    public decimal CurrentQuantity { get; set; }
    public decimal MinQuantity { get; set; } = 5;
}

public class ProductQuickUpdateDto
{
    public int Id { get; set; }
    public decimal? SellingPrice { get; set; }
    public decimal? CostPrice { get; set; }
    public decimal? CurrentQuantity { get; set; }
    public decimal? MinQuantity { get; set; }
}

public class StockMovementDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string? ProductName { get; set; }
    public string? ProductSKU { get; set; }
    public StockMovementType MovementType { get; set; }
    public string MovementTypeName => MovementType switch
    {
        StockMovementType.PurchaseIn => "شراء وتوريد",
        StockMovementType.JobUsed => "استهلاك صيانة",
        StockMovementType.ManualAdjustment => "تعديل جرد يدوي",
        StockMovementType.Return => "مرتجع",
        _ => MovementType.ToString()
    };
    public decimal Quantity { get; set; }
    public decimal QuantityBefore { get; set; }
    public decimal QuantityAfter { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? CostPrice { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public DateTime MovementDate { get; set; }
    public long? UserId { get; set; }
    public string? UserName { get; set; }
}

public class StockMovementCreateDto
{
    public int ProductId { get; set; }
    public StockMovementType MovementType { get; set; } = StockMovementType.ManualAdjustment;
    public decimal Quantity { get; set; } // Positive for in, negative or positive handled
    public decimal? CostPrice { get; set; }
    public decimal? SellingPrice { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}
