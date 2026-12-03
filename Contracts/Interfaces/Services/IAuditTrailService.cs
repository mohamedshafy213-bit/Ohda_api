namespace Contracts.Interfaces.Services;

public interface IAuditTrailService
{
    void Record(
        int branchId,
        string action,
        string? reason,
        object? before,
        object? after,
        string? approval,
        string? userId,
        string? userName,
        string? ipAddress);
}
