namespace Contracts.Interfaces.Services;

public interface IBranchClock
{
    DateTime UtcNow { get; }
    Task<DateTime> GetLocalNowAsync(int branchId, CancellationToken cancellationToken = default);
    Task<DateTime> GetLocalTodayAsync(int branchId, CancellationToken cancellationToken = default);
    Task<DateTime> ToLocalAsync(int branchId, DateTime utcDateTime, CancellationToken cancellationToken = default);
    Task<DateTime> ToUtcAsync(int branchId, DateTime localDateTime, CancellationToken cancellationToken = default);
}
