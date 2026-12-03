using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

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
