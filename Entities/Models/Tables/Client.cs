using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class Client : TenantBaseTable
{
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? NationalId { get; set; }
    public string? CarPlate { get; set; }
    public string? CarModel { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public decimal CurrentBalance { get; set; } = 0; // > 0: مدين (عليه للمركز)، < 0: دائن (له رصيد)
}
