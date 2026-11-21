using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

[Table("booking_services")]
public class BookingService : TenantBaseTable
{
    [Required]
    [Column("booking_id")]
    public int BookingId { get; set; }

    [ForeignKey(nameof(BookingId))]
    public virtual Booking? Booking { get; set; }

    [Required]
    [Column("workshop_service_id")]
    public int WorkshopServiceId { get; set; }

    [ForeignKey(nameof(WorkshopServiceId))]
    public virtual WorkshopService? WorkshopService { get; set; }

    [Column("estimated_duration_minutes")]
    public int EstimatedDurationMinutes { get; set; } = 30;

    [Column("price", TypeName = "decimal(18,2)")]
    public decimal Price { get; set; } = 0;
}
