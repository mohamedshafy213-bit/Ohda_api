using Entities.Models.Enums;

namespace Contracts.DTOs.Estimate;

public class EstimateDto
{
    public int Id { get; set; }
    public string EstimateNumber { get; set; } = string.Empty;

    public int ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string ClientPhone { get; set; } = string.Empty;

    public int? VehicleId { get; set; }
    public string? VehiclePlate { get; set; }
    public string? VehicleModel { get; set; }

    public EstimateStatus Status { get; set; }
    public string StatusText => Status switch
    {
        EstimateStatus.Draft => "مسودة",
        EstimateStatus.Sent => "مرسل للعميل",
        EstimateStatus.Approved => "معتمد",
        EstimateStatus.Rejected => "مرفوض",
        EstimateStatus.Expired => "منتهي الصلاحية",
        _ => "غير محدد"
    };

    public DateTime ValidUntil { get; set; }
    public bool IsExpired => Status != EstimateStatus.Approved && Status != EstimateStatus.Rejected && ValidUntil < DateTime.UtcNow;

    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal TotalAmount { get; set; }

    public string? Notes { get; set; }
    public string? RejectReason { get; set; }

    public int? ConvertedToJobCardId { get; set; }
    public string? ConvertedToJobNumber { get; set; }

    public DateTime? InsertDate { get; set; }
    public long? UserId { get; set; }
    public string? UserName { get; set; }

    public List<EstimateServiceDto> Services { get; set; } = new();
    public List<EstimateProductDto> Products { get; set; } = new();
}

public class EstimateServiceDto
{
    public int Id { get; set; }
    public int? WorkshopServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public string? Notes { get; set; }
}

public class EstimateProductDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSKU { get; set; } = string.Empty;
    public string Unit { get; set; } = "قطعة";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public string? Notes { get; set; }
}

public class EstimateCreateDto
{
    public int ClientId { get; set; }
    public int? VehicleId { get; set; }
    public DateTime? ValidUntil { get; set; }
    public decimal Discount { get; set; } = 0;
    public decimal Tax { get; set; } = 0;
    public string? Notes { get; set; }

    public List<EstimateServiceItemCreateDto> Services { get; set; } = new();
    public List<EstimateProductItemCreateDto> Products { get; set; } = new();
}

public class EstimateUpdateDto
{
    public int? VehicleId { get; set; }
    public DateTime? ValidUntil { get; set; }
    public decimal Discount { get; set; } = 0;
    public decimal Tax { get; set; } = 0;
    public string? Notes { get; set; }

    public List<EstimateServiceItemCreateDto> Services { get; set; } = new();
    public List<EstimateProductItemCreateDto> Products { get; set; } = new();
}

public class EstimateServiceItemCreateDto
{
    public int? WorkshopServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public string? Notes { get; set; }
}

public class EstimateProductItemCreateDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductSKU { get; set; }
    public string? Unit { get; set; }
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public string? Notes { get; set; }
}

public class EstimateStatusUpdateDto
{
    public EstimateStatus Status { get; set; }
    public string? Reason { get; set; }
}

public class EstimateConvertToJobResultDto
{
    public int JobCardId { get; set; }
    public string JobNumber { get; set; } = string.Empty;
    public int EstimateId { get; set; }
}
