using Contracts.BaseDtos;
using Entities.Models.Enums;

namespace Contracts.DTOs.Return;

public class ProductReturnDto : BaseDto
{
    public string ReturnNumber { get; set; } = string.Empty;
    public ProductReturnType ReturnType { get; set; }
    public string ReturnTypeArabic => ReturnType == ProductReturnType.SupplierReturn ? "مرتجع لمورد" : "مرتجع من عميل";
    public DateTime ReturnDate { get; set; }

    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }

    public int? ClientId { get; set; }
    public string? ClientName { get; set; }

    public int? OriginalPurchaseId { get; set; }
    public string? OriginalPurchaseInvoiceNumber { get; set; }

    public int? OriginalJobCardId { get; set; }
    public string? OriginalJobCardNumber { get; set; }

    public decimal TotalAmount { get; set; }
    public decimal TotalCostValue { get; set; }

    public RefundMethod RefundMethod { get; set; }
    public string RefundMethodArabic => RefundMethod == RefundMethod.CashRefund ? "استرداد نقدي" : "تسوية بالحساب";
    public int? FinancialAccountId { get; set; }
    public string? FinancialAccountName { get; set; }

    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public string? CreatedByUserName { get; set; }

    public int ItemsCount { get; set; }
    public List<ProductReturnItemDto> Items { get; set; } = new();
}

public class ProductReturnItemDto : BaseDto
{
    public int ProductReturnId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSku { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;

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

    public RefundMethod RefundMethod { get; set; } = RefundMethod.AccountBalance;
    public int? FinancialAccountId { get; set; }

    public string? Reason { get; set; }
    public string? Notes { get; set; }

    public List<ProductReturnItemCreateDto> Items { get; set; } = new();
}

public class ProductReturnItemCreateDto
{
    public int ProductId { get; set; }
    public int? BatchId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public string? Notes { get; set; }
}
