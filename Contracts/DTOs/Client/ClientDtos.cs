using Contracts.BaseDtos;
using Entities.Models.Enums;

namespace Contracts.DTOs.Client;

public class ClientDto : BaseDto
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? NationalId { get; set; }
    public string? CarPlate { get; set; }
    public string? CarModel { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public decimal CurrentBalance { get; set; }
    public string BalanceStatus => CurrentBalance switch
    {
        > 0 => $"مدين بمبلغ {CurrentBalance:N2} ج.م",
        < 0 => $"دائن / له رصيد {Math.Abs(CurrentBalance):N2} ج.م",
        _ => "مسدد بالكامل"
    };
    public DateTime? InsertDate { get; set; }
}

public class ClientCreateDto
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? NationalId { get; set; }
    public string? CarPlate { get; set; }
    public string? CarModel { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public decimal InitialBalance { get; set; } = 0;
}

public class ClientUpdateDto
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? NationalId { get; set; }
    public string? CarPlate { get; set; }
    public string? CarModel { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
}

public class ClientPaymentCreateDto
{
    public int ClientId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public int? FinancialAccountId { get; set; }
    public int? JobCardId { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}

public class ClientStatementItemDto
{
    public DateTime Date { get; set; }
    public string Type { get; set; } = string.Empty; // فاتورة مبيعات / سداد نقدي / مرتجع مبيعات
    public string Reference { get; set; } = string.Empty;
    public decimal Debit { get; set; } // زيادة في المديونية
    public decimal Credit { get; set; } // سداد / تخفيض مديونية
    public decimal BalanceAfter { get; set; }
    public string? Notes { get; set; }
}
