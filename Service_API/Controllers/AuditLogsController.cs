using Entities.Models.Databases;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize(Roles = "Admin,SuperAdmin,Manager")]
[ApiController]
[Route("api/audit-logs")]
public sealed class AuditLogsController(RepositoryContext context) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] long? userId = null,
        [FromQuery] string? action = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var branchId = context.CurrentBranchId;
        if (branchId is null or <= 0)
        {
            var branchHeader = Request.Headers["X-Branch-Id"].FirstOrDefault();
            var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
            if (!int.TryParse(branchHeader ?? branchClaim, out var parsedBranch) || parsedBranch <= 0)
                return Forbid();
            branchId = parsedBranch;
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var query = context.PlatformAuditLogs.AsNoTracking()
            .Where(log => log.BranchId == branchId);
        if (from.HasValue) query = query.Where(log => log.Timestamp >= from.Value.Date);
        if (to.HasValue) query = query.Where(log => log.Timestamp < to.Value.Date.AddDays(1));
        if (userId.HasValue) query = query.Where(log => log.UserId == userId.Value);
        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(log => log.Action == action);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(log => (log.Reason != null && log.Reason.Contains(term))
                || (log.Details != null && log.Details.Contains(term))
                || (log.User != null && ((log.User.PersonName ?? "").Contains(term) || (log.User.Username ?? "").Contains(term))));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var objects = await query.OrderByDescending(log => log.Timestamp).ThenByDescending(log => log.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(log => new
            {
                log.Id,
                log.Action,
                log.Reason,
                log.Details,
                log.UserId,
                userName = log.User == null ? null : log.User.PersonName,
                log.Timestamp,
                log.IpAddress
            }).ToListAsync(cancellationToken);

        return Ok(new
        {
            isDone = true,
            objects,
            totalCount,
            page,
            pageSize,
            totalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
        });
    }
}
