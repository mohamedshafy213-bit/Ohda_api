using Entities.Models.Enums;
using Contracts.DTOs.Finance;

namespace Contracts.DTOs.Pos;

public class PosSaleItemDto
{
    public int ProductId { get; set; }
    public int? PackageId { get; set; }
    public string UnitName { get; set; } = "قطعة";
    public decimal PackageMultiplier { get; set; } = 1;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; } = 0;
    public List<string>? SerialNumbers { get; set; }
}

public class PosSaleCreateDto
{
    public int? ClientId { get; set; }
    public int? FinancialAccountId { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public decimal? SplitCashAmount { get; set; }
    public decimal? SplitBankAmount { get; set; }
    public List<PaymentSplitDto>? Splits { get; set; }
    public decimal DiscountAmount { get; set; } = 0;
    public decimal TaxAmount { get; set; } = 0;
    public string? Notes { get; set; }
    public List<PosSaleItemDto> Items { get; set; } = new();
}

public class PosInvoiceItemDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductCode { get; set; }
    public string? Barcode { get; set; }
    public int? PackageId { get; set; }
    public string UnitName { get; set; } = "قطعة";
    public decimal PackageMultiplier { get; set; } = 1;
    public decimal Quantity { get; set; }
    public decimal BaseQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal TotalPrice { get; set; }
    public int? AllocatedBatchId { get; set; }
    public string? BatchCode { get; set; }
    public string? ShelfLocation { get; set; }
    public decimal ReturnedQuantity { get; set; }
}

public class PosInvoiceDto
{
    public int Id { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; }
    public int? ClientId { get; set; }
    public string? ClientName { get; set; }
    public string? ClientPhone { get; set; }
    public int? DailyClosingId { get; set; }
    public int? FinancialAccountId { get; set; }
    public string? FinancialAccountName { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public string PaymentMethodName => PaymentMethod switch
    {
        PaymentMethod.Cash => "كاش",
        PaymentMethod.Card => "شبكة / بنك",
        PaymentMethod.InstaPay => "إنستاباي (InstaPay)",
        PaymentMethod.BankTransfer => "تحويل بنكي",
        _ => "آجل (على الحساب)"
    };
    public decimal TotalCostOfGoodsSold { get; set; }
    public decimal ReturnedAmount { get; set; }
    public bool IsReturned { get; set; }
    public string DocumentToken { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public string? CreatedByUserName { get; set; }
    public List<PosInvoiceItemDto> Items { get; set; } = new();
}

public class PosRefundItemDto
{
    public int PosInvoiceItemId { get; set; }
    public decimal QuantityToRefund { get; set; }
}

public class PosRefundDto
{
    public int PosInvoiceId { get; set; }
    public RefundMethod RefundMethod { get; set; } = RefundMethod.CashRefund;
    public int? FinancialAccountId { get; set; }
    public string? Notes { get; set; }
    public List<PosRefundItemDto> Items { get; set; } = new();
}

public class PosProductCatalogItemDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = "عام";
    public string Unit { get; set; } = "قطعة";
    public decimal CurrentQuantity { get; set; }
    public decimal SellableQuantity { get; set; }
    public decimal MinQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public bool IsUnpriced { get; set; }
    public bool TrackSerialNumbers { get; set; }
    public bool HasExpiryDate { get; set; }
    public DateTime? EarliestExpiryDate { get; set; }
    public int? DaysToExpiry { get; set; }
    public string? DefaultShelfLocation { get; set; }
    public int MissingSerialsCount { get; set; }
    public List<PosPackageOptionDto> Packages { get; set; } = new();
}

public class PosPackageOptionDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Multiplier { get; set; }
    public string? Barcode { get; set; }
    public decimal? SalePrice { get; set; }
}

public class QuickPriceUpdateDto
{
    public decimal SellingPrice { get; set; }
}
