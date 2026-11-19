using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class JobCardPayment : TenantBaseTable
{
    public int JobCardId { get; set; }
    public JobCard? JobCard { get; set; }

    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public DateTime PaymentDate { get; set; } = DateTime.UtcNow;
    public string? Reference { get; set; }
    public string? Notes { get; set; }

    public long? UserId { get; set; }
    public string? UserName { get; set; }
}
