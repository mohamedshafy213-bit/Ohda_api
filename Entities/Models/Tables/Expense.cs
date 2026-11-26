using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

public class Expense : TenantBaseTable
{
    public ExpenseType ExpenseType { get; set; } = ExpenseType.Other;
    public decimal Amount { get; set; }
    public DateTime ExpenseDate { get; set; } = DateTime.UtcNow;
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public string? SupplierName { get; set; }

    public string? InvoiceNumber { get; set; }
    public string? Notes { get; set; }
    public string? ReceiptAttachmentPath { get; set; }
    public bool IsRecurring { get; set; } = false;

    // Optional linkage to recurring fixed expense template & billing period
    public int? FixedExpenseTemplateId { get; set; }
    public FixedExpenseTemplate? FixedExpenseTemplate { get; set; }
    public int? BillingMonth { get; set; }
    public int? BillingYear { get; set; }

    // Optional linkage to product purchase
    public int? ProductId { get; set; }
    public Product? Product { get; set; }
    public decimal? PurchasedQuantity { get; set; }
    public decimal? UnitCost { get; set; }

    public long? UserId { get; set; }
    public string? UserName { get; set; }
}
