using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class LookupValue : TenantBaseTable
{
    public int LookupTypeId { get; set; }
    public LookupType? LookupType { get; set; }

    public string Value { get; set; } = string.Empty;
    public string LabelAr { get; set; } = string.Empty;
    public string? LabelEn { get; set; }
    public int SortOrder { get; set; } = 0;
    public bool IsActive { get; set; } = true;
    public bool IsDefault { get; set; } = false;
    public string? ColorCode { get; set; }
}
