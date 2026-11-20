using Contracts.BaseDtos;
using Entities.Models.Enums;

namespace Contracts.DTOs.Purchase;

public class PurchaseDto : BaseDto
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime PurchaseDate { get; set; }

    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;

    public decimal SubTotal { get; set; }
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
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public string? Notes { get; set; }
}

public class PurchaseCreateDto
{
    public string? InvoiceNumber { get; set; }
    public DateTime PurchaseDate { get; set; } = DateTime.UtcNow;

    public int SupplierId { get; set; }

    public decimal PaidAmount { get; set; }
    public PurchasePaymentType PaymentType { get; set; } = PurchasePaymentType.PaidNow;
    public int? FinancialAccountId { get; set; }

    public string? InvoiceImageUrl { get; set; }
    public string? Notes { get; set; }

    public List<PurchaseItemCreateDto> Items { get; set; } = new();
}

public class PurchaseItemCreateDto
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public string? Notes { get; set; }
}
