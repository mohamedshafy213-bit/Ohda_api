using Contracts.BaseDtos;

namespace Contracts.DTOs.Inventory;

public class InventoryDto : BaseDto
{
    public int ProductId { get; set; }
    public string? ProductName { get; set; }
    public string? ProductSKU { get; set; }
    public string? ProductBarcode { get; set; }
    public decimal Quantity { get; set; }
    public decimal MinStock { get; set; }
    public decimal MaxStock { get; set; }
}

public class InventoryCreateDto : BaseCreateDto
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal MinStock { get; set; }
    public decimal MaxStock { get; set; }
}

public class InventoryUpdateDto : BaseUpdateDto
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal MinStock { get; set; }
    public decimal MaxStock { get; set; }
}

public class AdjustStockDto
{
    public int ProductId { get; set; }
    public decimal NewQuantity { get; set; }
    public string? Reason { get; set; }
}
