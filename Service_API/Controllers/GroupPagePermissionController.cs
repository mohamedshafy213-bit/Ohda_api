using Contracts.DTOs.GroupPagePermission;
using Contracts.DTOs.Page;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.BaseControllers;
using Service_API.Helpers;
using System.Security.Claims;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class GroupPagePermissionController : BaseController<GroupPagePermission, GroupPagePermissionDto, GrantGroupPermissionDto, GroupPagePermissionUpdateDto>
{
    private readonly IRepositoryWrapper _repositoryWrapper;
    private readonly RepositoryContext _context;

    public GroupPagePermissionController(IRepositoryWrapper repositoryWrapper, RepositoryContext context)
    {
        _context = context;
        _repositoryWrapper = repositoryWrapper;
        _repository = repositoryWrapper.GroupPagePermissions;
    }

    // Accounts and groups are managed by SuperAdmin, or by a branch Admin inside their own branch.
    private const string Managers = "SuperAdmin,Admin";

    private async Task<bool> CanManage(int groupId) =>
        User.IsSuperAdmin() || (User.OwnBranchId() is { } branchId && await _context.UserGroups.IgnoreQueryFilters()
            .AnyAsync(g => g.Id == groupId && g.BranchId == branchId && !g.IsDeleted));

    private NotFoundObjectResult TargetNotFound() =>
        NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مجموعة الصلاحيات غير موجودة" });

    [HttpGet]
    [Authorize(Roles = Managers)]
    public override Task<IActionResult> GetAll([FromQuery] int? pageNumber = null, [FromQuery] int? pageSize = null) =>
        base.GetAll(pageNumber, pageSize);

    /// <summary>Not endpoints. The inherited generic writes do not check whose permission it is; use grant and revoke.</summary>
    [NonAction]
    public override Task<IActionResult> Create(GrantGroupPermissionDto createDto) => Task.FromResult<IActionResult>(NotFound());

    [NonAction]
    public override Task<IActionResult> Update(string id, GroupPagePermissionUpdateDto updateDto) => Task.FromResult<IActionResult>(NotFound());

    [NonAction]
    public override Task<IActionResult> Delete(string id) => Task.FromResult<IActionResult>(NotFound());

    [HttpGet("group/{groupId}")]
    [Authorize(Roles = Managers)]
    public async Task<IActionResult> GetAllowedPagesForGroup([FromRoute] int groupId)
    {
        if (!await CanManage(groupId)) return TargetNotFound();

        var allowedPages = await _repositoryWrapper.GroupPagePermissions.GetAllowedPagesForGroupAsync(groupId);

        return Ok(new SingleObjectResponseModel<List<PageDto>>
        {
            IsDone = true,
            ReturnMessage = $"Allowed pages retrieved successfully for group ID: {groupId}",
            SingleObject = allowedPages
        });
    }

    [HttpPost("grant")]
    [Authorize(Roles = Managers)]
    public async Task<IActionResult> GrantPermission([FromBody] GrantGroupPermissionDto grantDto)
    {
        if (!await CanManage(grantDto.UserGroupId)) return TargetNotFound();

        long grantedByUserId = GetCurrentUserId();

        var success = await _repositoryWrapper.GroupPagePermissions.GrantPermissionAsync(
            grantDto.UserGroupId,
            grantDto.PageId,
            grantedByUserId
        );

        if (!success)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "Failed to grant permission. Verify if Group and Page exist."
            });
        }

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "Page permission granted to group successfully."
        });
    }

    [HttpDelete("revoke/{groupId}/{pageId}")]
    [Authorize(Roles = Managers)]
    public async Task<IActionResult> RevokePermission([FromRoute] int groupId, [FromRoute] int pageId)
    {
        if (!await CanManage(groupId)) return TargetNotFound();

        var success = await _repositoryWrapper.GroupPagePermissions.RevokePermissionAsync(groupId, pageId);

        if (!success)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "Failed to revoke permission. Permission record not found."
            });
        }

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "Page permission revoked from group successfully."
        });
    }

    [HttpPost("grant-all/{groupId}")]
    [Authorize(Roles = Managers)]
    public async Task<IActionResult> GrantAllPages([FromRoute] int groupId)
    {
        if (!await CanManage(groupId)) return TargetNotFound();

        long grantedByUserId = GetCurrentUserId();
        await _repositoryWrapper.GroupPagePermissions.GrantAllPagesToGroupAsync(groupId, grantedByUserId);

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "All active pages granted to group successfully."
        });
    }

    private long GetCurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)
                 ?? User.FindFirst("sub")
                 ?? User.FindFirst("id")
                 ?? User.FindFirst("nameid");

        if (claim != null && long.TryParse(claim.Value, out long userId) && userId > 0)
        {
            return userId;
        }

        return 1;
    }
}
