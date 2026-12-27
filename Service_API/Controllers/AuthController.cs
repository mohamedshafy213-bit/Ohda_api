using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Contracts.DTOs.User;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Enums;
using Entities.Models.Tables;
using LoggerService;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.BaseControllers;
using Service_API.Helpers;

using Entities.Models.Databases;

namespace Service_API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class AuthController : BaseController<User, UserDto, UserCreateDto, UserUpdateDto>
{
    private readonly IRepositoryWrapper _repositoryWrapper;
    private readonly RepositoryContext _context;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly ILoggerManager _logger;

    public AuthController(IRepositoryWrapper repositoryWrapper, RepositoryContext context, IJwtTokenGenerator jwtTokenGenerator, ILoggerManager logger)
    {
        _repositoryWrapper = repositoryWrapper;
        _context = context;
        _repository = repositoryWrapper.Users;
        _jwtTokenGenerator = jwtTokenGenerator;
        _logger = logger;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginDto loginDto)
    {
        try
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var user = await _repositoryWrapper.Users.GetUserForLoginAsync(loginDto.Username);
            if (user == null)
            {
                return Unauthorized(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "اسم المستخدم أو كلمة المرور غير صحيحة"
                });
            }

            // Verify Branch status if user belongs to a branch
            if (user.BranchId.HasValue && (!user.BranchIsActive || user.BranchIsDeleted))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "حساب الفرع الخاص بك معلق أو غير نشط حالياً. يرجى مراجعة إدارة المنصة."
                });
            }

            var tempUser = new User
            {
                Id = user.Id,
                Username = user.Username,
                Email = user.Email,
                Role = user.Role,
                BranchId = user.BranchId,
                UserGroupId = user.UserGroupId
            };

            bool isPasswordValid = PasswordHasherHelper.VerifyPassword(tempUser, user.PasswordHash, loginDto.Password);
            if (!isPasswordValid)
            {
                return Unauthorized(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "اسم المستخدم أو كلمة المرور غير صحيحة"
                });
            }

            var (token, expiresAt) = _jwtTokenGenerator.GenerateToken(tempUser);
            var allowedPages = await _repositoryWrapper.UserPagePermissions.GetAllowedPagesForUserAsync(user.Id, user.Role, user.UserGroupId);

            var userDto = new UserDto
            {
                Id = user.Id,
                Username = user.Username,
                Email = user.Email,
                Role = user.Role,
                PersonName = user.PersonName,
                PhoneNumber = user.PhoneNumber,
                JobTitle = user.JobTitle,
                UserGroupId = user.UserGroupId,
                UserGroupName = user.UserGroupName,
                BranchId = user.BranchId,
                BranchName = user.BranchName,
                MustChangePassword = user.MustChangePassword
            };

            var authResponse = new AuthResponseDto
            {
                Token = token,
                ExpiresAt = expiresAt,
                User = userDto,
                AllowedPages = allowedPages
            };

            return Ok(new SingleObjectResponseModel<AuthResponseDto>
            {
                IsDone = true,
                ReturnMessage = "تم تسجيل الدخول بنجاح",
                SingleObject = authResponse
            });
        }
        catch (Exception ex)
        {
            _logger.LogError($"Error during login: {ex}");
            return StatusCode(StatusCodes.Status500InternalServerError, new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "حدث خطأ غير متوقع أثناء تسجيل الدخول. يرجى المحاولة مرة أخرى."
            });
        }
    }

    [HttpGet("bootstrap")]
    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> GetBootstrap()
    {
        try
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdClaim, out var userId))
                return Unauthorized();

            var userDto = await _repositoryWrapper.Users.GetUserDtoByIdAsync(userId);
            if (userDto == null)
            {
                return NotFound(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "المستخدم غير موجود"
                });
            }

            var allowedPages = await _repositoryWrapper.UserPagePermissions.GetAllowedPagesForUserAsync(userDto.Id, userDto.Role, userDto.UserGroupId);

            return Ok(new SingleObjectResponseModel<BootstrapResponseDto>
            {
                IsDone = true,
                ReturnMessage = "بيانات الجلسة والصلاحيات تم تحميلها بنجاح",
                SingleObject = new BootstrapResponseDto
                {
                    User = userDto,
                    AllowedPages = allowedPages
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogError($"Error in GetBootstrap: {ex}");
            return StatusCode(StatusCodes.Status500InternalServerError, new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "حدث خطأ أثناء تحميل بيانات المستخدم والصلاحيات."
            });
        }
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordDto dto)
    {
        try
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdClaim, out var userId))
                return Unauthorized();

            var user = await _repositoryWrapper.Users.GetByIdWithGroupAsync(userId, trackChanges: true);
            if (user == null)
                return NotFound();

            bool isCurrentValid = PasswordHasherHelper.VerifyPassword(user, user.PasswordHash, dto.CurrentPassword);
            if (!isCurrentValid)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "كلمة المرور الحالية غير صحيحة"
                });
            }

            user.PasswordHash = PasswordHasherHelper.HashPassword(user, dto.NewPassword);
            user.MustChangePassword = false;
            _repositoryWrapper.Users.UpdateDirect(user);
            await _repositoryWrapper.SaveAsync();

            return Ok(new SingleObjectResponseModel
            {
                IsDone = true,
                ReturnMessage = "تم تغيير كلمة المرور بنجاح"
            });
        }
        catch (Exception ex)
        {
            _logger.LogError($"Error in ChangePassword: {ex}");
            return StatusCode(StatusCodes.Status500InternalServerError, new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "تعذر تغيير كلمة المرور حالياً. يرجى المحاولة لاحقاً."
            });
        }
    }

    [HttpGet]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public override async Task<IActionResult> GetAll([FromQuery] int? pageNumber = null, [FromQuery] int? pageSize = null)
    {
        try
        {
            int? branchId = null;
            if (HttpContext.Request.Query.TryGetValue("branchId", out var branchIdVal) && int.TryParse(branchIdVal, out var parsedBranchId))
            {
                branchId = parsedBranchId;
            }

            var roleClaim = User.FindFirst(ClaimTypes.Role)?.Value;
            bool isSuperAdmin = roleClaim == "SuperAdmin" || User.IsInRole("SuperAdmin");
            var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
            int? userBranchId = int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : null;

            var users = await _repositoryWrapper.Users.GetUsersFilteredAsync(branchId, isSuperAdmin, userBranchId);

            return Ok(new ListOfObjectsResponseModel<UserDto>
            {
                IsDone = true,
                ErrorCode = Contracts.enums.ErrorCatalog.noError,
                ReturnMessage = "Users loaded successfully",
                Objects = users,
                TotalCount = users.Count
            });
        }
        catch (Exception ex)
        {
            _logger.LogError($"Error in GetAll Users: {ex}");
            return StatusCode(StatusCodes.Status500InternalServerError, new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "حدث خطأ أثناء جلب قائمة المستخدمين."
            });
        }
    }

    /// <summary>
    /// Not an endpoint. The inherited generic create would copy Role, BranchId and PasswordHash straight from the request;
    /// accounts are created only through <see cref="Register"/>.
    /// </summary>
    [NonAction]
    public override Task<IActionResult> Create(UserCreateDto createDto) =>
        Task.FromResult<IActionResult>(NotFound());

    [HttpPost("register")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Register([FromBody] UserCreateDto registerDto)
    {
        try
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            if (!string.IsNullOrWhiteSpace(registerDto.PhoneNumber))
            {
                var p = registerDto.PhoneNumber.Trim();
                var checkDigits = p.StartsWith("+") ? p[1..] : p;
                if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
            }

            var roleClaim = User.FindFirst(ClaimTypes.Role)?.Value;
            bool isSuperAdmin = roleClaim == "SuperAdmin" || User.IsInRole("SuperAdmin");
            var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
            int? userBranchId = int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : null;

            // A branch Admin adds staff to their own branch only, and never another Admin.
            if (!isSuperAdmin)
            {
                if (userBranchId == null)
                    return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel { IsDone = false, ReturnMessage = "حسابك غير مرتبط بفرع، لا يمكنك إضافة مستخدمين." });
                if (registerDto.Role is UserRole.SuperAdmin or UserRole.Admin)
                    return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel { IsDone = false, ReturnMessage = "إنشاء حساب مدير فرع متاح لمدير المنصة (SuperAdmin) فقط." });
            }

            var existingUser = await _repositoryWrapper.Users.GetUserForLoginAsync(registerDto.Username.Trim());
            if (existingUser != null)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "اسم المستخدم مسجل مسبقاً، يرجى اختيار اسم مستخدم آخر."
                });
            }

            if (registerDto.Id.HasValue && registerDto.Id.Value > 0)
            {
                var userExistsWithId = await _repositoryWrapper.Users.ExistsAsync(registerDto.Id.Value);
                if (userExistsWithId)
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = "رقم المعرف مسجل مسبقاً لمستخدم آخر."
                    });
                }
            }

            int targetBranchId = isSuperAdmin
                ? (registerDto.BranchId.HasValue && registerDto.BranchId.Value > 0 ? registerDto.BranchId.Value : 1)
                : userBranchId!.Value;

            // Enforce MaxUsers quota configured by SuperAdmin
            var branch = await _repositoryWrapper.Branches.GetByIdAsync(targetBranchId);
            if (branch != null && branch.MaxUsers > 0 && !isSuperAdmin)
            {
                var currentUsersCount = await _repositoryWrapper.Branches.GetActiveUserCountAsync(targetBranchId);
                if (currentUsersCount >= branch.MaxUsers)
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        ErrorCode = Contracts.enums.ErrorCatalog.missingValues,
                        IsDone = false,
                        ReturnMessage = $"لقد تم استهلاك الحد الأقصى للمستخدمين المسموح به لهذا الفرع ({branch.MaxUsers} مستخدم). تم تعيين هذا الحد بواسطة مدير المنصة (SuperAdmin)."
                    });
                }
            }

            long targetUserId = registerDto.Id ?? 0;
            if (targetUserId <= 0)
            {
                targetUserId = await _repositoryWrapper.Users.GetNextUserIdAsync(targetBranchId);
            }

            int? validUserGroupId = (registerDto.UserGroupId.HasValue && registerDto.UserGroupId.Value > 0)
                ? registerDto.UserGroupId.Value
                : null;
            // Filter off so SuperAdmin can pick a group of any branch; the branch is checked explicitly.
            if (validUserGroupId.HasValue && !await _context.UserGroups.IgnoreQueryFilters()
                    .AnyAsync(g => g.Id == validUserGroupId.Value && g.BranchId == targetBranchId && !g.IsDeleted))
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مجموعة الصلاحيات المحددة غير موجودة في هذا الفرع." });

            string rawPassword = string.IsNullOrWhiteSpace(registerDto.Password) ? "123456" : registerDto.Password;
            var tempUser = new User { Username = registerDto.Username, Id = targetUserId };
            string hashedPassword = PasswordHasherHelper.HashPassword(tempUser, rawPassword);

            string? email = !string.IsNullOrWhiteSpace(registerDto.Email) ? registerDto.Email.Trim() : null;

            var user = new User
            {
                Id = targetUserId,
                Username = registerDto.Username.Trim(),
                Email = email,
                PasswordHash = hashedPassword,
                Role = registerDto.Role != 0 ? registerDto.Role : UserRole.Employee,
                PersonName = registerDto.PersonName?.Trim() ?? registerDto.Username.Trim(),
                PhoneNumber = registerDto.PhoneNumber?.Trim(),
                JobTitle = registerDto.JobTitle?.Trim(),
                UserGroupId = validUserGroupId,
                BranchId = targetBranchId,
                MustChangePassword = true
            };

            await _repositoryWrapper.Users.CreateDirectAsync(user);
            await _repositoryWrapper.SaveAsync();

            var createdUserDto = new UserDto
            {
                Id = user.Id,
                Username = user.Username,
                Email = user.Email,
                Role = user.Role,
                PersonName = user.PersonName,
                PhoneNumber = user.PhoneNumber,
                JobTitle = user.JobTitle,
                UserGroupId = user.UserGroupId,
                UserGroupName = user.UserGroup?.Name,
                BranchId = user.BranchId,
                BranchName = branch?.Name,
                MustChangePassword = true
            };

            return Ok(new SingleObjectResponseModel<UserDto>
            {
                IsDone = true,
                ReturnMessage = "تم إنشاء حساب المستخدم بنجاح",
                SingleObject = createdUserDto
            });
        }
        catch (DbUpdateException dbEx)
        {
            _logger.LogError($"DbUpdateException in Register: {dbEx}");
            var innerMsg = dbEx.InnerException?.Message ?? dbEx.Message;
            string userMsg = "تعذر حفظ بيانات المستخدم في قاعدة البيانات.";
            if (innerMsg.Contains("IX_Users_Username") || innerMsg.Contains("Username"))
                userMsg = "اسم المستخدم موجود مسبقاً.";
            else if (innerMsg.Contains("IX_Users_Email") || innerMsg.Contains("Email"))
                userMsg = "البريد الإلكتروني مسجل مسبقاً.";
            else if (innerMsg.Contains("PK_Users") || innerMsg.Contains("MilitaryNumber"))
                userMsg = "الرقم العسكري مسجل مسبقاً.";

            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = userMsg
            });
        }
        catch (Exception ex)
        {
            _logger.LogError($"Unhandled exception in Register: {ex}");
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "حدث خطأ أثناء حفظ بيانات المستخدم. يرجى التأكد من صحة البيانات والفرع."
            });
        }
    }

    [HttpPut("{id}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public override async Task<IActionResult> Update([FromRoute] string id, [FromBody] UserUpdateDto updateDto)
    {
        try
        {
            if (!long.TryParse(id, out var userId))
                return BadRequest("Invalid user ID");

            var roleClaim = User.FindFirst(ClaimTypes.Role)?.Value;
            bool isSuperAdmin = roleClaim == "SuperAdmin" || User.IsInRole("SuperAdmin");
            var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
            int? userBranchId = int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : null;

            var existingUser = await _repositoryWrapper.Users.GetByIdWithGroupAsync(userId, trackChanges: true);
            if (existingUser == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المستخدم غير موجود" });

            if (!isSuperAdmin && (userBranchId == null || existingUser.BranchId != userBranchId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "لا تملك صلاحية تعديل بيانات مستخدمين تابعين لفروع أخرى"
                });
            }

            // A branch Admin manages staff and their own account, never another Admin, and never hands out the Admin role.
            bool isSelf = existingUser.Id == User.UserId();
            if (!isSuperAdmin && !isSelf
                && (existingUser.Role is UserRole.SuperAdmin or UserRole.Admin || updateDto.Role == UserRole.Admin))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "تعديل حسابات المديرين أو منح دور مدير الفرع متاح لمدير المنصة (SuperAdmin) فقط."
                });
            }

            if (!string.IsNullOrWhiteSpace(updateDto.PhoneNumber))
            {
                var p = updateDto.PhoneNumber.Trim();
                var checkDigits = p.StartsWith("+") ? p[1..] : p;
                if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
            }

            int? targetBranchId = isSuperAdmin && updateDto.BranchId is > 0 ? updateDto.BranchId : existingUser.BranchId;
            int? newGroupId = updateDto.UserGroupId is > 0 ? updateDto.UserGroupId : null;
            bool groupOrBranchChanged = newGroupId != existingUser.UserGroupId || targetBranchId != existingUser.BranchId;
            // Filter off so SuperAdmin can pick a group of any branch; the branch is checked explicitly.
            if (newGroupId.HasValue && targetBranchId.HasValue && groupOrBranchChanged
                && !await _context.UserGroups.IgnoreQueryFilters()
                    .AnyAsync(g => g.Id == newGroupId.Value && g.BranchId == targetBranchId.Value && !g.IsDeleted))
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مجموعة الصلاحيات المحددة غير موجودة في هذا الفرع." });

            existingUser.Username = updateDto.Username.Trim();
            existingUser.Email = !string.IsNullOrWhiteSpace(updateDto.Email) ? updateDto.Email.Trim() : null;
            existingUser.PersonName = updateDto.PersonName?.Trim();
            existingUser.PhoneNumber = updateDto.PhoneNumber?.Trim();
            existingUser.JobTitle = updateDto.JobTitle?.Trim();
            // 0 means "not sent": the role stays as it is. A branch Admin cannot change their own role.
            if (updateDto.Role != 0 && (isSuperAdmin || !isSelf))
                existingUser.Role = updateDto.Role;
            existingUser.UserGroupId = newGroupId;
            existingUser.BranchId = targetBranchId;

            if (!string.IsNullOrWhiteSpace(updateDto.Password))
            {
                existingUser.PasswordHash = PasswordHasherHelper.HashPassword(existingUser, updateDto.Password);
            }

            _repositoryWrapper.Users.UpdateDirect(existingUser);
            await _repositoryWrapper.SaveAsync();

            var updatedUserDto = new UserDto
            {
                Id = existingUser.Id,
                Username = existingUser.Username,
                Email = existingUser.Email,
                Role = existingUser.Role,
                PersonName = existingUser.PersonName,
                PhoneNumber = existingUser.PhoneNumber,
                JobTitle = existingUser.JobTitle,
                UserGroupId = existingUser.UserGroupId,
                UserGroupName = existingUser.UserGroup?.Name,
                BranchId = existingUser.BranchId,
                BranchName = existingUser.Branch?.Name,
                MustChangePassword = existingUser.MustChangePassword
            };

            return Ok(new SingleObjectResponseModel<UserDto>
            {
                IsDone = true,
                ReturnMessage = "تم تحديث بيانات المستخدم بنجاح",
                SingleObject = updatedUserDto
            });
        }
        catch (DbUpdateException dbEx)
        {
            _logger.LogError($"DbUpdateException in Update: {dbEx}");
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "تعذر تحديث البيانات بقاعدة البيانات، يرجى التأكد من عدم تكرار اسم المستخدم أو البريد."
            });
        }
        catch (Exception ex)
        {
            _logger.LogError($"Unhandled exception in Update: {ex}");
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "حدث خطأ أثناء تعديل بيانات المستخدم."
            });
        }
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public override async Task<IActionResult> Delete([FromRoute] string id)
    {
        try
        {
            if (!long.TryParse(id, out var userId))
                return BadRequest("Invalid user ID");

            var roleClaim = User.FindFirst(ClaimTypes.Role)?.Value;
            bool isSuperAdmin = roleClaim == "SuperAdmin" || User.IsInRole("SuperAdmin");
            var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
            int? userBranchId = int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : null;

            var existingUser = await _repositoryWrapper.Users.GetByIdWithGroupAsync(userId, trackChanges: true);
            if (existingUser == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المستخدم غير موجود" });

            if (existingUser.Role == UserRole.SuperAdmin)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "لا يمكن حذف حساب مدير المنصة العام (SuperAdmin)"
                });
            }

            if (!isSuperAdmin && (userBranchId == null || existingUser.BranchId != userBranchId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "لا تملك صلاحية حذف مستخدمين تابعين لفروع أخرى"
                });
            }

            if (!isSuperAdmin && existingUser.Role == UserRole.Admin)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "حذف حساب مدير الفرع متاح لمدير المنصة (SuperAdmin) فقط."
                });
            }

            // Check if user has active/in-progress requests (Pending or In-progress)
            var pendingExitCount = await _context.ProductExitRequests
                .CountAsync(r => (r.RequestedByUserId == userId || r.SupervisorId == userId || r.ManagerId == userId)
                              && !r.IsDeleted
                              && (r.Status == RequestStatus.Pending || r.Status == RequestStatus.SupervisorApproved || r.Status == RequestStatus.ManagerApproved));

            var pendingEntryCount = await _context.ProductEntryRequests
                .CountAsync(r => (r.ReceivedByUserId == userId || r.SupervisorId == userId || r.ManagerId == userId)
                              && !r.IsDeleted
                              && (r.Status == RequestStatus.Pending || r.Status == RequestStatus.SupervisorApproved || r.Status == RequestStatus.ManagerApproved));

            // Check if user is actively holding equipment/devices as custody
            var activeHeldCustodyCount = await _context.ProductItems
                .CountAsync(pi => ((!string.IsNullOrEmpty(existingUser.PersonName) && pi.RecipientName == existingUser.PersonName) || (!string.IsNullOrEmpty(existingUser.Username) && pi.RecipientName == existingUser.Username)) && !pi.IsDeleted && pi.Status == ProductItemStatus.Exited);

            if (pendingExitCount > 0 || pendingEntryCount > 0 || activeHeldCustodyCount > 0)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = $"لا يمكن حذف المستخدم لوجود ارتباطات جارية باسمه ({pendingExitCount + pendingEntryCount} طلبات جارية/معلقة، {activeHeldCustodyCount} أجهزة عهدة مستلمة). يرجى إتمام ومعالجة الطلبات والعهد أولاً."
                });
            }

            existingUser.IsDeleted = true;
            existingUser.DeleteDate = DateTime.UtcNow;
            _repositoryWrapper.Users.UpdateDirect(existingUser);
            await _repositoryWrapper.SaveAsync();

            return Ok(new SingleObjectResponseModel
            {
                IsDone = true,
                ReturnMessage = "تم حذف المستخدم بنجاح"
            });
        }
        catch (Exception ex)
        {
            _logger.LogError($"Error in Delete user: {ex}");
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "حدث خطأ أثناء محاولة حذف المستخدم."
            });
        }
    }
}
