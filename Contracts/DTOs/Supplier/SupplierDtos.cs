using Contracts.BaseDtos;
using Entities.Models.Enums;
using Contracts.DTOs.Finance;

namespace Contracts.DTOs.Supplier;

public class SupplierDto : BaseDto
{
    public string CompanyName { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? TaxNumber { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public decimal CurrentBalance { get; set; }
    public string BalanceStatus => CurrentBalance switch
    {
        > 0 => $"مستحق للمورد {CurrentBalance:N2} ج.م",
        < 0 => $"لنا عند المورد {Math.Abs(CurrentBalance):N2} ج.م",
        _ => "رصيد مسوّى (خالص)"
    };
}

public class SupplierCreateDto : BaseCreateDto
{
    public string CompanyName { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? TaxNumber { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public decimal InitialBalance { get; set; } = 0;
}

public class SupplierUpdateDto : BaseUpdateDto
{
    public string CompanyName { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? TaxNumber { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
}

public class SupplierPaymentCreateDto
{
    public int SupplierId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public List<PaymentSplitDto>? Splits { get; set; }
    public int? FinancialAccountId { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}

public class SupplierStatementItemDto
{
    public DateTime Date { get; set; }
    public string Type { get; set; } = string.Empty; // فاتورة شراء / سداد دفعة / مرتجع لمورد
    public string Reference { get; set; } = string.Empty;
    public decimal Debit { get; set; } // سداد دفعة للمورد أو مرتجع (تخفيض المديونية)
    public decimal Credit { get; set; } // فاتورة شراء جديدة (زيادة المديونية)
    public decimal BalanceAfter { get; set; }
    public string? Notes { get; set; }
}
