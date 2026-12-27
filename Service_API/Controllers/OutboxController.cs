using Microsoft.AspNetCore.Authorization;
using Contracts.DTOs.Outbox;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous] // every action checks the API key or the login itself
public class OutboxController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IConfiguration _config;
    private const string DefaultApiKey = "OhdaOutboxSecretKey2026";

    public OutboxController(RepositoryContext context, IConfiguration config)
    {
        _context = context;
        _config = config;
    }

    private bool IsAuthorized()
    {
        // 1. Check API Key header
        if (Request.Headers.TryGetValue("X-Outbox-Api-Key", out var headerKey))
        {
            var configuredKey = _config["Outbox:ApiKey"] ?? DefaultApiKey;
            if (string.Equals(headerKey, configuredKey, StringComparison.Ordinal))
                return true;
        }

        // 2. Check JWT Identity
        if (User.Identity?.IsAuthenticated == true)
            return true;

        return false;
    }

    [HttpGet("pending")]
    public async Task<IActionResult> GetPendingEvents([FromQuery] int limit = 50, [FromQuery] int? branchId = null)
    {
        if (!IsAuthorized())
            return Unauthorized(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "غير مصرح. يرجى توفير مفتاح API في ترويسة X-Outbox-Api-Key أو رمز الدخول." });

        var query = _context.OutboxEvents
            .Where(e => !e.IsDeleted && e.Status == "Pending");

        if (branchId.HasValue && branchId.Value > 0)
            query = query.Where(e => e.BranchId == branchId.Value);

        var events = await query
            .OrderBy(e => e.InsertDate)
            .Take(Math.Min(limit, 200))
            .Select(e => new OutboxEventDto
            {
                Id = e.Id,
                EventType = e.EventType,
                PayloadJson = e.PayloadJson,
                Status = e.Status,
                CreatedAt = e.InsertDate,
                ProcessedAt = e.ProcessedAt,
                ErrorMessage = e.ErrorMessage,
                RetryCount = e.RetryCount,
                BranchId = e.BranchId
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<OutboxEventDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب أحداث الـ Outbox المعلقة بنجاح",
            Objects = events,
            TotalCount = events.Count
        });
    }

    [HttpPost("{id}/processed")]
    public async Task<IActionResult> MarkProcessed([FromRoute] int id)
    {
        if (!IsAuthorized())
            return Unauthorized(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "غير مصرح." });

        var evt = await _context.OutboxEvents.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (evt == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحدث غير موجود." });

        evt.Status = "Processed";
        evt.ProcessedAt = DateTime.UtcNow;
        evt.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم تعيين الحدث #{id} كمعالج (Processed) بنجاح."
        });
    }

    [HttpPost("{id}/failed")]
    public async Task<IActionResult> MarkFailed([FromRoute] int id, [FromBody] MarkProcessedDto dto)
    {
        if (!IsAuthorized())
            return Unauthorized(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "غير مصرح." });

        var evt = await _context.OutboxEvents.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (evt == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحدث غير موجود." });

        evt.Status = "Failed";
        evt.RetryCount += 1;
        evt.ErrorMessage = dto.ErrorMessage;
        evt.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم تسجيل فشل معالجة الحدث #{id} بنجاح."
        });
    }
}
