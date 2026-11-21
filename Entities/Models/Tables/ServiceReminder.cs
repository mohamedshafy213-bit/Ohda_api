using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class ServiceReminder : TenantBaseTable
{
    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public int ClientId { get; set; }
    public Client? Client { get; set; }

    public int WorkshopServiceId { get; set; }
    public WorkshopService? WorkshopService { get; set; }

    public int? SourceJobCardId { get; set; }
    public JobCard? SourceJobCard { get; set; }

    public DateTime DueDate { get; set; }
    public int? DueMileage { get; set; }

    public ReminderStatus Status { get; set; } = ReminderStatus.Pending;

    public int? ContactOutcomeLookupId { get; set; }
    public LookupValue? ContactOutcomeLookup { get; set; }

    public DateTime? ContactedAt { get; set; }
    public string? ContactNotes { get; set; }

    public int? ConvertedToBookingId { get; set; }
}
