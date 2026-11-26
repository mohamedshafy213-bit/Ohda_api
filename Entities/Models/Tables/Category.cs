using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class Category : TenantBaseTable
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? ParentCategoryId { get; set; }
    public int? ExpiryAlertDays { get; set; }
}
