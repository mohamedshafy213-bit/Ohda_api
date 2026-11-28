using Contracts.BaseDtos;
using Entities.Models.Enums;
using Contracts.DTOs.Finance;

namespace Contracts.DTOs.Client;

public class ClientDto : BaseDto
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? SecondPhone { get; set; }
    public string? Email { get; set; }
    public string? NationalId { get; set; }

    // Legacy fields (kept for backward compatibility)
    public string? CarPlate { get; set; }
    public string? CarModel { get; set; }

    public string? Address { get; set; }
    public string? Notes { get; set; }

    public ClientType Type { get; set; } = ClientType.Individual;
    public string TypeName => Type == ClientType.Company ? "شركة / أسطول" : "فرد / عميل خاص";

    public decimal? CreditLimit { get; set; }

    public int? SourceLookupId { get; set; }
    public string? SourceName { get; set; }

    public string? PreferredContactMethod { get; set; } = "phone";
    public bool AcceptsMessages { get; set; } = true;

    public decimal CurrentBalance { get; set; }
    public string BalanceStatus => CurrentBalance switch
    {
        > 0 => $"مدين بمبلغ {CurrentBalance:N2} ج.م",
        < 0 => $"دائن / له رصيد {Math.Abs(CurrentBalance):N2} ج.م",
        _ => "مسدد بالكامل"
    };

    public decimal TotalSpent { get; set; } // إجمالي المنصرف
    public int VisitsCount { get; set; } // عدد الزيارات
    public DateTime? LastVisitDate { get; set; } // تاريخ آخر زيارة

    public int VehiclesCount { get; set; }
    public List<VehicleDto> Vehicles { get; set; } = new();
    public List<ClientTagDto> Tags { get; set; } = new();

    public DateTime? InsertDate { get; set; }
}

public class VehicleDto
{
    public int Id { get; set; }
    public int? ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string PlateNumber { get; set; } = string.Empty;

    public string? Brand { get; set; }
    public int? BrandLookupId { get; set; }
    public string? BrandName { get; set; }

    public string? Model { get; set; }
    public int? Year { get; set; }

    public string? Color { get; set; }
    public int? ColorLookupId { get; set; }
    public string? ColorName { get; set; }
    public string? ColorCode { get; set; }

    public string? VIN { get; set; }
    public int? CurrentMileage { get; set; }

    public string? FuelType { get; set; }
    public int? FuelTypeLookupId { get; set; }
    public string? FuelTypeName { get; set; }

    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public int ServiceJobsCount { get; set; }
    public DateTime? LastServiceDate { get; set; }
}

public class VehicleCreateDto
{
    public int? ClientId { get; set; }
    public string PlateNumber { get; set; } = string.Empty;
    public string? Brand { get; set; }
    public int? BrandLookupId { get; set; }
    public string? Model { get; set; }
    public int? Year { get; set; }
    public string? Color { get; set; }
    public int? ColorLookupId { get; set; }
    public string? VIN { get; set; }
    public int? CurrentMileage { get; set; }
    public string? FuelType { get; set; }
    public int? FuelTypeLookupId { get; set; }
    public string? Notes { get; set; }
}

public class VehicleUpdateDto
{
    public string PlateNumber { get; set; } = string.Empty;
    public string? Brand { get; set; }
    public int? BrandLookupId { get; set; }
    public string? Model { get; set; }
    public int? Year { get; set; }
    public string? Color { get; set; }
    public int? ColorLookupId { get; set; }
    public string? VIN { get; set; }
    public int? CurrentMileage { get; set; }
    public string? FuelType { get; set; }
    public int? FuelTypeLookupId { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ClientTagDto
{
    public int Id { get; set; }
    public int TagLookupValueId { get; set; }
    public string Value { get; set; } = string.Empty;
    public string LabelAr { get; set; } = string.Empty;
    public string? ColorCode { get; set; }
}

public class ClientCreateDto
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? SecondPhone { get; set; }
    public string? Email { get; set; }
    public string? NationalId { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public ClientType Type { get; set; } = ClientType.Individual;
    public decimal? CreditLimit { get; set; }
    public int? SourceLookupId { get; set; }
    public string? PreferredContactMethod { get; set; } = "phone";
    public bool AcceptsMessages { get; set; } = true;
    public decimal InitialBalance { get; set; } = 0;
    public List<int>? TagIds { get; set; }

    // Optional inline initial vehicle creation
    public VehicleCreateDto? InitialVehicle { get; set; }
}

public class ClientUpdateDto
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? SecondPhone { get; set; }
    public string? Email { get; set; }
    public string? NationalId { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public ClientType Type { get; set; } = ClientType.Individual;
    public decimal? CreditLimit { get; set; }
    public int? SourceLookupId { get; set; }
    public string? PreferredContactMethod { get; set; }
    public bool AcceptsMessages { get; set; } = true;
    public List<int>? TagIds { get; set; }
}

public class ClientQuickSearchResultDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? SecondPhone { get; set; }
    public decimal CurrentBalance { get; set; }
    public List<string> VehiclePlates { get; set; } = new();
    public List<VehicleDto> Vehicles { get; set; } = new();
}

public class ClientPaymentCreateDto
{
    public int? ClientId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public List<PaymentSplitDto>? Splits { get; set; }
    public int? FinancialAccountId { get; set; }
    public int? JobCardId { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}

public class ClientStatementItemDto
{
    public DateTime Date { get; set; }
    public string Type { get; set; } = string.Empty; // فاتورة مبيعات / سداد نقدي / مرتجع مبيعات
    public string Reference { get; set; } = string.Empty;
    public decimal Debit { get; set; } // زيادة في المديونية
    public decimal Credit { get; set; } // سداد / تخفيض مديونية
    public decimal BalanceAfter { get; set; }
    public string? Notes { get; set; }
}
