using Contracts.DTOs.Page;
using Contracts.DTOs.UserPagePermission;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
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
public class UserPagePermissionController : BaseController<UserPagePermission, UserPagePermissionDto, GrantPermissionDto, UserPagePermissionUpdateDto>
{
    private readonly IRepositoryWrapper _repositoryWrapper;
    private readonly RepositoryContext _context;

    public UserPagePermissionController(IRepositoryWrapper repositoryWrapper, RepositoryContext context)
    {
        _context = context;
        _repositoryWrapper = repositoryWrapper;
        _repository = repositoryWrapper.UserPagePermissions;
    }

    // Accounts and groups are managed by SuperAdmin, or by a branch Admin inside their own branch.
    private const string Managers = "SuperAdmin,Admin";

    private async Task<bool> CanManage(long userId) =>
        User.IsSuperAdmin() || (User.OwnBranchId() is { } branchId && await _context.Users.IgnoreQueryFilters()
            .AnyAsync(u => u.Id == userId && u.BranchId == branchId && u.Role != UserRole.SuperAdmin && !u.IsDeleted));

    private NotFoundObjectResult TargetNotFound() =>
        NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المستخدم غير موجود" });

    [HttpGet]
    [Authorize(Roles = Managers)]
    public override Task<IActionResult> GetAll([FromQuery] int? pageNumber = null, [FromQuery] int? pageSize = null) =>
        base.GetAll(pageNumber, pageSize);

    /// <summary>Not endpoints. The inherited generic writes do not check whose permission it is; use grant and revoke.</summary>
    [NonAction]
    public override Task<IActionResult> Create(GrantPermissionDto createDto) => Task.FromResult<IActionResult>(NotFound());

    [NonAction]
    public override Task<IActionResult> Update(string id, UserPagePermissionUpdateDto updateDto) => Task.FromResult<IActionResult>(NotFound());

    [NonAction]
    public override Task<IActionResult> Delete(string id) => Task.FromResult<IActionResult>(NotFound());

    [HttpGet("my-pages")]
    public async Task<IActionResult> GetMyPages()
    {
        long userId = GetCurrentUserId();
        if (userId <= 0)
        {
            return Unauthorized(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "Invalid user claims."
            });
        }

        var allowedPages = await _repositoryWrapper.UserPagePermissions.GetAllowedPagesForUserAsync(userId);
        return Ok(new SingleObjectResponseModel<List<PageDto>>
        {
            IsDone = true,
            ReturnMessage = "User allowed pages retrieved successfully.",
            SingleObject = allowedPages
        });
    }

    [HttpGet("user/{userId}")]
    [Authorize(Roles = Managers)]
    public async Task<IActionResult> GetUserPages([FromRoute] long userId)
    {
        if (!await CanManage(userId)) return TargetNotFound();

        var allowedPages = await _repositoryWrapper.UserPagePermissions.GetAllowedPagesForUserAsync(userId);
        return Ok(new SingleObjectResponseModel<List<PageDto>>
        {
            IsDone = true,
            ReturnMessage = $"Allowed pages retrieved for user ID {userId}",
            SingleObject = allowedPages
        });
    }

    [HttpPost("grant")]
    [Authorize(Roles = Managers)]
    public async Task<IActionResult> GrantPermission([FromBody] GrantPermissionDto grantDto)
    {
        if (!await CanManage(grantDto.UserId)) return TargetNotFound();

        long adminUserId = GetCurrentUserId();
        bool success = await _repositoryWrapper.UserPagePermissions.GrantPermissionAsync(grantDto.UserId, grantDto.PageId, adminUserId);

        return Ok(new SingleObjectResponseModel
        {
            IsDone = success,
            ReturnMessage = success ? "Page permission granted successfully." : "Failed to grant page permission."
        });
    }

    [HttpDelete("revoke/{userId}/{pageId}")]
    [Authorize(Roles = Managers)]
    public async Task<IActionResult> RevokePermission([FromRoute] long userId, [FromRoute] int pageId)
    {
        if (!await CanManage(userId)) return TargetNotFound();

        bool success = await _repositoryWrapper.UserPagePermissions.RevokePermissionAsync(userId, pageId);

        return Ok(new SingleObjectResponseModel
        {
            IsDone = success,
            ReturnMessage = success ? "Page permission revoked successfully." : "Permission not found or already revoked."
        });
    }

    private long GetCurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier) 
                 ?? User.FindFirst("sub")
                 ?? User.FindFirst("nameid")
                 ?? User.FindFirst("user_id")
                 ?? User.FindFirst("id");
        return claim != null && long.TryParse(claim.Value, out long userId) ? userId : 0;
    }
}
