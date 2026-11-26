using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class Purchase : TenantBaseTable
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public string? SupplierInvoiceNumber { get; set; }
    public DateTime PurchaseDate { get; set; } = DateTime.UtcNow;
    public DateTime? ReceivedDate { get; set; }
    public DateTime? DueDate { get; set; }

    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public decimal SubTotal { get; set; }
    public decimal DiscountAmount { get; set; } = 0;
    public decimal Tax { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingBalance { get; set; }

    public bool IsDraft { get; set; } = false;
    public DateTime? PostedDate { get; set; }
    public string? DraftPayloadJson { get; set; }

    public PurchasePaymentType PaymentType { get; set; } = PurchasePaymentType.PaidNow;
    public int? FinancialAccountId { get; set; }
    public FinancialAccount? FinancialAccount { get; set; }

    public string? InvoiceImageUrl { get; set; }
    public string? Notes { get; set; }

    public long? CreatedByUserId { get; set; }
    public string? CreatedByUserName { get; set; }

    public ICollection<PurchaseItem> Items { get; set; } = new List<PurchaseItem>();
}
