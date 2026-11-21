using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class EstimateService : TenantBaseTable
{
    public int EstimateId { get; set; }
    public Estimate? Estimate { get; set; }

    public int? WorkshopServiceId { get; set; }
    public WorkshopService? WorkshopService { get; set; }

    public string ServiceName { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public string? Notes { get; set; }
}
