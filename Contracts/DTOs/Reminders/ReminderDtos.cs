using Entities.Models.Enums;

namespace Contracts.DTOs.Reminders;

public class ServiceReminderDto
{
    public int Id { get; set; }

    public int VehicleId { get; set; }
    public string VehiclePlate { get; set; } = string.Empty;
    public string? VehicleModel { get; set; }

    public int ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string ClientPhone { get; set; } = string.Empty;

    public int WorkshopServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string ServiceCategory { get; set; } = string.Empty;

    public int? SourceJobCardId { get; set; }
    public string? SourceJobNumber { get; set; }

    public DateTime DueDate { get; set; }
    public int? DueMileage { get; set; }
    public int? CurrentVehicleMileage { get; set; }

    public bool IsOverdue => Status == ReminderStatus.Pending && DueDate.Date < DateTime.UtcNow.Date;
    public int DaysRemainingOrOverdue => (DueDate.Date - DateTime.UtcNow.Date).Days;

    public ReminderStatus Status { get; set; }
    public string StatusText => Status switch
    {
        ReminderStatus.Pending => IsOverdue ? "متأخر" : "مستحق قريباً",
        ReminderStatus.Contacted => "تم التواصل",
        ReminderStatus.Booked => "تم الحجز",
        ReminderStatus.Dismissed => "تم التجاهل",
        _ => "غير محدد"
    };

    public int? ContactOutcomeLookupId { get; set; }
    public string? ContactOutcomeLabel { get; set; }

    public DateTime? ContactedAt { get; set; }
    public string? ContactNotes { get; set; }

    public int? ConvertedToBookingId { get; set; }
}

public class RecordContactDto
{
    public int? ContactOutcomeLookupId { get; set; }
    public string? ContactNotes { get; set; }
    public ReminderStatus Status { get; set; } = ReminderStatus.Contacted;
}

public class FollowUpTaskDto
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string ClientPhone { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public bool IsOverdue => Status == FollowUpStatus.Open && DueDate.Date < DateTime.UtcNow.Date;

    public long? AssignedUserId { get; set; }
    public string? AssignedUserName { get; set; }

    public FollowUpStatus Status { get; set; }
    public string StatusText => Status switch
    {
        FollowUpStatus.Open => IsOverdue ? "متأخرة" : "قيد المتابعة",
        FollowUpStatus.Done => "مكتملة",
        FollowUpStatus.Cancelled => "ملغية",
        _ => "غير محدد"
    };

    public string? Notes { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? InsertDate { get; set; }
}

public class FollowUpTaskCreateDto
{
    public int ClientId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public long? AssignedUserId { get; set; }
    public string? Notes { get; set; }
}

public class FollowUpTaskUpdateDto
{
    public string Title { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public long? AssignedUserId { get; set; }
    public FollowUpStatus Status { get; set; }
    public string? Notes { get; set; }
}

public class AgingBucketClientDto
{
    public int ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string ClientPhone { get; set; } = string.Empty;
    public decimal BalanceOwed { get; set; }
    public int AgeDays { get; set; }
    public DateTime OldestInvoiceDate { get; set; }
    public string? LastJobNumber { get; set; }
}

public class AgingBucketDto
{
    public string RangeKey { get; set; } = string.Empty;
    public string RangeLabel { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public int ClientsCount { get; set; }
    public List<AgingBucketClientDto> Clients { get; set; } = new();
}

public class UnpaidAgingReportDto
{
    public decimal TotalUnpaidReceivables { get; set; }
    public int TotalDebtorClients { get; set; }
    public AgingBucketDto Bucket0To30 { get; set; } = new();
    public AgingBucketDto Bucket31To60 { get; set; } = new();
    public AgingBucketDto Bucket61To90 { get; set; } = new();
    public AgingBucketDto BucketOver90 { get; set; } = new();
}
