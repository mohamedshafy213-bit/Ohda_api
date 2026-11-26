using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class ClientTag : TenantBaseTable
{
    public int ClientId { get; set; }
    public Client? Client { get; set; }

    public string? TagName { get; set; } = string.Empty;

    public int TagLookupValueId { get; set; }
    public LookupValue? TagLookupValue { get; set; }
}
