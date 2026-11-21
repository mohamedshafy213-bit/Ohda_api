using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class WorkshopService : TenantBaseTable
{
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public int EstimatedDurationMinutes { get; set; } = 30;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    // Routine Service Repeat Intervals (Optional)
    public int? RepeatIntervalMonths { get; set; }
    public int? RepeatIntervalKm { get; set; }

    public ICollection<WorkshopServiceConsumption> ConsumedProducts { get; set; } = new List<WorkshopServiceConsumption>();
}
