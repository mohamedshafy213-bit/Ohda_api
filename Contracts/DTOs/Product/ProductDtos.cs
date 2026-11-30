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
    public decimal Quantity { get; set; }

    // Workshop fields
    public string Unit { get; set; } = "قطعة";
    public decimal CurrentQuantity { get; set; } = 0;
    public decimal MinQuantity { get; set; } = 5;
    public decimal CostPrice => PurchasePrice ?? 0;
    public decimal SellingPrice => UnitPrice ?? 0;
    public bool IsLowStock => CurrentQuantity <= MinQuantity;

    public bool IsMeasurable { get; set; } = false;
    public bool TrackSerialNumbers { get; set; } = false;
    public bool HasExpiryDate { get; set; } = false;
    public int? ExpiryAlertDays { get; set; }
    public int MissingSerialsCount { get; set; } = 0;
    public string? DefaultShelfLocation { get; set; }
    public List<ProductPackageDto> Packages { get; set; } = new();
    public List<ProductBatchDto> Batches { get; set; } = new();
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
    public decimal Quantity { get; set; }
    public List<string>? SerialNumbers { get; set; }
    public bool HasCustomSerials { get; set; } = false;

    // Workshop fields
    public string Unit { get; set; } = "قطعة";
    public decimal? CostPrice { get; set; }
    public decimal? SellingPrice { get; set; }
    public decimal? InitialQuantity { get; set; }
    public decimal MinQuantity { get; set; } = 5;

    public bool IsMeasurable { get; set; } = false;
    public bool TrackSerialNumbers { get; set; } = false;
    public bool HasExpiryDate { get; set; } = false;
    public int? ExpiryAlertDays { get; set; }
    public int MissingSerialsCount { get; set; } = 0;
    public string? DefaultShelfLocation { get; set; }
    public List<ProductPackageCreateDto>? Packages { get; set; }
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
    public decimal Quantity { get; set; }
    public List<string>? SerialNumbers { get; set; }

    // Workshop fields
    public string Unit { get; set; } = "قطعة";
    public decimal? CostPrice { get; set; }
    public decimal? SellingPrice { get; set; }
    public decimal CurrentQuantity { get; set; }
    public decimal MinQuantity { get; set; } = 5;

    public bool IsMeasurable { get; set; } = false;
    public bool TrackSerialNumbers { get; set; } = false;
    public bool HasExpiryDate { get; set; } = false;
    public int? ExpiryAlertDays { get; set; }
    public int MissingSerialsCount { get; set; } = 0;
    public string? DefaultShelfLocation { get; set; }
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
        StockMovementType.SaleOut => "صرف مبيعات",
        StockMovementType.SupplierReturnOut => "مرتجع لمورد",
        StockMovementType.CustomerReturnIn => "مرتجع من عميل",
        StockMovementType.DamageOut => "تالف / هالك",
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
    public StockMovementType MovementType { get; set; } = StockMovementType.PurchaseIn;
    public decimal Quantity { get; set; }
    public decimal? CostPrice { get; set; }
    public decimal? SellingPrice { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}

public class ProductBatchDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string? ProductName { get; set; }
    public string? ProductSKU { get; set; }
    public string BatchCode { get; set; } = string.Empty;
    public DateTime ReceivedDate { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public decimal CostPerBaseUnit { get; set; }
    public decimal QuantityReceived { get; set; }
    public decimal QuantityRemaining { get; set; }
    public string? ShelfLocation { get; set; }
    public string? Notes { get; set; }
}

public class ProductPackageDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Multiplier { get; set; }
    public string? Barcode { get; set; }
    public decimal? SalePrice { get; set; }
}

public class ProductPackageCreateDto
{
    public int ProductId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Multiplier { get; set; } = 1;
    public string? Barcode { get; set; }
    public decimal? SalePrice { get; set; }
}

public class InventoryDiagnosticDto
{
    public bool HasMismatches { get; set; }
    public int TotalCheckedProducts { get; set; }
    public int MismatchesCount { get; set; }
    public List<ProductDiagnosticItemDto> Discrepancies { get; set; } = new();
}

public class ProductDiagnosticItemDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public decimal ProductCurrentQuantity { get; set; }
    public decimal SumBatchesRemaining { get; set; }
    public decimal Difference { get; set; }
    public string Status { get; set; } = string.Empty;
}
