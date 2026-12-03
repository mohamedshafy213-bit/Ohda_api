using System.Text.Json;
using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Entities.Models.Tables;

namespace Service_API.Services;

public sealed class AuditTrailService : IAuditTrailService
{
    private readonly RepositoryContext _context;
    private readonly IBranchClock _clock;

    public AuditTrailService(RepositoryContext context, IBranchClock clock)
    {
        _context = context;
        _clock = clock;
    }

    public void Record(
        int branchId,
        string action,
        string? reason,
        object? before,
        object? after,
        string? approval,
        string? userId,
        string? userName,
        string? ipAddress)
    {
        var details = JsonSerializer.Serialize(new
        {
            before,
            after,
            approval
        });

        var now = _clock.UtcNow;
        _context.PlatformAuditLogs.Add(new PlatformAuditLog
        {
            BranchId = branchId,
            Action = action,
            Reason = reason,
            Details = details,
            UserId = long.TryParse(userId, out var parsedUserId) ? parsedUserId : null,
            IpAddress = ipAddress,
            Timestamp = now,
            InsertDate = now
        });
    }
}
