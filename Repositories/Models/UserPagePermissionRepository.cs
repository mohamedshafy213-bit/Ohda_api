using Contracts.DTOs.Page;
using Contracts.DTOs.UserPagePermission;
using Contracts.Interfaces.Repository;
using Entities.Models.Databases;
using Entities.Models.Tables;
using LoggerService;
using MapsterMapper;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Repositories.Repositories;

namespace Repositories.Models;

public class UserPagePermissionRepository
    : RepositoryBase<UserPagePermission, UserPagePermissionDto, GrantPermissionDto, UserPagePermissionUpdateDto>, IUserPagePermissionRepository
{
    public UserPagePermissionRepository(
        ILoggerManager logger,
        RepositoryContext repositoryContext,
        IHttpContextAccessor httpContextAccessor,
        IMapper mapper)
        : base(logger, repositoryContext, httpContextAccessor, mapper)
    {
    }

    private void InvalidateUserPermissionCache(long userId)
    {
        var cache = MemoryCache;
        if (cache != null)
        {
            cache.Remove($"UserAllowedPages_{userId}");
        }
    }

    public async Task<List<PageDto>> GetAllowedPagesForUserAsync(long userId, Entities.Models.Enums.UserRole? role = null, int? userGroupId = null)
    {
        Entities.Models.Enums.UserRole effectiveRole;
        int? effectiveUserGroupId;

        if (role.HasValue)
        {
            effectiveRole = role.Value;
            effectiveUserGroupId = userGroupId;
        }
        else
        {
            var userInfo = await RepositoryContext.Users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.Id == userId && !u.IsDeleted)
                .Select(u => new { u.Role, u.UserGroupId })
                .FirstOrDefaultAsync();

            if (userInfo == null)
                return new List<PageDto>();

            effectiveRole = userInfo.Role;
            effectiveUserGroupId = userInfo.UserGroupId;
        }

        List<PageDto> result;

        if (effectiveRole == Entities.Models.Enums.UserRole.SuperAdmin)
        {
            // If direct permissions have been customized for SuperAdmin, respect them
            var directUserPages = await RepositoryContext.UserPagePermissions
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(p => p.UserId == userId && !p.IsDeleted && p.Page != null && !p.Page.IsDeleted)
                .OrderBy(p => p.Page!.SortOrder)
                .Select(p => new PageDto
                {
                    Id = p.Page!.Id,
                    Title = p.Page.Title,
                    Path = p.Page.Path,
                    Icon = p.Page.Icon,
                    SortOrder = p.Page.SortOrder
                })
                .ToListAsync();

            if (directUserPages.Any())
            {
                result = directUserPages;
            }
            else
            {
                // Otherwise default SuperAdmin gets access to all active pages
                result = await RepositoryContext.Pages
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(p => !p.IsDeleted)
                    .OrderBy(p => p.SortOrder)
                    .Select(p => new PageDto
                    {
                        Id = p.Id,
                        Title = p.Title,
                        Path = p.Path,
                        Icon = p.Icon,
                        SortOrder = p.SortOrder
                    })
                    .ToListAsync();
            }
        }
        else
        {
            if (effectiveUserGroupId.HasValue)
            {
                // 1. User group permissions as primary source
                var groupPages = await RepositoryContext.GroupPagePermissions
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(p => p.UserGroupId == effectiveUserGroupId.Value && !p.IsDeleted && p.Page != null && !p.Page.IsDeleted)
                    .OrderBy(p => p.Page!.SortOrder)
                    .Select(p => new PageDto
                    {
                        Id = p.Page!.Id,
                        Title = p.Page.Title,
                        Path = p.Page.Path,
                        Icon = p.Page.Icon,
                        SortOrder = p.Page.SortOrder
                    })
                    .ToListAsync();

                // Direct user-specific page additions if any
                var directUserPages = await RepositoryContext.UserPagePermissions
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(p => p.UserId == userId && !p.IsDeleted && p.Page != null && !p.Page.IsDeleted)
                    .OrderBy(p => p.Page!.SortOrder)
                    .Select(p => new PageDto
                    {
                        Id = p.Page!.Id,
                        Title = p.Page.Title,
                        Path = p.Page.Path,
                        Icon = p.Page.Icon,
                        SortOrder = p.Page.SortOrder
                    })
                    .ToListAsync();

                var combined = groupPages.Concat(directUserPages).GroupBy(p => p.Id).Select(g => g.First()).OrderBy(p => p.SortOrder).ToList();
                if (combined.Any())
                {
                    result = combined;
                }
                else if (effectiveRole == Entities.Models.Enums.UserRole.Admin)
                {
                    // Fallback for branch Admin
                    result = await RepositoryContext.Pages
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(p => !p.IsDeleted && p.Path != "/branches" && p.Path != "/branches-dashboard" && p.Path != "/ohda/branches" && p.Path != "/ohda/branches-dashboard")
                        .OrderBy(p => p.SortOrder)
                        .Select(p => new PageDto
                        {
                            Id = p.Id,
                            Title = p.Title,
                            Path = p.Path,
                            Icon = p.Icon,
                            SortOrder = p.SortOrder
                        })
                        .ToListAsync();
                }
                else
                {
                    // Fallback minimal
                    result = await RepositoryContext.Pages
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(p => !p.IsDeleted && (p.Path == "/dashboard" || p.Path == "/ohda/dashboard"))
                        .OrderBy(p => p.SortOrder)
                        .Select(p => new PageDto
                        {
                            Id = p.Id,
                            Title = p.Title,
                            Path = p.Path,
                            Icon = p.Icon,
                            SortOrder = p.SortOrder
                        })
                        .ToListAsync();
                }
            }
            else
            {
                // No group assigned: check direct user pages
                var directUserPages = await RepositoryContext.UserPagePermissions
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(p => p.UserId == userId && !p.IsDeleted && p.Page != null && !p.Page.IsDeleted)
                    .OrderBy(p => p.Page!.SortOrder)
                    .Select(p => new PageDto
                    {
                        Id = p.Page!.Id,
                        Title = p.Page.Title,
                        Path = p.Page.Path,
                        Icon = p.Page.Icon,
                        SortOrder = p.Page.SortOrder
                    })
                    .ToListAsync();

                if (directUserPages.Any())
                {
                    result = directUserPages;
                }
                else if (effectiveRole == Entities.Models.Enums.UserRole.Admin)
                {
                    result = await RepositoryContext.Pages
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(p => !p.IsDeleted && p.Path != "/branches" && p.Path != "/branches-dashboard" && p.Path != "/ohda/branches" && p.Path != "/ohda/branches-dashboard")
                        .OrderBy(p => p.SortOrder)
                        .Select(p => new PageDto
                        {
                            Id = p.Id,
                            Title = p.Title,
                            Path = p.Path,
                            Icon = p.Icon,
                            SortOrder = p.SortOrder
                        })
                        .ToListAsync();
                }
                else
                {
                    result = await RepositoryContext.Pages
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(p => !p.IsDeleted && (p.Path == "/dashboard" || p.Path == "/ohda/dashboard"))
                        .OrderBy(p => p.SortOrder)
                        .Select(p => new PageDto
                        {
                            Id = p.Id,
                            Title = p.Title,
                            Path = p.Path,
                            Icon = p.Icon,
                            SortOrder = p.SortOrder
                        })
                        .ToListAsync();
                }
            }

            if (effectiveRole != Entities.Models.Enums.UserRole.SuperAdmin)
            {
                result = result.Where(p => !p.Path.ToLower().Contains("branches")).ToList();
            }
        }

        return result;
    }

    public async Task<bool> GrantPermissionAsync(long userId, int pageId, long grantedByUserId)
    {
        var user = await RepositoryContext.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted);
        if (user == null)
            return false;

        var page = await RepositoryContext.Pages
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == pageId && !p.IsDeleted);
        if (page == null)
            return false;

        if (user.Role != Entities.Models.Enums.UserRole.SuperAdmin && page.Path.ToLower().Contains("branches"))
        {
            return false;
        }

        var records = await RepositoryContext.UserPagePermissions
            .IgnoreQueryFilters()
            .Where(p => p.UserId == userId && p.PageId == pageId)
            .ToListAsync();

        if (records.Any())
        {
            var primary = records.First();
            primary.IsDeleted = false;
            primary.DeleteDate = null;
            primary.DeleteUserCode = null;
            primary.BranchId = user.BranchId ?? 0;
            primary.GrantedByUserId = grantedByUserId;
            primary.LastUpdate = DateTime.UtcNow;

            if (records.Count > 1)
            {
                RepositoryContext.UserPagePermissions.RemoveRange(records.Skip(1));
            }

            await RepositoryContext.SaveChangesAsync();
            InvalidateUserPermissionCache(userId);
            return true;
        }

        var permission = new UserPagePermission
        {
            UserId = userId,
            PageId = pageId,
            GrantedByUserId = grantedByUserId,
            BranchId = user.BranchId ?? 0,
            IsDeleted = false
        };

        await RepositoryContext.UserPagePermissions.AddAsync(permission);
        await RepositoryContext.SaveChangesAsync();
        InvalidateUserPermissionCache(userId);
        return true;
    }

    public async Task<bool> RevokePermissionAsync(long userId, int pageId)
    {
        var records = await RepositoryContext.UserPagePermissions
            .IgnoreQueryFilters()
            .Where(p => p.UserId == userId && p.PageId == pageId && !p.IsDeleted)
            .ToListAsync();

        if (!records.Any())
            return false;

        foreach (var r in records)
        {
            r.IsDeleted = true;
            r.DeleteDate = DateTime.UtcNow;
        }

        await RepositoryContext.SaveChangesAsync();
        InvalidateUserPermissionCache(userId);
        return true;
    }

    public async Task GrantAllPagesToUserAsync(long userId, long grantedByUserId)
    {
        var user = await RepositoryContext.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted)
            .Select(u => new { u.Id, u.Role, u.BranchId })
            .FirstOrDefaultAsync();
        if (user == null) return;

        var query = RepositoryContext.Pages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => !p.IsDeleted);

        if (user.Role != Entities.Models.Enums.UserRole.SuperAdmin)
        {
            query = query.Where(p => !p.Path.ToLower().Contains("branches"));
        }

        var allPages = await query.ToListAsync();

        var existingPageIds = await RepositoryContext.UserPagePermissions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.UserId == userId && !p.IsDeleted)
            .Select(p => p.PageId)
            .ToListAsync();

        var existingSet = new HashSet<int>(existingPageIds);
        var newPermissions = allPages
            .Where(p => !existingSet.Contains(p.Id))
            .Select(p => new UserPagePermission
            {
                UserId = userId,
                PageId = p.Id,
                GrantedByUserId = grantedByUserId,
                BranchId = user.BranchId ?? 0
            })
            .ToList();

        if (newPermissions.Any())
        {
            await RepositoryContext.UserPagePermissions.AddRangeAsync(newPermissions);
            await RepositoryContext.SaveChangesAsync();
        }

        InvalidateUserPermissionCache(userId);
    }
}
