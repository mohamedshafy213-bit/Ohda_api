using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Service_API.Services;

public sealed class BranchClock : IBranchClock
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);
    private readonly RepositoryContext _context;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _timeProvider;

    public BranchClock(RepositoryContext context, IMemoryCache? cache = null, TimeProvider? timeProvider = null)
    {
        _context = context;
        _cache = cache ?? new MemoryCache(new MemoryCacheOptions());
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public async Task<DateTime> GetLocalNowAsync(int branchId, CancellationToken cancellationToken = default)
    {
        var timeZone = await GetTimeZoneAsync(branchId, cancellationToken);
        return TimeZoneInfo.ConvertTimeFromUtc(UtcNow, timeZone);
    }

    public async Task<DateTime> GetLocalTodayAsync(int branchId, CancellationToken cancellationToken = default)
        => (await GetLocalNowAsync(branchId, cancellationToken)).Date;

    public async Task<DateTime> ToLocalAsync(int branchId, DateTime utcDateTime, CancellationToken cancellationToken = default)
    {
        var timeZone = await GetTimeZoneAsync(branchId, cancellationToken);
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc), timeZone);
    }

    public async Task<DateTime> ToUtcAsync(int branchId, DateTime localDateTime, CancellationToken cancellationToken = default)
    {
        if (localDateTime.Kind == DateTimeKind.Utc)
            return localDateTime;

        var timeZone = await GetTimeZoneAsync(branchId, cancellationToken);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified), timeZone);
    }

    private async Task<TimeZoneInfo> GetTimeZoneAsync(int branchId, CancellationToken cancellationToken)
    {
        var cacheKey = $"branch-time-zone:{branchId}";
        if (_cache.TryGetValue(cacheKey, out TimeZoneInfo? cached) && cached != null)
            return cached;

        var configuredTimeZone = await _context.Branches
            .AsNoTracking()
            .Where(branch => branch.Id == branchId)
            .Select(branch => branch.TimeZone)
            .FirstOrDefaultAsync(cancellationToken);

        var timeZoneId = string.IsNullOrWhiteSpace(configuredTimeZone)
            ? "Africa/Cairo"
            : configuredTimeZone.Trim();

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        _cache.Set(cacheKey, timeZone, CacheDuration);
        return timeZone;
    }
}
