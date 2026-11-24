using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class LookupType : TenantBaseTable
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsSystem { get; set; } = true;

    public ICollection<LookupValue> Values { get; set; } = new List<LookupValue>();
}
