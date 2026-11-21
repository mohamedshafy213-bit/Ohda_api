using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class Estimate : TenantBaseTable
{
    public string EstimateNumber { get; set; } = string.Empty;

    public int ClientId { get; set; }
    public Client? Client { get; set; }

    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public EstimateStatus Status { get; set; } = EstimateStatus.Draft;
    public DateTime ValidUntil { get; set; } = DateTime.UtcNow.AddDays(7);

    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal TotalAmount { get; set; }

    public string? Notes { get; set; }
    public string? RejectReason { get; set; }

    public int? ConvertedToJobCardId { get; set; }
    public JobCard? ConvertedToJobCard { get; set; }

    public long? UserId { get; set; }
    public string? UserName { get; set; }

    public ICollection<EstimateService> Services { get; set; } = new List<EstimateService>();
    public ICollection<EstimateProduct> Products { get; set; } = new List<EstimateProduct>();
}
