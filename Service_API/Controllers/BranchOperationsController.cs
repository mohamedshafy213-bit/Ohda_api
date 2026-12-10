using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.Services;
using System.Security.Claims;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/branch-operations")]
public sealed class BranchOperationsController(
    RepositoryContext context,
    IBranchClock clock,
    IBranchOperationsService operations,
    IAuditTrailService auditTrail) : ControllerBase
{
    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(CancellationToken cancellationToken)
    {
        var branchId = ResolveBranchId();
        if (branchId <= 0) return Forbid();
        return Ok(await operations.GetStatusAsync(branchId, cancellationToken));
    }

    [HttpPost("periods/open")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> OpenPeriod([FromBody] OpenPeriodRequest request, CancellationToken cancellationToken)
    {
        var branchId = ResolveBranchId();
        if (branchId <= 0) return Forbid();
        var today = await clock.GetLocalTodayAsync(branchId, cancellationToken);
        var startDate = (request.StartDate ?? today).Date;
        var year = request.Year ?? startDate.Year;
        var month = request.Month ?? startDate.Month;

        if (month is < 1 or > 12 || year < 2000 || year > 9999
            || startDate.Year != year || startDate.Month != month || startDate > today)
            return BadRequest(new { message = "تاريخ بداية الشهر غير صالح؛ يجب أن يكون اليوم أو تاريخاً سابقاً داخل الشهر المحدد." });

        var existingOpen = await context.Periods
            .FirstOrDefaultAsync(period => period.BranchId == branchId && !period.IsDeleted
                && period.Status == AccountingPeriodStatus.Open, cancellationToken);
        if (existingOpen != null)
        {
            var ended = today > existingOpen.EndDate.Date;
            return Conflict(new
            {
                code = ended ? "MONTH_ENDED" : "MONTH_NOT_OPEN",
                message = ended ? "اغلق الشهر السابق وافتح الشهر الجديد." : "يوجد شهر مفتوح بالفعل لهذا الفرع.",
                redirectTo = "/ohda/month-closing"
            });
        }

        if (await context.Periods.AnyAsync(
            period => period.BranchId == branchId && !period.IsDeleted
                && period.Year == year && period.Month == month,
            cancellationToken))
            return Conflict(new { message = "هذا الشهر مسجل مسبقاً. أعد فتحه من إجراءات الإقفال إذا كان مغلقاً." });

        var userName = User.Identity?.Name;
        var userId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed) ? parsed : (long?)null;
        var now = clock.UtcNow;
        var period = new Period
        {
            BranchId = branchId,
            Year = year,
            Month = month,
            StartDate = startDate,
            EndDate = new DateTime(year, month, DateTime.DaysInMonth(year, month)),
            Status = AccountingPeriodStatus.Open,
            OpenedAt = now,
            OpenedByUserId = userId,
            OpenedByUserName = userName,
            InsertDate = now
        };
        context.Periods.Add(period);
        auditTrail.Record(
            branchId,
            "Period.Opened",
            request.Reason,
            null,
            new { period.Year, period.Month, period.StartDate, period.EndDate },
            null,
            userId?.ToString(),
            userName,
            HttpContext.Connection.RemoteIpAddress?.ToString());
        await context.SaveChangesAsync(cancellationToken);
        operations.Invalidate(branchId);
        return Ok(new { period.Id, period.Year, period.Month, period.StartDate, period.EndDate, message = "تم فتح الشهر." });
    }

    private int ResolveBranchId()
    {
        if (context.CurrentBranchId is > 0)
            return context.CurrentBranchId.Value;
        var claim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        if (int.TryParse(claim, out var fromClaim) && fromClaim > 0)
            return fromClaim;
        if (int.TryParse(Request.Headers["X-Branch-Id"], out var fromHeader) && fromHeader > 0)
            return fromHeader;
        return 0;
    }

    public sealed record OpenPeriodRequest(int? Year, int? Month, DateTime? StartDate, string? Reason);
}
