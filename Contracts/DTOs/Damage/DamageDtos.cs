using Entities.Models.Enums;

namespace Contracts.DTOs.Damage;

public class DamageDocumentDto
{
    public int Id { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public DateTime DamageDate { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSku { get; set; } = string.Empty;
    public string Unit { get; set; } = "قطعة";
    public int BatchId { get; set; }
    public string BatchCode { get; set; } = string.Empty;
    public DateTime? BatchExpiryDate { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCostValue { get; set; }
    public DamageReason Reason { get; set; }
    public string ReasonText => Reason switch
    {
        DamageReason.Expired => "منتهي الصلاحية",
        DamageReason.BrokenInStorage => "تلف أثناء التخزين",
        DamageReason.BrokenInHandling => "كسر أثناء النقل والتداول",
        DamageReason.DefectiveFromSupplier => "عيب توريد من المورد",
        DamageReason.DefectiveAfterSale => "تالف بعد البيع",
        DamageReason.LostOrMissing => "فاقد / عجز جرد",
        _ => "أخرى"
    };
    public string? Notes { get; set; }
    public string? AttachmentUrl { get; set; }
    public string? SerialNumbersJson { get; set; }
    public DamageDocumentStatus Status { get; set; }
    public string StatusText => Status switch
    {
        DamageDocumentStatus.Draft => "مسودة بانتظار الاعتماد",
        DamageDocumentStatus.Posted => "معتمد ومرحل",
        DamageDocumentStatus.Cancelled => "ملغي",
        _ => "أخرى"
    };
    public bool RequiresApproval { get; set; }
    public bool IsApproved { get; set; }
    public string? ApprovedByUserName { get; set; }
    public bool IsAutoWriteOff { get; set; }
    public string? CreatedByUserName { get; set; }
    public string? CancellationReason { get; set; }
}

public class DamageCreateDto
{
    public int ProductId { get; set; }
    public int BatchId { get; set; }
    public decimal Quantity { get; set; }
    public DamageReason Reason { get; set; } = DamageReason.BrokenInStorage;
    public string? Notes { get; set; }
    public string? AttachmentUrl { get; set; }
    public List<string> SerialNumbers { get; set; } = new();
    public bool SaveAsDraft { get; set; } = false;
}

public class DamageCancelDto
{
    public string Reason { get; set; } = string.Empty;
}

public class ExpiringBatchAlertDto
{
    public int BatchId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSku { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string BatchCode { get; set; } = string.Empty;
    public string? ShelfLocation { get; set; }
    public decimal QuantityRemaining { get; set; }
    public string Unit { get; set; } = "قطعة";
    public decimal CostPerBaseUnit { get; set; }
    public decimal CostValue { get; set; }
    public DateTime ExpiryDate { get; set; }
    public int DaysLeft { get; set; }
    public string Severity => DaysLeft <= 0 ? "expired" : DaysLeft <= 7 ? "red" : "orange";
}
