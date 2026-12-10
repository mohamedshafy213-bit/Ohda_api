using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Services;

public static class BusinessDateHelper
{
    public static async Task<(DateTime EffectiveUtcNow, DateTime EffectiveLocalNow, DateTime EffectiveLocalDate, DailyClosing? ActiveDrawer)> ResolveActiveBusinessDateAsync(
        RepositoryContext context,
        IBranchClock clock,
        int branchId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = clock.UtcNow == default ? DateTime.UtcNow : clock.UtcNow;
        var localNow = await clock.ToLocalAsync(branchId, utcNow, cancellationToken);
        if (localNow == default)
            localNow = utcNow.AddHours(2);

        var activeDrawer = await context.DailyClosings
            .Where(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted)
            .OrderByDescending(d => d.IsBackdatedWorkingDay)
            .ThenByDescending(d => d.ClosingDate)
            .ThenByDescending(d => d.OpenedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (activeDrawer != null && activeDrawer.ClosingDate.Date != localNow.Date)
        {
            var effectiveLocal = activeDrawer.ClosingDate.Date.Add(localNow.TimeOfDay);
            var effectiveUtc = await clock.ToUtcAsync(branchId, effectiveLocal, cancellationToken);
            if (effectiveUtc == default)
                effectiveUtc = effectiveLocal.AddHours(-2);
            return (effectiveUtc, effectiveLocal, effectiveLocal.Date, activeDrawer);
        }

        return (utcNow, localNow, localNow.Date, activeDrawer);
    }

    public static async Task<(DateTime DayStartUtc, DateTime DayEndUtc)> GetLocalDayBoundsUtcAsync(
        IBranchClock clock,
        int branchId,
        DateTime localDate,
        CancellationToken cancellationToken = default)
    {
        var startLocal = localDate.Date;
        var endLocal = startLocal.AddDays(1);
        var startUtc = await clock.ToUtcAsync(branchId, startLocal, cancellationToken);
        var endUtc = await clock.ToUtcAsync(branchId, endLocal, cancellationToken);
        if (startUtc == default) startUtc = startLocal.AddHours(-2);
        if (endUtc == default) endUtc = endLocal.AddHours(-2);
        return (startUtc, endUtc.AddTicks(-1));
    }
}
