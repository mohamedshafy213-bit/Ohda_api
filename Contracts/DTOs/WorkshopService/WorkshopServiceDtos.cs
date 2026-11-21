namespace Contracts.DTOs.WorkshopService;

public class WorkshopServiceDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public int EstimatedDurationMinutes { get; set; } = 30;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public int? RepeatIntervalMonths { get; set; }
    public int? RepeatIntervalKm { get; set; }
    public int ConsumedProductsCount => ConsumedProducts.Count;

    public List<WorkshopServiceConsumptionDto> ConsumedProducts { get; set; } = new();
}

public class WorkshopServiceCreateDto
{
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public int EstimatedDurationMinutes { get; set; } = 30;
    public string? Description { get; set; }
    public int? RepeatIntervalMonths { get; set; }
    public int? RepeatIntervalKm { get; set; }
    public List<WorkshopServiceConsumptionCreateDto>? ConsumedProducts { get; set; }
}

public class WorkshopServiceUpdateDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public int EstimatedDurationMinutes { get; set; } = 30;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public int? RepeatIntervalMonths { get; set; }
    public int? RepeatIntervalKm { get; set; }
    public List<WorkshopServiceConsumptionCreateDto>? ConsumedProducts { get; set; }
}

public class WorkshopServiceConsumptionDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSKU { get; set; } = string.Empty;
    public string Unit { get; set; } = "قطعة";
    public decimal Quantity { get; set; }
    public string? Notes { get; set; }
}

public class WorkshopServiceConsumptionCreateDto
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; } = 1;
    public string? Notes { get; set; }
}
