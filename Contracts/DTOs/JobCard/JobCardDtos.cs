using Entities.Models.Enums;
using Contracts.DTOs.Finance;

namespace Contracts.DTOs.JobCard;

public class JobCardDto
{
    public int Id { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public int? BookingId { get; set; }
    public string? BookingNumber { get; set; }
    public int? ClientId { get; set; }
    public int? VehicleId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string CarPlate { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public int? Odometer { get; set; }
    public bool ConfirmLowerMileage { get; set; } = false;
    public string? Notes { get; set; }

    public JobCardStatus Status { get; set; }
    public string StatusText => Status switch
    {
        JobCardStatus.Open => "قيد العمل",
        JobCardStatus.Done => "مكتمل (جاهز للدفع)",
        JobCardStatus.Paid => "مدفوع ومغلق",
        JobCardStatus.Cancelled => "ملغي",
        _ => "غير محدد"
    };

    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingBalance { get; set; }
    public decimal ReturnedAmount { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public string DocumentToken { get; set; } = string.Empty;
    public string? WhatsAppCarReadyUrl { get; set; }
    public string? WhatsAppInvoiceUrl { get; set; }

    public bool IsStockDeducted { get; set; }
    public bool IsHistorical { get; set; }
    public string? Source { get; set; }
    public string? RawImportedText { get; set; }
    public DateTime? ClosedDate { get; set; }
    public DateTime? InsertDate { get; set; }

    public long? UserId { get; set; }
    public string? UserName { get; set; }

    public List<JobCardServiceDto> Services { get; set; } = new();
    public List<JobCardProductDto> Products { get; set; } = new();
    public List<JobCardPaymentDto> Payments { get; set; } = new();
}

public class JobCardCreateDto
{
    public int BookingId { get; set; }
    public int? ClientId { get; set; }
    public int? VehicleId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string CarPlate { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public int? Odometer { get; set; }
    public bool ConfirmLowerMileage { get; set; } = false;
    public string? Notes { get; set; }

    public decimal Discount { get; set; } = 0;
    public decimal Tax { get; set; } = 0;

    // Optional initial payment
    public decimal? InitialPaidAmount { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public List<PaymentSplitDto>? Splits { get; set; }

    public List<JobCardServiceItemDto>? Services { get; set; }
    public List<JobCardProductItemDto>? Products { get; set; }
}

public class JobCardUpdateDto
{
    public int Id { get; set; }
    public string? RevisionReason { get; set; }
    public int? ClientId { get; set; }
    public int? VehicleId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string CarPlate { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public int? Odometer { get; set; }
    public bool ConfirmLowerMileage { get; set; } = false;
    public string? Notes { get; set; }

    public decimal Discount { get; set; }
    public decimal Tax { get; set; }

    public List<JobCardServiceItemDto>? Services { get; set; }
    public List<JobCardProductItemDto>? Products { get; set; }
}

public class JobCardServiceItemDto
{
    public int? WorkshopServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string? Category { get; set; }
    public decimal Price { get; set; }
    public int? TechnicianId { get; set; }
    public decimal? CommissionAmount { get; set; }
    public string? Notes { get; set; }
}

public class JobCardProductItemDto
{
    public int? ProductId { get; set; }
    public string? ProductName { get; set; }
    public string? Unit { get; set; }
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public List<string>? SerialNumbers { get; set; }
    public string? Notes { get; set; }
}

public class JobCardServiceDto
{
    public int Id { get; set; }
    public int? WorkshopServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public int? TechnicianId { get; set; }
    public decimal CommissionAmount { get; set; }
    public string? Notes { get; set; }
}

public class JobCardProductDto
{
    public int Id { get; set; }
    public int? ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSKU { get; set; } = string.Empty;
    public string Unit { get; set; } = "قطعة";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public List<string> SerialNumbers { get; set; } = new();
    public string? Notes { get; set; }
}

public class JobCardPaymentDto
{
    public int Id { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public string PaymentMethodText => PaymentMethod switch
    {
        PaymentMethod.Cash => "نقدي (كاش)",
        PaymentMethod.Card => "بطاقة (فيزا)",
        PaymentMethod.InstaPay => "إنستاباي / محفظة",
        PaymentMethod.BankTransfer => "تحويل بنكي",
        _ => "أخرى"
    };
    public DateTime PaymentDate { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public string? UserName { get; set; }
}

public class JobCardAddPaymentDto
{
    public int JobCardId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public List<PaymentSplitDto>? Splits { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}

public class JobCardStatusUpdateDto
{
    public int Id { get; set; }
    public JobCardStatus Status { get; set; }
    public string? Reason { get; set; }
}

public class JobCardCustomerDetailsUpdateDto
{
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string CarPlate { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public int? Odometer { get; set; }
    public bool ConfirmLowerMileage { get; set; }
    public string Reason { get; set; } = string.Empty;
}
