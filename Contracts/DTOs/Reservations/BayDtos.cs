namespace Contracts.DTOs.Reservations;

public class BayDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? BayTypeLookupId { get; set; }
    public string? BayTypeName { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 1;
    public string? Notes { get; set; }
    public int ActiveBookingsCount { get; set; }
}

public class CreateBayDto
{
    public string Name { get; set; } = string.Empty;
    public int? BayTypeLookupId { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 1;
    public string? Notes { get; set; }
}

public class UpdateBayDto
{
    public string Name { get; set; } = string.Empty;
    public int? BayTypeLookupId { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 1;
    public string? Notes { get; set; }
}
