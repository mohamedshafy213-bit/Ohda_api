using System.Security.Claims;

namespace Contracts.Interfaces.Services;

public interface IManagerOverrideService
{
    ManagerOverrideDecision Evaluate(ClaimsPrincipal user, string? reason);
}

public sealed record ManagerOverrideDecision(
    bool IsApproved,
    string? Approval,
    string? ApprovedByUserId,
    string? ApprovedByUserName);
