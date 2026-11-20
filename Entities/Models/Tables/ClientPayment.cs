using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class ClientPayment : TenantBaseTable
{
    public int ClientId { get; set; }
    public Client? Client { get; set; }

    public int? JobCardId { get; set; }
    public JobCard? JobCard { get; set; }

    public DateTime PaymentDate { get; set; } = DateTime.UtcNow;
    public decimal Amount { get; set; }

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public int? FinancialAccountId { get; set; }
    public FinancialAccount? FinancialAccount { get; set; }

    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public string? CreatedByUserName { get; set; }
}
