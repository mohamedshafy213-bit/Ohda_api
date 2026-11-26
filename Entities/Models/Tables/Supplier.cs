using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class Supplier : TenantBaseTable
{
    public string CompanyName { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? TaxNumber { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public decimal CurrentBalance { get; set; } = 0; // > 0: علينا له، < 0: لنا عنده
    public decimal OpeningBalance { get; set; } = 0;
    public bool IsOpeningBalanceLocked { get; set; } = false;
}
