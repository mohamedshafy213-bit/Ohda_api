using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

[Table("holiday_dates")]
public class HolidayDate : TenantBaseTable
{
    [Required]
    [Column("holiday_date")]
    public DateTime HolidayDateValue { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Column("is_recurring")]
    public bool IsRecurring { get; set; } = false;

    [MaxLength(500)]
    [Column("notes")]
    public string? Notes { get; set; }
}
