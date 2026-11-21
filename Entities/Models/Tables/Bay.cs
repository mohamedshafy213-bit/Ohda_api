using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

[Table("bays")]
public class Bay : TenantBaseTable
{
    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Column("bay_type_lookup_id")]
    public int? BayTypeLookupId { get; set; }

    [ForeignKey(nameof(BayTypeLookupId))]
    public virtual LookupValue? BayTypeLookup { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("sort_order")]
    public int SortOrder { get; set; } = 1;

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }

    public virtual ICollection<Booking> Bookings { get; set; } = new List<Booking>();
}
