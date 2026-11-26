using Entities.Models.BaseTables;
using Entities.Models.Enums;

namespace Entities.Models.Tables;

/// <summary>
/// Generic recurring / fixed expense template defined per branch (e.g. Electricity, Water, Rent, Internet).
/// </summary>
public class FixedExpenseTemplate : TenantBaseTable
{
    public string Name { get; set; } = string.Empty;
    public ExpenseType ExpenseType { get; set; } = ExpenseType.Other;
    public decimal DefaultAmount { get; set; } = 0;
    public PaymentMethod DefaultPaymentMethod { get; set; } = PaymentMethod.Cash;
    public string? PayeeName { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}
