using Contracts.BaseDtos;
using Entities.Models.Enums;

namespace Contracts.DTOs.Return;

public class ProductReturnDto : BaseDto
{
    public string ReturnNumber { get; set; } = string.Empty;
    public string DocumentToken { get; set; } = string.Empty;
    public ProductReturnType ReturnType { get; set; }
    public string ReturnTypeArabic => ReturnType == ProductReturnType.SupplierReturn ? "مرتجع لمورد" : "إشعار دائن / مرتجع عميل";
    public DateTime ReturnDate { get; set; }

    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }

    public int? ClientId { get; set; }
    public string? ClientName { get; set; }

    public int? OriginalPurchaseId { get; set; }
    public string? OriginalPurchaseInvoiceNumber { get; set; }

    public int? OriginalJobCardId { get; set; }
    public string? OriginalJobCardNumber { get; set; }

    public int? OriginalPosInvoiceId { get; set; }
    public string? OriginalPosInvoiceNumber { get; set; }

    public decimal TotalAmount { get; set; }
    public decimal TotalCostValue { get; set; }
    public decimal UnpaidBalanceApplied { get; set; }
    public decimal CashOrBalanceRefunded { get; set; }

    public RefundMethod RefundMethod { get; set; }
    public PaymentMethod PaymentChannel { get; set; }
    public string RefundMethodArabic => RefundMethod == RefundMethod.CashRefund
        ? (PaymentChannel == PaymentMethod.InstaPay ? "استرداد إنستاباي" : PaymentChannel == PaymentMethod.BankTransfer ? "تحويل بنكي" : "استرداد نقدي من الدرج")
        : "رصيد دائن للعميل / تسوية حساب";

    public int? FinancialAccountId { get; set; }
    public string? FinancialAccountName { get; set; }

    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public string? CreatedByUserName { get; set; }
    public bool RequiresManagerApproval { get; set; }
    public bool IsApproved { get; set; }
    public string? ApprovedByUserName { get; set; }

    public int ItemsCount { get; set; }
    public List<ProductReturnItemDto> Items { get; set; } = new();
}

public class ProductReturnItemDto : BaseDto
{
    public int ProductReturnId { get; set; }
    public ReturnLineType LineType { get; set; }
    public string LineTypeArabic => LineType == ReturnLineType.Service ? "خدمة / مصنعية" : "صنف / قطعة غيار";
    public int? ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSku { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    public int? JobCardProductId { get; set; }
    public int? JobCardServiceId { get; set; }
    public int? PosInvoiceItemId { get; set; }
    public int? BatchId { get; set; }

    public bool RestockToInventory { get; set; }
    public string? SerialNumbersJson { get; set; }
    public string? Reason { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public string? Notes { get; set; }
}

public class ProductReturnCreateDto
{
    public ProductReturnType ReturnType { get; set; }
    public DateTime ReturnDate { get; set; } = DateTime.UtcNow;

    public int? SupplierId { get; set; }
    public int? ClientId { get; set; }

    public int? OriginalPurchaseId { get; set; }
    public int? OriginalJobCardId { get; set; }
    public int? OriginalPosInvoiceId { get; set; }

    public RefundMethod RefundMethod { get; set; } = RefundMethod.AccountBalance;
    public PaymentMethod PaymentChannel { get; set; } = PaymentMethod.Cash;
    public int? FinancialAccountId { get; set; }

    public string? Reason { get; set; }
    public string? Notes { get; set; }

    public List<ProductReturnItemCreateDto> Items { get; set; } = new();
}

public class ProductReturnItemCreateDto
{
    public ReturnLineType LineType { get; set; } = ReturnLineType.Product;
    public int? ProductId { get; set; }
    public int? BatchId { get; set; }
    public int? JobCardProductId { get; set; }
    public int? JobCardServiceId { get; set; }
    public int? PosInvoiceItemId { get; set; }

    public string? Description { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal? ReturnAmountOverride { get; set; } // For services or price adjustments
    public bool RestockToInventory { get; set; } = true;
    public List<string>? SerialNumbers { get; set; }
    public string? Reason { get; set; }
    public string? Notes { get; set; }
}

public class ReturnableInvoiceSearchResultDto
{
    public string SourceType { get; set; } = "JobCard"; // "JobCard" | "PosInvoice"
    public int DocumentId { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public string DocumentToken { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; }
    public int? ClientId { get; set; }
    public string ClientName { get; set; } = "عميل نقدي";
    public string? ClientPhone { get; set; }
    public string? CarPlate { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingBalance { get; set; }
    public decimal AlreadyReturnedAmount { get; set; }
    public bool IsOutsideReturnWindow { get; set; }
    public int DaysSinceInvoice { get; set; }
    public List<ReturnableInvoiceLineDto> Lines { get; set; } = new();
}

public class ReturnableInvoiceLineDto
{
    public ReturnLineType LineType { get; set; }
    public int? JobCardProductId { get; set; }
    public int? JobCardServiceId { get; set; }
    public int? PosInvoiceItemId { get; set; }
    public int? ProductId { get; set; }
    public int? BatchId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Unit { get; set; } = "قطعة";
    public decimal OriginalQuantity { get; set; }
    public decimal AlreadyReturnedQuantity { get; set; }
    public decimal RemainingReturnableQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal OriginalTotalAmount { get; set; }
    public decimal AlreadyReturnedAmount { get; set; }
    public decimal RemainingReturnableAmount { get; set; }
    public bool TrackSerialNumbers { get; set; }
    public List<string> SoldSerials { get; set; } = new();
}
