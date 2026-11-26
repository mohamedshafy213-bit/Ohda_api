using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class ProductReturn : TenantBaseTable
{
    public ProductReturnType ReturnType { get; set; } = ProductReturnType.SupplierReturn;
    public string ReturnNumber { get; set; } = string.Empty;
    public DateTime ReturnDate { get; set; } = DateTime.UtcNow;

    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public int? ClientId { get; set; }
    public Client? Client { get; set; }

    public int? OriginalPurchaseId { get; set; }
    public Purchase? OriginalPurchase { get; set; }

    public int? OriginalJobCardId { get; set; }
    public JobCard? OriginalJobCard { get; set; }

    public int? OriginalPosInvoiceId { get; set; }
    public PosInvoice? OriginalPosInvoice { get; set; }

    public string DocumentToken { get; set; } = Guid.NewGuid().ToString("N");

    public decimal TotalAmount { get; set; }
    public decimal TotalCostValue { get; set; }
    public decimal UnpaidBalanceApplied { get; set; } = 0;
    public decimal CashOrBalanceRefunded { get; set; } = 0;

    public RefundMethod RefundMethod { get; set; } = RefundMethod.AccountBalance;
    public PaymentMethod PaymentChannel { get; set; } = PaymentMethod.Cash;
    public int? FinancialAccountId { get; set; }
    public FinancialAccount? FinancialAccount { get; set; }

    public bool RequiresManagerApproval { get; set; } = false;
    public bool IsApproved { get; set; } = true;
    public string? ApprovedByUserName { get; set; }

    public string? Reason { get; set; }
    public string? Notes { get; set; }

    public string? CreatedByUserName { get; set; }

    public ICollection<ProductReturnItem> Items { get; set; } = new List<ProductReturnItem>();
}
