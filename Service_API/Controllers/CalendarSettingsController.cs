using System.Security.Claims;
using Contracts.DTOs.Reservations;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class CalendarSettingsController : ControllerBase
{
    private readonly RepositoryContext _context;

    public CalendarSettingsController(RepositoryContext context)
    {
        _context = context;
    }

    private int GetUserBranchId()
    {
        if (_context.CurrentBranchId is > 0)
            return _context.CurrentBranchId.Value;
        var branchClaim = User.FindFirst("BranchId")?.Value
            ?? User.FindFirst("branch_id")?.Value
            ?? User.FindFirst("branchId")?.Value;
        if (!string.IsNullOrEmpty(branchClaim) && int.TryParse(branchClaim, out int branchId) && branchId > 0)
            return branchId;
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var header) && int.TryParse(header, out var headerBranchId) && headerBranchId > 0)
            return headerBranchId;
        return 1;
    }

    // ==========================================
    // 1. Working Hours
    // ==========================================

    [HttpGet("working-hours")]
    public async Task<IActionResult> GetWorkingHours()
    {
        var branchId = GetUserBranchId();
        var configs = await _context.WorkingHoursConfigs
            .Where(w => w.BranchId == branchId && !w.IsDeleted)
            .OrderBy(w => w.DayOfWeek)
            .ToListAsync();

        if (!configs.Any())
        {
            // Seed defaults for this branch if missing
            var dayNames = new[] { "الأحد", "الإثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };
            for (int i = 0; i < 7; i++)
            {
                configs.Add(new WorkingHoursConfig
                {
                    DayOfWeek = i,
                    DayName = dayNames[i],
                    IsWorkingDay = i != 0, // Sunday off by default
                    OpenTime = new TimeSpan(9, 0, 0),
                    CloseTime = new TimeSpan(21, 0, 0),
                    SlotDurationMinutes = 30,
                    BranchId = branchId,
                    InsertDate = DateTime.UtcNow
                });
            }
            await _context.WorkingHoursConfigs.AddRangeAsync(configs);
            await _context.SaveChangesAsync();
        }

        var list = configs.Select(w => new WorkingHoursConfigDto
        {
            Id = w.Id,
            DayOfWeek = w.DayOfWeek,
            DayName = w.DayName,
            IsWorkingDay = w.IsWorkingDay,
            OpenTime = w.OpenTime.ToString(@"hh\:mm"),
            CloseTime = w.CloseTime.ToString(@"hh\:mm"),
            LunchBreakStart = w.LunchBreakStart?.ToString(@"hh\:mm"),
            LunchBreakEnd = w.LunchBreakEnd?.ToString(@"hh\:mm"),
            SlotDurationMinutes = w.SlotDurationMinutes
        }).ToList();

        return Ok(new ListOfObjectsResponseModel<WorkingHoursConfigDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب إعدادات مواعيد وساعات العمل بنجاح",
            Objects = list
        });
    }

    [HttpPut("working-hours")]
    public async Task<IActionResult> UpdateWorkingHours([FromBody] UpdateWorkingHoursDto dto)
    {
        var branchId = GetUserBranchId();
        var userCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

        foreach (var dayDto in dto.Days)
        {
            if (dayDto.DayOfWeek < 0 || dayDto.DayOfWeek > 6)
                continue;

            var config = dayDto.Id > 0
                ? await _context.WorkingHoursConfigs.FirstOrDefaultAsync(w => w.Id == dayDto.Id && w.BranchId == branchId && !w.IsDeleted)
                : await _context.WorkingHoursConfigs.FirstOrDefaultAsync(w => w.DayOfWeek == dayDto.DayOfWeek && w.BranchId == branchId && !w.IsDeleted);
            config ??= await _context.WorkingHoursConfigs.FirstOrDefaultAsync(w => w.DayOfWeek == dayDto.DayOfWeek && w.BranchId == branchId && !w.IsDeleted);

            if (config == null)
            {
                config = new WorkingHoursConfig
                {
                    BranchId = branchId,
                    DayOfWeek = dayDto.DayOfWeek,
                    DayName = dayDto.DayName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.WorkingHoursConfigs.AddAsync(config);
            }

            config.DayName = string.IsNullOrWhiteSpace(dayDto.DayName) ? config.DayName : dayDto.DayName;
            config.IsWorkingDay = dayDto.IsWorkingDay;
            if (TimeSpan.TryParse(dayDto.OpenTime, out var openTime))
                config.OpenTime = openTime;
            if (TimeSpan.TryParse(dayDto.CloseTime, out var closeTime))
                config.CloseTime = closeTime;

            config.LunchBreakStart = !string.IsNullOrEmpty(dayDto.LunchBreakStart) && TimeSpan.TryParse(dayDto.LunchBreakStart, out var lStart)
                ? lStart : null;
            config.LunchBreakEnd = !string.IsNullOrEmpty(dayDto.LunchBreakEnd) && TimeSpan.TryParse(dayDto.LunchBreakEnd, out var lEnd)
                ? lEnd : null;
            config.SlotDurationMinutes = dayDto.SlotDurationMinutes > 0 ? dayDto.SlotDurationMinutes : 30;
            config.LastUpdate = DateTime.UtcNow;
            config.UpdateUserCode = userCode;
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حفظ مواعيد وساعات العمل بنجاح."
        });
    }

    // ==========================================
    // 2. Holidays
    // ==========================================

    [HttpGet("holidays")]
    public async Task<IActionResult> GetHolidays([FromQuery] int? year = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.HolidayDates.Where(h => h.BranchId == branchId && !h.IsDeleted);

        if (year.HasValue)
            query = query.Where(h => h.HolidayDateValue.Year == year.Value || h.IsRecurring);

        var list = await query
            .OrderBy(h => h.HolidayDateValue)
            .Select(h => new HolidayDateDto
            {
                Id = h.Id,
                HolidayDateValue = h.HolidayDateValue,
                Name = h.Name,
                IsRecurring = h.IsRecurring,
                Notes = h.Notes
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<HolidayDateDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب قائمة العطلات والإجازات الرسمية بنجاح",
            Objects = list
        });
    }

    [HttpPost("holidays")]
    public async Task<IActionResult> CreateHoliday([FromBody] CreateHolidayDateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم العطلة مطلوب." });

        var branchId = GetUserBranchId();
        var holiday = new HolidayDate
        {
            HolidayDateValue = DateTime.SpecifyKind(dto.HolidayDateValue.Date, DateTimeKind.Utc),
            Name = dto.Name.Trim(),
            IsRecurring = dto.IsRecurring,
            Notes = dto.Notes,
            BranchId = branchId,
            InsertDate = DateTime.UtcNow,
            InsertUserCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin"
        };

        await _context.HolidayDates.AddAsync(holiday);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تمت إضافة العطلة بنجاح."
        });
    }

    [HttpDelete("holidays/{id}")]
    public async Task<IActionResult> DeleteHoliday([FromRoute] int id)
    {
        var branchId = GetUserBranchId();
        var holiday = await _context.HolidayDates
            .FirstOrDefaultAsync(h => h.Id == id && h.BranchId == branchId && !h.IsDeleted);

        if (holiday == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العطلة غير موجودة." });

        holiday.IsDeleted = true;
        holiday.DeleteDate = DateTime.UtcNow;
        holiday.DeleteUserCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف العطلة بنجاح."
        });
    }
}
