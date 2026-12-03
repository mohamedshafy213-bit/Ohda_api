using System.Security.Claims;
using Contracts.Interfaces.Services;

namespace Service_API.Services;

public sealed class ManagerOverrideService : IManagerOverrideService
{
    public ManagerOverrideDecision Evaluate(ClaimsPrincipal user, string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return new ManagerOverrideDecision(false, null, null, null);

        var isApprover = user.IsInRole("Admin")
            || user.IsInRole("SuperAdmin")
            || user.IsInRole("Manager");

        if (!isApprover)
            return new ManagerOverrideDecision(false, null, null, null);

        return new ManagerOverrideDecision(
            true,
            reason.Trim(),
            user.FindFirstValue(ClaimTypes.NameIdentifier),
            user.Identity?.Name);
    }
}
