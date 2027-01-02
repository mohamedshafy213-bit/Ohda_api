using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

[Table("bookings")]
public class Booking : TenantBaseTable
{
    [Required]
    [MaxLength(100)]
    [Column("booking_number")]
    public string BookingNumber { get; set; } = string.Empty;

    [Required]
    [Column("client_id")]
    public int ClientId { get; set; }

    [ForeignKey(nameof(ClientId))]
    public virtual Client? Client { get; set; }

    [Column("vehicle_id")]
    public int? VehicleId { get; set; }

    [ForeignKey(nameof(VehicleId))]
    public virtual Vehicle? Vehicle { get; set; }

    [Required]
    [Column("bay_id")]
    public int BayId { get; set; }

    [ForeignKey(nameof(BayId))]
    public virtual Bay? Bay { get; set; }

    [Column("technician_employee_id")]
    public int? TechnicianEmployeeId { get; set; }

    [ForeignKey(nameof(TechnicianEmployeeId))]
    public virtual Employee? Technician { get; set; }

    [Required]
    [Column("booking_date")]
    public DateTime BookingDate { get; set; } // The calendar day (UTC)

    [Required]
    [Column("start_time")]
    public TimeSpan StartTime { get; set; }

    [Required]
    [Column("end_time")]
    public TimeSpan EndTime { get; set; }

    [Column("duration_minutes")]
    public int DurationMinutes { get; set; } = 60;

    [Required]
    [Column("status")]
    public BookingStatus Status { get; set; } = BookingStatus.Pending;

    [Required]
    [Column("source")]
    public BookingSource Source { get; set; } = BookingSource.Phone;

    [MaxLength(1000)]
    [Column("notes")]
    public string? Notes { get; set; }

    [MaxLength(1000)]
    [Column("customer_notes")]
    public string? CustomerNotes { get; set; }

    /// <summary>The odometer reading given with the reservation; it becomes the job card's reading.</summary>
    [Column("odometer")]
    public int? Odometer { get; set; }

    [Column("converted_job_card_id")]
    public int? ConvertedJobCardId { get; set; }

    [Column("reminder_sent_at")]
    public DateTime? ReminderSentAt { get; set; }

    [ForeignKey(nameof(ConvertedJobCardId))]
    public virtual JobCard? ConvertedJobCard { get; set; }

    public virtual ICollection<BookingService> Services { get; set; } = new List<BookingService>();
}
