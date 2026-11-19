using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Entities.Models.Enums;
using Entities.Models.Interfaces;

namespace Entities.Models.Tables;

public class User : ISoftDelete
{
    [Key]
    [Column("id")]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    public string Username { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Employee;
    public string? PersonName { get; set; }
    public string? PhoneNumber { get; set; }
    public string? JobTitle { get; set; }

    public int? UserGroupId { get; set; }
    public UserGroup? UserGroup { get; set; }

    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }

    public bool MustChangePassword { get; set; } = false;

    // Replicate BaseTable properties directly
    public string? InsertUserCode { get; set; }
    public DateTime? InsertDate { get; set; } = DateTime.UtcNow;
    public string? UpdateUserCode { get; set; }
    public DateTime? LastUpdate { get; set; }
    public bool IsDeleted { get; set; } = false;
    public string? DeleteUserCode { get; set; }
    public DateTime? DeleteDate { get; set; }
}
