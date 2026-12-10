using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Service_API.Services;

public sealed class BranchOperationsService : IBranchOperationsService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);
    private readonly RepositoryContext _context;
    private readonly IBranchClock _clock;
    private readonly IMemoryCache _cache;

    public BranchOperationsService(RepositoryContext context, IBranchClock clock, IMemoryCache cache)
    {
        _context = context;
        _clock = clock;
        _cache = cache;
    }

    public async Task<BranchOperationsStatus> GetStatusAsync(int branchId, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"branch-operations-status:{branchId}";
        if (_cache.TryGetValue(cacheKey, out BranchOperationsStatus? status) && status != null)
            return status;

        var today = await _clock.GetLocalTodayAsync(branchId, cancellationToken);
        var period = await _context.Periods.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted && item.Status == AccountingPeriodStatus.Open)
            .OrderByDescending(item => item.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        var branchSettings = await _context.Branches.AsNoTracking()
            .Where(branch => branch.Id == branchId)
            .Select(branch => new { branch.AllowOvernightShifts })
            .FirstOrDefaultAsync(cancellationToken);
        var activeBackdatedDrawer = await _context.DailyClosings.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted
                && item.Status == CashDrawerStatus.Open && item.IsBackdatedWorkingDay)
            .OrderByDescending(item => item.ClosingDate)
            .FirstOrDefaultAsync(cancellationToken);
        var drawerToday = activeBackdatedDrawer != null || await _context.DailyClosings.AsNoTracking()
            .AnyAsync(item => item.BranchId == branchId && !item.IsDeleted
                && item.ClosingDate == today && item.Status == CashDrawerStatus.Open, cancellationToken);
        var previousDrawerOpen = activeBackdatedDrawer == null && await _context.DailyClosings.AsNoTracking()
            .AnyAsync(item => item.BranchId == branchId && !item.IsDeleted
                && item.ClosingDate < today && item.Status == CashDrawerStatus.Open && !item.IsBackdatedWorkingDay, cancellationToken);
        var previousClosed = await _context.DailyClosings.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted
                && item.ClosingDate < today && item.Status == CashDrawerStatus.Closed)
            .OrderByDescending(item => item.ClosingDate)
            .Select(item => (decimal?)item.ActualCash)
            .FirstOrDefaultAsync(cancellationToken);

        var effectiveBusinessDate = activeBackdatedDrawer?.ClosingDate.Date ?? today;
        var isBackdatedActive = activeBackdatedDrawer != null;

        var monthOpen = isBackdatedActive || (period != null && period.StartDate.Date <= today);
        var monthEnded = !isBackdatedActive && period != null && today > period.EndDate.Date;
        var required = monthEnded ? "MONTH_ENDED"
            : !monthOpen ? "MONTH_NOT_OPEN"
            : previousDrawerOpen && !(branchSettings?.AllowOvernightShifts ?? false) ? "PREVIOUS_DRAWER_OPEN"
            : !drawerToday ? "DRAWER_NOT_OPEN"
            : null;

        status = new BranchOperationsStatus(
            monthOpen && !monthEnded,
            period?.StartDate.Date,
            period?.EndDate.Date,
            drawerToday,
            previousDrawerOpen,
            required,
            branchSettings?.AllowOvernightShifts ?? false,
            today,
            previousClosed.HasValue,
            previousClosed ?? 0m,
            effectiveBusinessDate,
            isBackdatedActive);
        _cache.Set(cacheKey, status, CacheDuration);
        return status;
    }

    public async Task<PostingGateFailure?> CheckPostingGateAsync(
        int branchId,
        bool requiresDrawer,
        CancellationToken cancellationToken = default)
    {
        var status = await GetStatusAsync(branchId, cancellationToken);
        if (!status.IsBackdatedActive && status.MonthEnd.HasValue && await _clock.GetLocalTodayAsync(branchId, cancellationToken) > status.MonthEnd.Value)
            return new PostingGateFailure("MONTH_ENDED", "انتهى الشهر المفتوح. اغلق الشهر السابق وافتح الشهر الجديد.", "/ohda/month-closing");
        if (!status.MonthOpen)
            return new PostingGateFailure("MONTH_NOT_OPEN", "لا يوجد شهر مفتوح يغطي تاريخ اليوم. افتح الشهر أولاً.", "/ohda/open-month");
        if (status.PreviousDrawerOpen && !status.AllowOvernightShifts)
            return new PostingGateFailure("PREVIOUS_DRAWER_OPEN", "درج اليوم السابق ما زال مفتوحاً. أغلقه أولاً ثم ابدأ يوم العمل.", "/ohda/finance");
        if (requiresDrawer && !status.DrawerOpenToday)
            return new PostingGateFailure("DRAWER_NOT_OPEN", "خزينة اليوم غير مفتوحة. افتح خزينة اليوم قبل تسجيل العملية.", "/ohda/finance");
        return null;
    }

    public void Invalidate(int branchId) => _cache.Remove($"branch-operations-status:{branchId}");

    public async Task InitializeLegacyPeriodsAsync(CancellationToken cancellationToken = default)
    {
        var branches = await _context.Branches.AsNoTracking().Where(branch => !branch.IsDeleted)
            .Select(branch => branch.Id).ToListAsync(cancellationToken);

        foreach (var branchId in branches)
        {
            var today = await _clock.GetLocalTodayAsync(branchId, cancellationToken);
            var existingPeriods = await _context.Periods.IgnoreQueryFilters().AsNoTracking()
                .Where(period => period.BranchId == branchId)
                .Select(period => new { period.Year, period.Month, period.Status, period.IsDeleted })
                .ToListAsync(cancellationToken);
            var periodKeys = existingPeriods
                .Select(period => (period.Year, period.Month))
                .ToHashSet();
            var hasOpenPeriod = existingPeriods.Any(period =>
                !period.IsDeleted && period.Status == AccountingPeriodStatus.Open);

            var history = await _context.MonthClosings.AsNoTracking()
                .Where(closing => closing.BranchId == branchId && !closing.IsDeleted)
                .ToListAsync(cancellationToken);
            foreach (var closing in history
                .GroupBy(item => (item.Year, item.Month))
                .Select(group => group.OrderByDescending(item => item.ClosedAt).First()))
            {
                if (!periodKeys.Add((closing.Year, closing.Month)))
                    continue;

                var start = new DateTime(closing.Year, closing.Month, 1);
                var isOpenPeriod = closing.Year == today.Year && closing.Month == today.Month;
                _context.Periods.Add(new Period
                {
                    BranchId = branchId,
                    Year = closing.Year,
                    Month = closing.Month,
                    StartDate = start,
                    EndDate = start.AddMonths(1).AddDays(-1),
                    Status = isOpenPeriod
                        ? AccountingPeriodStatus.Open
                        : AccountingPeriodStatus.Closed,
                    OpenedAt = closing.ClosedAt,
                    ClosedAt = closing.IsLocked ? closing.ClosedAt : null,
                    ClosedByUserId = closing.ClosedByUserId,
                    ClosedByUserName = closing.ClosedByUserName,
                    OpenedByUserName = closing.ClosedByUserName,
                    InsertDate = _clock.UtcNow
                });
                hasOpenPeriod |= isOpenPeriod;
            }

            if (!hasOpenPeriod)
            {
                if (periodKeys.Add((today.Year, today.Month)))
                {
                    _context.Periods.Add(new Period
                    {
                        BranchId = branchId,
                        Year = today.Year,
                        Month = today.Month,
                        StartDate = new DateTime(today.Year, today.Month, 1),
                        EndDate = new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)),
                        Status = AccountingPeriodStatus.Open,
                        OpenedAt = _clock.UtcNow,
                        OpenedByUserName = "Migration",
                        InsertDate = _clock.UtcNow
                    });
                    hasOpenPeriod = true;
                }
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        foreach (var branchId in branches)
            Invalidate(branchId);
    }
}
