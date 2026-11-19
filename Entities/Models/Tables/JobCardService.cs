using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class JobCardService : TenantBaseTable
{
    public int JobCardId { get; set; }
    public JobCard? JobCard { get; set; }

    public int? WorkshopServiceId { get; set; }
    public WorkshopService? WorkshopService { get; set; }

    public string ServiceName { get; set; } = string.Empty;
    public string Category { get; set; } = "ميكانيكا";
    public decimal Price { get; set; }
    public string? Notes { get; set; }
}
