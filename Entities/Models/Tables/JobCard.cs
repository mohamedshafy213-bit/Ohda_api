using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class JobCard : TenantBaseTable
{
    public string JobNumber { get; set; } = string.Empty;

    public int BookingId { get; set; }
    public Booking? Booking { get; set; }

    public int? ClientId { get; set; }
    public Client? Client { get; set; }

    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;
    public string CarPlate { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public int? Odometer { get; set; }
    public string? Notes { get; set; }

    public JobCardStatus Status { get; set; } = JobCardStatus.Open;

    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingBalance { get; set; }
    public decimal ReturnedAmount { get; set; } = 0;
    public PaymentMethod? PaymentMethod { get; set; }
    public string DocumentToken { get; set; } = Guid.NewGuid().ToString("N");

    public bool IsStockDeducted { get; set; } = false;
    public DateTime? ClosedDate { get; set; }

    // UTC instant assigned from the active Cairo business day. InsertDate remains the
    // actual record creation timestamp; financial summaries use BusinessDate.
    public DateTime? BusinessDate { get; set; }

    public bool IsHistorical { get; set; } = false;
    public string? Source { get; set; } = "System";
    public string? RawImportedText { get; set; }

    public long? UserId { get; set; }
    public string? UserName { get; set; }

    public ICollection<JobCardService> Services { get; set; } = new List<JobCardService>();
    public ICollection<JobCardProduct> Products { get; set; } = new List<JobCardProduct>();
    public ICollection<JobCardPayment> Payments { get; set; } = new List<JobCardPayment>();
}
