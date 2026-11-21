namespace Contracts.DTOs.Lookups;

public class LookupTypeDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    public int ValuesCount { get; set; }
    public List<LookupValueDto> Values { get; set; } = new();
}

public class LookupTypeCreateDto
{
    public string Code { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class LookupValueDto
{
    public int Id { get; set; }
    public int LookupTypeId { get; set; }
    public string LookupTypeCode { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string LabelAr { get; set; } = string.Empty;
    public string? LabelEn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public bool IsDefault { get; set; }
    public string? ColorCode { get; set; }
}

public class LookupValueCreateDto
{
    public int? LookupTypeId { get; set; }
    public string? LookupTypeCode { get; set; }
    public string Value { get; set; } = string.Empty;
    public string LabelAr { get; set; } = string.Empty;
    public string? LabelEn { get; set; }
    public int SortOrder { get; set; } = 0;
    public bool IsActive { get; set; } = true;
    public bool IsDefault { get; set; } = false;
    public string? ColorCode { get; set; }
}

public class LookupValueUpdateDto
{
    public string Value { get; set; } = string.Empty;
    public string LabelAr { get; set; } = string.Empty;
    public string? LabelEn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public bool IsDefault { get; set; }
    public string? ColorCode { get; set; }
}
