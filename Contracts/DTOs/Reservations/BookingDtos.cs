using Entities.Models.Enums;

namespace Contracts.DTOs.Reservations;

public class BookingDto
{
    public int Id { get; set; }
    public string BookingNumber { get; set; } = string.Empty;
    public int ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string ClientPhone { get; set; } = string.Empty;

    public int? VehicleId { get; set; }
    public string? PlateNumber { get; set; }
    public string? VehicleBrand { get; set; }
    public string? VehicleModel { get; set; }

    public int BayId { get; set; }
    public string BayName { get; set; } = string.Empty;

    public int? TechnicianEmployeeId { get; set; }
    public string? TechnicianName { get; set; }

    public DateTime BookingDate { get; set; } // YYYY-MM-DD
    public string StartTime { get; set; } = string.Empty; // "09:30"
    public string EndTime { get; set; } = string.Empty;   // "10:30"
    public int DurationMinutes { get; set; }

    public BookingStatus Status { get; set; }
    public string StatusName { get; set; } = string.Empty;

    public BookingSource Source { get; set; }
    public string SourceName { get; set; } = string.Empty;

    public string? Notes { get; set; }
    public string? CustomerNotes { get; set; }

    public int? Odometer { get; set; }

    public int? ConvertedJobCardId { get; set; }
    public string? ConvertedJobCardNumber { get; set; }

    public decimal TotalEstimatedPrice { get; set; }

    public DateTime? ReminderSentAt { get; set; }
    public bool IsReminderSent => ReminderSentAt.HasValue;
    public string? WhatsAppReminderUrl { get; set; }

    public List<BookingServiceItemDto> Services { get; set; } = new();
}

public class BookingServiceItemDto
{
    public int Id { get; set; }
    public int WorkshopServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public int EstimatedDurationMinutes { get; set; }
    public decimal Price { get; set; }
}

public class CreateBookingDto
{
    public int? ClientId { get; set; }
    // Inline client creation if client is new
    public string? NewClientName { get; set; }
    public string? NewClientPhone { get; set; }

    public int? VehicleId { get; set; }
    // Inline vehicle creation if vehicle is new
    public string? NewVehiclePlate { get; set; }
    public string? NewVehicleBrand { get; set; }
    public string? NewVehicleModel { get; set; }
    public int? Odometer { get; set; }
    public bool ConfirmLowerMileage { get; set; } = false;

    public int BayId { get; set; }
    public int? TechnicianEmployeeId { get; set; }

    public DateTime BookingDate { get; set; }
    public string StartTime { get; set; } = "09:00"; // HH:mm
    public int DurationMinutes { get; set; } = 60;

    public BookingSource Source { get; set; } = BookingSource.Phone;
    public string? Notes { get; set; }
    public string? CustomerNotes { get; set; }

    // Owner/Manager override to bypass conflicts
    public bool AllowOverride { get; set; } = false;

    public List<CreateBookingServiceItemDto> Services { get; set; } = new();
}

public class CreateBookingServiceItemDto
{
    public int WorkshopServiceId { get; set; }
    public int? EstimatedDurationMinutes { get; set; }
    public decimal? Price { get; set; }
}

public class UpdateBookingStatusDto
{
    public BookingStatus Status { get; set; }
    public string? Notes { get; set; }
}

public class CheckAvailabilityRequestDto
{
    public DateTime BookingDate { get; set; }
    public int BayId { get; set; }
    public string StartTime { get; set; } = string.Empty; // HH:mm
    public int DurationMinutes { get; set; }
    public int? TechnicianEmployeeId { get; set; }
    public int? ExcludeBookingId { get; set; }
}

public class CheckAvailabilityResponseDto
{
    public bool IsAvailable { get; set; }
    public string? ConflictReason { get; set; }
    public bool IsHoliday { get; set; }
    public bool IsClosedDay { get; set; }
    public bool IsOutsideWorkingHours { get; set; }
}

public class CalendarOverviewDto
{
    public DateTime Date { get; set; }
    public int TotalBookings { get; set; }
    public int ConfirmedCount { get; set; }
    public int ArrivedCount { get; set; }
    public int InProgressCount { get; set; }
    public int CompletedCount { get; set; }
    public int CancelledCount { get; set; }
    public int NoShowCount { get; set; }
    public double CapacityPercentage { get; set; }
}

public class InstantWalkInRequestDto
{
    public int? ClientId { get; set; }
    public int? VehicleId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string CarPlate { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public int? BayId { get; set; }
    public int? TechnicianId { get; set; }
    public int? Odometer { get; set; }
    public bool ConfirmLowerMileage { get; set; } = false;
    public List<int>? ServiceIds { get; set; }
    public string? Notes { get; set; }
}
