using Entities.Models.Enums;

namespace Contracts.DTOs.Expense;

public class ExpenseDto
{
    public int Id { get; set; }
    public ExpenseType ExpenseType { get; set; }
    public string ExpenseTypeText => ExpenseType switch
    {
        ExpenseType.Water => "مياه",
        ExpenseType.Electricity => "كهرباء",
        ExpenseType.Rent => "إيجار",
        ExpenseType.Internet => "إنترنت وهاتف",
        ExpenseType.SupplierPurchase => "مشتريات بضاعة (مخزن)",
        ExpenseType.Salaries => "رواتب وعمالة",
        ExpenseType.Maintenance => "صيانة معدات",
        ExpenseType.Other => "نثريات ومصاريف أخرى",
        _ => "أخرى"
    };

    public decimal Amount { get; set; }
    public DateTime ExpenseDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public string PaymentMethodText => PaymentMethod switch
    {
        PaymentMethod.Cash => "نقدي (كاش)",
        PaymentMethod.Card => "بطاقة بنكية",
        PaymentMethod.InstaPay => "إنستاباي / محفظة",
        PaymentMethod.BankTransfer => "تحويل بنكي",
        _ => "أخرى"
    };

    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public string? InvoiceNumber { get; set; }
    public string? Notes { get; set; }
    public string? ReceiptAttachmentPath { get; set; }
    public bool IsRecurring { get; set; }

    public int? ProductId { get; set; }
    public string? ProductName { get; set; }
    public decimal? PurchasedQuantity { get; set; }
    public decimal? UnitCost { get; set; }

    public DateTime? InsertDate { get; set; }
    public string? UserName { get; set; }
}

public class ExpenseCreateDto
{
    public ExpenseType ExpenseType { get; set; } = ExpenseType.Other;
    public decimal Amount { get; set; }
    public DateTime? ExpenseDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public string? InvoiceNumber { get; set; }
    public string? Notes { get; set; }
    public string? ReceiptAttachmentPath { get; set; }
    public bool IsRecurring { get; set; } = false;
}

public class SupplierPurchaseCreateDto
{
    public int ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public int? SupplierId { get; set; }
    public string? InvoiceNumber { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public string? Notes { get; set; }
    public DateTime? PurchaseDate { get; set; }
}

public class ExpenseUpdateDto
{
    public int Id { get; set; }
    public ExpenseType ExpenseType { get; set; }
    public decimal Amount { get; set; }
    public DateTime? ExpenseDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public string? InvoiceNumber { get; set; }
    public string? Notes { get; set; }
    public string? ReceiptAttachmentPath { get; set; }
    public bool IsRecurring { get; set; }
}

public class MonthlyExpenseSummaryDto
{
    public decimal TotalExpenses { get; set; }
    public decimal WaterTotal { get; set; }
    public decimal ElectricityTotal { get; set; }
    public decimal RentTotal { get; set; }
    public decimal InternetTotal { get; set; }
    public decimal PurchasesTotal { get; set; }
    public decimal SalariesTotal { get; set; }
    public decimal MaintenanceTotal { get; set; }
    public decimal OtherTotal { get; set; }
}
