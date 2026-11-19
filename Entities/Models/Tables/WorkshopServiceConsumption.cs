using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class WorkshopServiceConsumption : TenantBaseTable
{
    public int WorkshopServiceId { get; set; }
    public WorkshopService? WorkshopService { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public decimal Quantity { get; set; }
    public string? Notes { get; set; }
}
