using System;
using System.Collections.Generic;

namespace Contracts.DTOs.Inventory;

public enum ShortageSettlementType
{
    DeductFromEmployee = 1,     // خصم من راتب الموظف / أمين المخزن
    WriteOffDamage = 2,          // خسارة هالك وتالف معتمد للمركز (لا يتحمله أحد)
    ConvertToSalesInvoice = 3    // إصدار فاتورة بيع بالعجز
}

public class StockAuditProductItemDto
{
    public int ProductId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public string? CategoryName { get; set; }
    public string Unit { get; set; } = "قطعة";
    public string? DefaultShelfLocation { get; set; }
    public decimal CostPrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal SystemQuantity { get; set; }
    public bool TrackSerialNumbers { get; set; }
}

public class StockAuditItemReconcileDto
{
    public int ProductId { get; set; }
    public decimal SystemQuantity { get; set; }
    public decimal ActualQuantity { get; set; }
    public string? Notes { get; set; }
}

public class StockAuditReconciliationDto
{
    public DateTime AuditDate { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
    public List<StockAuditItemReconcileDto> Items { get; set; } = new();

    public ShortageSettlementType ShortageSettlement { get; set; } = ShortageSettlementType.WriteOffDamage;
    public int? ResponsibleEmployeeId { get; set; }
    public int? DeductionMonth { get; set; }
    public int? DeductionYear { get; set; }
    public bool UseSellingPriceForDeduction { get; set; } = false; // true = سعر البيع, false = سعر التكلفة
    public int SalesInvoicePaymentMethod { get; set; } = 1; // 1 = Cash
}

public class StockAuditReconciliationResultDto
{
    public int TotalProductsChecked { get; set; }
    public int MatchingCount { get; set; }
    public int ShortageCount { get; set; }
    public int SurplusCount { get; set; }
    public decimal TotalShortageCost { get; set; }
    public decimal TotalShortageSellingValue { get; set; }
    public decimal TotalSurplusCost { get; set; }
    public string SettlementSummary { get; set; } = string.Empty;
    public List<string> GeneratedDocuments { get; set; } = new();
}
