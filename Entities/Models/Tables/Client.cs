using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class Client : TenantBaseTable
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? SecondPhone { get; set; }
    public string? Email { get; set; }
    public string? NationalId { get; set; }

    // Legacy fields (kept for backward compatibility, now superseded by Vehicles collection)
    public string? CarPlate { get; set; }
    public string? CarModel { get; set; }

    public string? Address { get; set; }
    public string? Notes { get; set; }

    public ClientType Type { get; set; } = ClientType.Individual;
    public decimal? CreditLimit { get; set; } // الحد الائتماني (خاصة للشركات)

    public int? SourceLookupId { get; set; } // مصدر العميل
    public LookupValue? SourceLookup { get; set; }

    public string? PreferredContactMethod { get; set; } = "phone"; // phone, whatsapp, sms
    public bool AcceptsMessages { get; set; } = true;

    public decimal CurrentBalance { get; set; } = 0; // > 0: مدين (عليه للمركز)، < 0: دائن (له رصيد)
    public decimal OpeningBalance { get; set; } = 0;
    public bool IsOpeningBalanceLocked { get; set; } = false;

    public ICollection<Vehicle> Vehicles { get; set; } = new List<Vehicle>();
    public ICollection<ClientTag> Tags { get; set; } = new List<ClientTag>();
    public ICollection<JobCard> JobCards { get; set; } = new List<JobCard>();
}
