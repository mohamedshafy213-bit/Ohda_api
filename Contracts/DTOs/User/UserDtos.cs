using Contracts.BaseDtos;
using Contracts.DTOs.Page;
using Entities.Models.Enums;

namespace Contracts.DTOs.User;

public class UserDto
{
    public long Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? Email { get; set; }
    public UserRole Role { get; set; }
    public string? PersonName { get; set; }
    public string? PhoneNumber { get; set; }
    public string? JobTitle { get; set; }
    public int? UserGroupId { get; set; }
    public string? UserGroupName { get; set; }
    public int? BranchId { get; set; }
    public string? BranchName { get; set; }
    public bool MustChangePassword { get; set; }
}

public class UserCreateDto
{
    public long? Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string Password { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Employee;
    public string? PersonName { get; set; }
    public string? PhoneNumber { get; set; }
    public string? JobTitle { get; set; }
    public int? UserGroupId { get; set; }
    public int? BranchId { get; set; }
}

public class UserUpdateDto
{
    public long? Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Password { get; set; }
    public UserRole Role { get; set; }
    public string? PersonName { get; set; }
    public string? PhoneNumber { get; set; }
    public string? JobTitle { get; set; }
    public int? UserGroupId { get; set; }
    public int? BranchId { get; set; }
}

public class LoginDto
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class AuthResponseDto
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public UserDto User { get; set; } = null!;
    public List<PageDto> AllowedPages { get; set; } = new();
}

public class ChangePasswordDto
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class BootstrapResponseDto
{
    public UserDto User { get; set; } = null!;
    public List<PageDto> AllowedPages { get; set; } = new();
}

public class UserLoginResult
{
    public long Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public string? PersonName { get; set; }
    public string? PhoneNumber { get; set; }
    public string? JobTitle { get; set; }
    public int? UserGroupId { get; set; }
    public string? UserGroupName { get; set; }
    public int? BranchId { get; set; }
    public string? BranchName { get; set; }
    public bool BranchIsActive { get; set; } = true;
    public bool BranchIsDeleted { get; set; } = false;
    public bool MustChangePassword { get; set; }
}
