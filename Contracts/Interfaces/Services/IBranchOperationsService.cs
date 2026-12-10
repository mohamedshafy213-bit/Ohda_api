namespace Contracts.Interfaces.Services;

public sealed record BranchOperationsStatus(
    bool MonthOpen,
    DateTime? MonthStart,
    DateTime? MonthEnd,
    bool DrawerOpenToday,
    bool PreviousDrawerOpen,
    string? NextRequired,
    bool AllowOvernightShifts,
    DateTime Today,
    bool HasPreviousClosedDrawer,
    decimal SuggestedOpeningCash,
    DateTime ActiveBusinessDate = default,
    bool IsBackdatedActive = false);

public sealed record PostingGateFailure(string Code, string Message, string RedirectTo);

public interface IBranchOperationsService
{
    Task<BranchOperationsStatus> GetStatusAsync(int branchId, CancellationToken cancellationToken = default);
    Task<PostingGateFailure?> CheckPostingGateAsync(int branchId, bool requiresDrawer, CancellationToken cancellationToken = default);
    void Invalidate(int branchId);
    Task InitializeLegacyPeriodsAsync(CancellationToken cancellationToken = default);
}
