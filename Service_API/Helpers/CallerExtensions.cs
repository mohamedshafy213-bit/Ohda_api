using System.Security.Claims;

namespace Service_API.Helpers;

/// <summary>Who is calling, read only from the signed token (never from headers, query or body).</summary>
public static class CallerExtensions
{
    public static bool IsSuperAdmin(this ClaimsPrincipal user) => user.IsInRole("SuperAdmin");

    /// <summary>The caller's own branch, or null when the account has none.</summary>
    public static int? OwnBranchId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirst("branch_id")?.Value ?? user.FindFirst("BranchId")?.Value, out var id) && id > 0 ? id : null;

    public static long UserId(this ClaimsPrincipal user) =>
        long.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;
}
