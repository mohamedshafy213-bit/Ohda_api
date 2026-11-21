using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

[Table("working_hours_configs")]
public class WorkingHoursConfig : TenantBaseTable
{
    [Required]
    [Column("day_of_week")]
    public int DayOfWeek { get; set; } // 0 = Sunday, 1 = Monday, ..., 6 = Saturday

    [Required]
    [MaxLength(50)]
    [Column("day_name")]
    public string DayName { get; set; } = string.Empty;

    [Column("is_working_day")]
    public bool IsWorkingDay { get; set; } = true;

    [Required]
    [Column("open_time")]
    public TimeSpan OpenTime { get; set; } = new TimeSpan(9, 0, 0);

    [Required]
    [Column("close_time")]
    public TimeSpan CloseTime { get; set; } = new TimeSpan(21, 0, 0);

    [Column("lunch_break_start")]
    public TimeSpan? LunchBreakStart { get; set; }

    [Column("lunch_break_end")]
    public TimeSpan? LunchBreakEnd { get; set; }

    [Column("slot_duration_minutes")]
    public int SlotDurationMinutes { get; set; } = 30;
}
