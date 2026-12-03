using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class Vehicle : TenantBaseTable
{
    public int? ClientId { get; set; }
    public Client? Client { get; set; }

    public string PlateNumber { get; set; } = string.Empty;
    public string? NormalizedPlate { get; set; }

    public string? Brand { get; set; }
    public int? BrandLookupId { get; set; }
    public LookupValue? BrandLookup { get; set; }

    public string? Model { get; set; }
    public int? Year { get; set; }

    public string? Color { get; set; }
    public int? ColorLookupId { get; set; }
    public LookupValue? ColorLookup { get; set; }

    public string? VIN { get; set; } // رقم الشاسيه
    public int? CurrentMileage { get; set; } // قراءة العداد الحالية (كم)

    public string? FuelType { get; set; }
    public int? FuelTypeLookupId { get; set; }
    public LookupValue? FuelTypeLookup { get; set; }

    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<JobCard> JobCards { get; set; } = new List<JobCard>();
}
