using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Service_API.Services;

namespace Service_API.Filters;

[AttributeUsage(AttributeTargets.Method)]
public sealed class PostingGateAttribute : TypeFilterAttribute
{
    public PostingGateAttribute(bool requiresDrawer = true) : base(typeof(PostingGateFilter))
    {
        Arguments = [requiresDrawer];
    }
}

public sealed class PostingGateFilter(
    IBranchOperationsService operations,
    RepositoryContext repositoryContext,
    bool requiresDrawer) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var branchId = ResolveBranch(context.HttpContext, repositoryContext);
        if (branchId <= 0)
        {
            context.Result = new ForbidResult();
            return;
        }

        var requestedBusinessDate = context.HttpContext.Request.Headers["X-Business-Date"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(requestedBusinessDate))
        {
            if (!DateTime.TryParseExact(requestedBusinessDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var parsedDate))
            {
                context.Result = new BadRequestObjectResult(new { code = "INVALID_BUSINESS_DATE", message = "صيغة تاريخ العمل غير صالحة." });
                return;
            }

            var localToday = await new BranchClock(repositoryContext).GetLocalTodayAsync(branchId, context.HttpContext.RequestAborted);
            var isLockedMonth = await repositoryContext.MonthClosings.AnyAsync(item => item.BranchId == branchId
                && !item.IsDeleted && item.IsLocked && item.Month == parsedDate.Month && item.Year == parsedDate.Year,
                context.HttpContext.RequestAborted);
            var drawerMatches = await repositoryContext.DailyClosings.AnyAsync(item => item.BranchId == branchId
                && !item.IsDeleted && item.Status == Entities.Models.Enums.CashDrawerStatus.Open
                && item.ClosingDate.Date == parsedDate.Date, context.HttpContext.RequestAborted);

            if (parsedDate.Date > localToday || isLockedMonth || !drawerMatches)
            {
                context.Result = new ConflictObjectResult(new
                {
                    code = isLockedMonth ? "MONTH_ENDED" : "BUSINESS_DATE_NOT_OPEN",
                    message = isLockedMonth
                        ? "لا يمكن تسجيل عمل في شهر مقفل. أعد فتح الشهر أولاً."
                        : "تاريخ العمل المحدد لا يطابق يومية مفتوحة لهذا الفرع."
                });
                return;
            }
        }

        var failure = await operations.CheckPostingGateAsync(branchId, requiresDrawer, context.HttpContext.RequestAborted);
        if (failure == null)
        {
            await next();
            return;
        }

        context.Result = new ConflictObjectResult(new
        {
            code = failure.Code,
            message = failure.Message,
            redirectTo = failure.RedirectTo
        });
    }

    private static int ResolveBranch(HttpContext context, RepositoryContext repositoryContext)
    {
        if (repositoryContext.CurrentBranchId is > 0)
            return repositoryContext.CurrentBranchId.Value;
        var claim = context.User.FindFirst("branch_id")?.Value
            ?? context.User.FindFirst("BranchId")?.Value
            ?? context.User.FindFirst("branchId")?.Value;
        if (int.TryParse(claim, out var branchId) && branchId > 0)
            return branchId;
        if (int.TryParse(context.Request.Headers["X-Branch-Id"], out branchId) && branchId > 0)
            return branchId;
        return 0;
    }
}
