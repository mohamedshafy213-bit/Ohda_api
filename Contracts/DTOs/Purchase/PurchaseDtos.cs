using Contracts.BaseDtos;
using Entities.Models.Enums;
using Contracts.DTOs.Finance;

namespace Contracts.DTOs.Purchase;

public class PurchaseDto : BaseDto
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public string? SupplierInvoiceNumber { get; set; }
    public DateTime PurchaseDate { get; set; }
    public DateTime? ReceivedDate { get; set; }
    public DateTime? DueDate { get; set; }
    public bool IsDraft { get; set; }
    public DateTime? PostedDate { get; set; }

    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;

    public decimal SubTotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal Tax { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingBalance { get; set; }

    public PurchasePaymentType PaymentType { get; set; }
    public int? FinancialAccountId { get; set; }
    public string? FinancialAccountName { get; set; }

    public string? InvoiceImageUrl { get; set; }
    public string? Notes { get; set; }
    public string? CreatedByUserName { get; set; }
    public string? DraftPayloadJson { get; set; }

    public int ItemsCount { get; set; }
    public List<PurchaseItemDto> Items { get; set; } = new();
}

public class PurchaseItemDto : BaseDto
{
    public int PurchaseId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSku { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;

    public decimal Quantity { get; set; }
    public decimal BaseQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal CostPerBaseUnit { get; set; }
    public string? PurchaseUnit { get; set; }
    public decimal TotalCost { get; set; }
    public int? BatchId { get; set; }
    public string? BatchCode { get; set; }
    public string? Notes { get; set; }
}

public class PurchaseCreateDto
{
    public string? InvoiceNumber { get; set; }
    public string? SupplierInvoiceNumber { get; set; }
    public DateTime PurchaseDate { get; set; } = DateTime.UtcNow;
    public DateTime? ReceivedDate { get; set; }
    public DateTime? DueDate { get; set; }
    public bool IsDraft { get; set; } = false;

    public int SupplierId { get; set; }

    public decimal DiscountAmount { get; set; } = 0;
    public decimal PaidAmount { get; set; }
    public PurchasePaymentType PaymentType { get; set; } = PurchasePaymentType.PaidNow;
    public int? FinancialAccountId { get; set; }
    public List<PaymentSplitDto>? Splits { get; set; }

    public string? InvoiceImageUrl { get; set; }
    public string? Notes { get; set; }

    public List<PurchaseItemCreateDto> Items { get; set; } = new();
}

public class PurchaseItemCreateDto
{
    public int? ProductId { get; set; }

    // Inline new product creation
    public string? NewProductName { get; set; }
    public int? NewProductCategoryId { get; set; }
    public string? NewProductBaseUnit { get; set; }
    public string? NewProductBarcode { get; set; }
    public bool NewProductTrackSerials { get; set; } = false;
    public bool NewProductHasExpiry { get; set; } = false;

    // Packaging / Units
    public int? ProductPackageId { get; set; }
    public string? PurchaseUnitName { get; set; }
    public decimal PackageMultiplier { get; set; } = 1;

    // Quantity & Pricing
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal? NewSellingPrice { get; set; }
    public bool UpdateSellingPrice { get; set; } = false;

    // Batches, Locations & Serials
    public DateTime? ExpiryDate { get; set; }
    public string? ShelfLocation { get; set; }
    public string? Notes { get; set; }
    public List<string> SerialNumbers { get; set; } = new();
    public bool CompleteSerialsLater { get; set; } = false;
}
