namespace Contracts.DTOs.Inventory;

public class SalePostingItemRequest
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; } // Quantity in base units (or multiplier will convert it)
    public int? PackageId { get; set; }
    public decimal PackageMultiplier { get; set; } = 1;
    public string? UnitName { get; set; }
    public List<string>? SerialNumbers { get; set; }
}

public class AllocatedBatchItem
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int BatchId { get; set; }
    public string BatchCode { get; set; } = string.Empty;
    public string? ShelfLocation { get; set; }
    public decimal QuantityAllocated { get; set; }
    public decimal CostPerBaseUnit { get; set; }
    public decimal TotalCost => QuantityAllocated * CostPerBaseUnit;
}

public class SalePostingResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public decimal TotalCostOfGoodsSold { get; set; }
    public List<AllocatedBatchItem> Allocations { get; set; } = new();
}
