namespace Contracts.DTOs.Reservations;

public class WorkingHoursConfigDto
{
    public int Id { get; set; }
    public int DayOfWeek { get; set; } // 0..6
    public string DayName { get; set; } = string.Empty;
    public bool IsWorkingDay { get; set; }
    public string OpenTime { get; set; } = "09:00";
    public string CloseTime { get; set; } = "21:00";
    public string? LunchBreakStart { get; set; }
    public string? LunchBreakEnd { get; set; }
    public int SlotDurationMinutes { get; set; } = 30;
}

public class UpdateWorkingHoursDto
{
    public List<WorkingHoursConfigDto> Days { get; set; } = new();
}

public class HolidayDateDto
{
    public int Id { get; set; }
    public DateTime HolidayDateValue { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsRecurring { get; set; }
    public string? Notes { get; set; }
}

public class CreateHolidayDateDto
{
    public DateTime HolidayDateValue { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsRecurring { get; set; }
    public string? Notes { get; set; }
}
