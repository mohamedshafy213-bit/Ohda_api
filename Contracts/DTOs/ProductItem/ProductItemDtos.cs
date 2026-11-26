using Contracts.BaseDtos;
using Entities.Models.Enums;

namespace Contracts.DTOs.ProductItem;

public class ProductItemDto : BaseDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductBarcode { get; set; } = string.Empty;
    public string ProductSKU { get; set; } = string.Empty;
    public string? CategoryName { get; set; }

    public string SerialNumber { get; set; } = string.Empty;
    public string QRCode { get; set; } = string.Empty;

    public ProductItemStatus Status { get; set; }
    public string StatusName => Status switch
    {
        ProductItemStatus.InStock => "بالمخزن (متاح)",
        ProductItemStatus.Exited => "تم البيع / الصرف",
        ProductItemStatus.Damaged => "تالف",
        ProductItemStatus.InMaintenance => "بالصيانة",
        ProductItemStatus.ReturnedToSupplier => "مرتجع لمورد",
        _ => Status.ToString()
    };

    public int? BatchId { get; set; }
    public string? BatchCode { get; set; }
    public DateTime? PurchaseDate { get; set; }
    public string? SupplierName { get; set; }
    public string? SaleInvoiceNumber { get; set; }
    public string? CustomerName { get; set; }
    public DateTime? SaleDate { get; set; }
    public DateTime? WarrantyEndDate { get; set; }

    public int? BinId { get; set; }
    public string? BinName { get; set; }
    public string? BinCode { get; set; }

    public string? RecipientName { get; set; }
    public string? HolderName => RecipientName ?? Place;
    public string? Place { get; set; }
    public DateTime? ExitDate { get; set; }
    public int? ProductExitRequestId { get; set; }
    public string? Notes { get; set; }
}

public class ProductItemCreateDto : BaseCreateDto
{
    public int ProductId { get; set; }
    public string SerialNumber { get; set; } = string.Empty;
    public string QRCode { get; set; } = string.Empty;
    public ProductItemStatus Status { get; set; } = ProductItemStatus.InStock;
    public string? RecipientName { get; set; }
    public string? Place { get; set; }
    public string? Notes { get; set; }
}

public class ProductItemUpdateDto : BaseUpdateDto
{
    public int ProductId { get; set; }
    public string SerialNumber { get; set; } = string.Empty;
    public string QRCode { get; set; } = string.Empty;
    public ProductItemStatus Status { get; set; }
    public string? RecipientName { get; set; }
    public string? Place { get; set; }
    public DateTime? ExitDate { get; set; }
    public int? ProductExitRequestId { get; set; }
    public string? Notes { get; set; }
}

public class AddProductSerialsRequest
{
    public int ProductId { get; set; }
    public List<string> SerialNumbers { get; set; } = new();
}

public class UpdateProductItemSerialRequest
{
    public string SerialNumber { get; set; } = string.Empty;
}
