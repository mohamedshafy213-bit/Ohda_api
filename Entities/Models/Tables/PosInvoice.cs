using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class PosInvoice : TenantBaseTable
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; } = DateTime.UtcNow;

    public int? ClientId { get; set; }
    public Client? Client { get; set; }

    public int? DailyClosingId { get; set; }
    public DailyClosing? DailyClosing { get; set; }

    public int? FinancialAccountId { get; set; }
    public FinancialAccount? FinancialAccount { get; set; }

    public decimal TotalAmount { get; set; } = 0;
    public decimal DiscountAmount { get; set; } = 0;
    public decimal TaxAmount { get; set; } = 0;
    public decimal NetAmount { get; set; } = 0;
    public decimal PaidAmount { get; set; } = 0;
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    public decimal TotalCostOfGoodsSold { get; set; } = 0;
    public decimal ReturnedAmount { get; set; } = 0;
    public bool IsReturned { get; set; } = false;
    public string DocumentToken { get; set; } = Guid.NewGuid().ToString("N");
    public string? Notes { get; set; }
    public string? CreatedByUserName { get; set; }

    public ICollection<PosInvoiceItem> Items { get; set; } = new List<PosInvoiceItem>();
}
