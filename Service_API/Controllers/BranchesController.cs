using Contracts.DTOs.Branch;
using Contracts.enums;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Service_API.BaseControllers;
using Service_API.Helpers;

using Entities.Models.Databases;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class BranchesController : BaseController<Branch, BranchDto, BranchCreateDto, BranchUpdateDto>
{
    private readonly IRepositoryWrapper _repositoryWrapper;
    private readonly RepositoryContext _context;

    public BranchesController(IRepositoryWrapper repositoryWrapper, RepositoryContext context)
    {
        _repositoryWrapper = repositoryWrapper;
        _context = context;
        _repository = repositoryWrapper.Branches;
    }

    [HttpGet]
    [Authorize(Roles = "SuperAdmin")]
    public override async Task<IActionResult> GetAll([FromQuery] int? pageNumber = null, [FromQuery] int? pageSize = null)
    {
        var response = await _repositoryWrapper.Branches.FindAll(pageNumber, pageSize);
        var dtos = (response as ListOfObjectsResponseModel<BranchDto>)?.Objects;
        if (dtos != null && dtos.Any())
        {
            var branchIds = dtos.Select(dto => dto.Id).ToList();
            var userCounts = await _repositoryWrapper.Branches.GetActiveUserCountsByBranchIdsAsync(branchIds);
            var productCounts = await _repositoryWrapper.Branches.GetActiveProductCountsByBranchIdsAsync(branchIds);

            foreach (var dto in dtos)
            {
                dto.CurrentUserCount = userCounts.TryGetValue(dto.Id, out int uc) ? uc : 0;
                dto.CurrentProductCount = productCounts.TryGetValue(dto.Id, out int pc) ? pc : 0;
            }
        }
        return HandleResponse(response);
    }

    [HttpPost]
    [Authorize(Roles = "SuperAdmin")]
    public override Task<IActionResult> Create([FromBody] BranchCreateDto createDto) => base.Create(createDto);

    [HttpGet("my-quota")]
    public async Task<IActionResult> GetMyBranchQuota([FromQuery] int? branchId = null)
    {
        int targetBranchId = 0;
        bool isSuperAdmin = User.IsSuperAdmin();

        // 1. Explicit query parameter (SuperAdmin only; everyone else gets their own branch)
        if (isSuperAdmin && branchId.HasValue && branchId.Value > 0)
        {
            targetBranchId = branchId.Value;
        }

        // 2. Request header (SuperAdmin only)
        if (isSuperAdmin && targetBranchId <= 0 && HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
        {
            targetBranchId = hId;
        }

        // 3. User JWT claims or tenant context
        if (targetBranchId <= 0)
        {
            var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
            if (int.TryParse(branchClaim, out var claimBranchId) && claimBranchId > 0)
            {
                targetBranchId = claimBranchId;
            }
        }

        if (targetBranchId <= 0 && _context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
        {
            targetBranchId = _context.CurrentBranchId.Value;
        }

        // 4. Retrieve requested branch if known
        Branch? branch = null;
        if (targetBranchId > 0)
        {
            branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == targetBranchId && !b.IsDeleted);
        }

        if (branch == null && !isSuperAdmin)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "Branch not found"
            });
        }

        // 5. Fallback to first available active branch in the system
        if (branch == null)
        {
            branch = await _context.Branches.FirstOrDefaultAsync(b => !b.IsDeleted);
        }

        // 6. If no branch exists in the database at all (fresh/empty database)
        if (branch == null)
        {
            return Ok(new SingleObjectResponseModel<object>
            {
                ErrorCode = ErrorCatalog.noError,
                IsDone = true,
                ReturnMessage = "Default platform quota",
                SingleObject = new
                {
                    BranchId = 1,
                    BranchName = "منصة الإدارة المركزية",
                    BranchCode = "MAIN",
                    MaxUsers = 999999,
                    CurrentUserCount = 0,
                    RemainingUsers = 999999,
                    MaxProducts = 999999,
                    CurrentProductCount = 0,
                    RemainingProducts = 999999,
                    IsUserQuotaExceeded = false,
                    IsProductQuotaExceeded = false
                }
            });
        }

        var userCount = await _repositoryWrapper.Branches.GetActiveUserCountAsync(branch.Id);
        var productCount = await _repositoryWrapper.Branches.GetActiveProductCountAsync(branch.Id);

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Quota retrieved successfully",
            SingleObject = new
            {
                BranchId = branch.Id,
                BranchName = branch.Name,
                BranchCode = branch.Code,
                MaxUsers = branch.MaxUsers,
                CurrentUserCount = userCount,
                RemainingUsers = Math.Max(0, branch.MaxUsers - userCount),
                MaxProducts = branch.MaxProducts,
                CurrentProductCount = productCount,
                RemainingProducts = Math.Max(0, branch.MaxProducts - productCount),
                IsUserQuotaExceeded = userCount >= branch.MaxUsers,
                IsProductQuotaExceeded = productCount >= branch.MaxProducts
            }
        });
    }

    [HttpGet("stats")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> GetAllBranchStats()
    {
        var result = await _repositoryWrapper.Branches.GetAllBranchStatsAsync();
        return Ok(result);
    }

    [HttpGet("analytics")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> GetBranchesAnalytics()
    {
        var branches = await _context.Branches
            .AsNoTracking()
            .Where(b => !b.IsDeleted)
            .OrderBy(b => b.Name)
            .ToListAsync();

        var branchIds = branches.Select(b => b.Id).ToList();
        var userCounts = await _repositoryWrapper.Branches.GetActiveUserCountsByBranchIdsAsync(branchIds);
        var productCounts = await _repositoryWrapper.Branches.GetActiveProductCountsByBranchIdsAsync(branchIds);

        var branchDetails = branches.Select(b =>
        {
            var uCount = userCounts.TryGetValue(b.Id, out int uc) ? uc : 0;
            var pCount = productCounts.TryGetValue(b.Id, out int pc) ? pc : 0;
            return new
            {
                Id = b.Id,
                BranchId = b.Id,
                Name = b.Name,
                BranchName = b.Name,
                Code = b.Code,
                BranchCode = b.Code,
                MaxUsers = b.MaxUsers,
                UserCount = uCount,
                CurrentUserCount = uCount,
                MaxProducts = b.MaxProducts,
                ProductCount = pCount,
                CurrentProductCount = pCount,
                IsActive = b.IsActive
            };
        }).ToList();

        var totalBranches = branches.Count;
        var activeBranches = branches.Count(b => b.IsActive);
        var suspendedBranches = branches.Count(b => !b.IsActive);
        var totalUsers = userCounts.Values.Sum();
        var totalUserCapacity = branches.Sum(b => b.MaxUsers);
        var totalProducts = productCounts.Values.Sum();
        var totalProductCapacity = branches.Sum(b => b.MaxProducts);

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Analytics retrieved successfully",
            SingleObject = new
            {
                TotalBranches = totalBranches,
                ActiveBranches = activeBranches,
                SuspendedBranches = suspendedBranches,
                TotalUsers = totalUsers,
                TotalUserCapacity = totalUserCapacity,
                TotalProducts = totalProducts,
                TotalProductCapacity = totalProductCapacity,
                Branches = branchDetails
            }
        });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var branch = User.IsSuperAdmin() || User.OwnBranchId() == id
            ? await _repositoryWrapper.Branches.GetByIdAsync(id)
            : null;
        if (branch == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "Branch not found"
            });
        }

        var userCount = await _repositoryWrapper.Branches.GetActiveUserCountAsync(id);
        var productCount = await _repositoryWrapper.Branches.GetActiveProductCountAsync(id);

        var dto = new BranchDto
        {
            Id = branch.Id,
            Name = branch.Name,
            Code = branch.Code,
            MaxUsers = branch.MaxUsers,
            MaxProducts = branch.MaxProducts,
            IsActive = branch.IsActive,
            CurrentUserCount = userCount,
            CurrentProductCount = productCount,
            CreatedDate = branch.InsertDate ?? DateTime.UtcNow
        };

        return Ok(new SingleObjectResponseModel<BranchDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Branch retrieved successfully",
            SingleObject = dto
        });
    }

    [HttpGet("{id:int}/inventory-dashboard")]
    public async Task<IActionResult> GetBranchInventoryDashboard(int id)
    {
        var isSuperAdmin = User.IsInRole("SuperAdmin");
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        int.TryParse(branchClaim, out var userBranchId);

        if (!isSuperAdmin && userBranchId != id)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "Branch not found"
            });
        }

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == id && !b.IsDeleted);
        if (branch == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "Branch not found"
            });
        }

        var userCount = await _repositoryWrapper.Branches.GetActiveUserCountAsync(id);
        var productCount = await _repositoryWrapper.Branches.GetActiveProductCountAsync(id);

        var products = await _context.Products
            .Include(p => p.Category)
            .Where(p => p.BranchId == id && !p.IsDeleted)
            .ToListAsync();

        var totalAssetValue = products.Sum(p => (p.PurchasePrice ?? 0) * p.CurrentQuantity);
        var lowStockProducts = products
            .Where(p => p.CurrentQuantity <= p.MinQuantity)
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.SKU,
                Sku = p.SKU,
                CurrentQuantity = p.CurrentQuantity,
                MinStock = p.MinQuantity,
                MaxStock = p.MinQuantity * 5
            })
            .ToList();

        var categoryBreakdown = products
            .GroupBy(p => p.Category?.Name ?? "غير مصنف")
            .Select(g => new
            {
                CategoryName = g.Key,
                ProductCount = g.Count()
            })
            .ToList();

        var conditionBreakdown = new List<object>
        {
            new { StatusName = "متوفر بالمخزن", ItemCount = (int)products.Sum(p => p.CurrentQuantity) },
            new { StatusName = "حد إعادة الطلب", ItemCount = lowStockProducts.Count }
        };

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Dashboard retrieved successfully",
            SingleObject = new
            {
                BranchId = branch.Id,
                BranchName = branch.Name,
                BranchCode = branch.Code,
                TotalProducts = productCount,
                MaxProducts = branch.MaxProducts,
                TotalUsers = userCount,
                MaxUsers = branch.MaxUsers,
                TotalAssetValue = totalAssetValue,
                LowStockCount = lowStockProducts.Count,
                CategoryBreakdown = categoryBreakdown,
                ConditionBreakdown = conditionBreakdown,
                LowStockProducts = lowStockProducts
            }
        });
    }

    [HttpGet("{id:int}/stats")]
    public async Task<IActionResult> GetBranchStats(int id)
    {
        var isSuperAdmin = User.IsInRole("SuperAdmin");
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        int.TryParse(branchClaim, out var userBranchId);

        if (!isSuperAdmin && userBranchId != id)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "Branch not found"
            });
        }

        var result = await _repositoryWrapper.Branches.GetStatsAsync(id);
        if (!result.IsDone)
            return NotFound(result);

        return Ok(result);
    }

    [HttpPost("create-branch")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> CreateBranch([FromBody] BranchCreateDto dto)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var result = await _repositoryWrapper.Branches.CreateWithInitialAdminAsync(dto);
        if (!result.IsDone)
            return BadRequest(result);

        return Ok(result);
    }

    [HttpGet("current")]
    public async Task<IActionResult> GetCurrentBranch()
    {
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        int.TryParse(branchClaim, out var userBranchId);
        if (userBranchId <= 0 && User.IsSuperAdmin())
        {
            userBranchId = 1;
        }

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == userBranchId && !b.IsDeleted);
        if (branch == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "Branch not found"
            });
        }

        return Ok(new SingleObjectResponseModel<Branch>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Branch retrieved successfully",
            SingleObject = branch
        });
    }

    [HttpPost("settings")]
    [HttpPut("save-settings")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> UpdateSettings([FromBody] BranchSettingsDto dto)
    {
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        int.TryParse(branchClaim, out var userBranchId);
        if (userBranchId <= 0 && User.IsSuperAdmin())
        {
            userBranchId = 1;
        }

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == userBranchId && !b.IsDeleted);
        if (branch == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "الفرع غير موجود"
            });
        }

        // Anti-Reselling Security Protection:
        // The official branch name is strictly tied to the vendor's software license.
        // Ordinary workshop users/managers CANNOT change the licensed branch name under any circumstances.
        // Only the platform SuperAdmin can modify the official branch name!
        var isSuperAdmin = User.IsInRole("SuperAdmin");
        if (isSuperAdmin && !string.IsNullOrWhiteSpace(dto.Name))
        {
            branch.Name = dto.Name.Trim();
        }

        if (dto.ContactName != null) branch.ContactName = dto.ContactName;
        if (dto.ContactPhone != null) branch.ContactPhone = dto.ContactPhone;
        if (dto.ContactEmail != null) branch.ContactEmail = dto.ContactEmail;
        if (dto.LogoUrl != null) branch.LogoUrl = dto.LogoUrl;

        // Structured Document & Invoice Settings
        if (dto.Address != null) branch.Address = dto.Address;
        if (dto.TaxNumber != null) branch.TaxNumber = dto.TaxNumber;
        if (dto.CommercialRegister != null) branch.CommercialRegister = dto.CommercialRegister;
        if (dto.InvoiceTitle != null) branch.InvoiceTitle = dto.InvoiceTitle;
        if (dto.DefaultPaperSize != null) branch.DefaultPaperSize = dto.DefaultPaperSize;
        if (dto.ShowLogo.HasValue) branch.ShowLogo = dto.ShowLogo.Value;
        if (dto.ShowQR.HasValue) branch.ShowQR = dto.ShowQR.Value;
        if (dto.ShowCarDetails.HasValue) branch.ShowCarDetails = dto.ShowCarDetails.Value;
        if (dto.ShowMechanic.HasValue) branch.ShowMechanic = dto.ShowMechanic.Value;
        if (dto.ShowNotes.HasValue) branch.ShowNotes = dto.ShowNotes.Value;
        if (dto.FooterText != null) branch.FooterText = dto.FooterText;
        if (dto.WarrantyTermsText != null) branch.WarrantyTermsText = dto.WarrantyTermsText;
        if (dto.ThankYouMessage != null) branch.ThankYouMessage = dto.ThankYouMessage;
        if (dto.PrimaryColor != null) branch.PrimaryColor = dto.PrimaryColor;
        if (dto.NumberingPrefix != null) branch.NumberingPrefix = dto.NumberingPrefix;
        if (dto.InvoiceLanguage != null) branch.InvoiceLanguage = dto.InvoiceLanguage;
        if (dto.SignatureLines != null) branch.SignatureLines = dto.SignatureLines;
        if (dto.InvoiceProfilesJson != null)
        {
            try
            {
                using var _ = System.Text.Json.JsonDocument.Parse(dto.InvoiceProfilesJson);
                branch.InvoiceProfilesJson = dto.InvoiceProfilesJson;
            }
            catch (System.Text.Json.JsonException)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    ErrorCode = ErrorCatalog.ObjectNotFound,
                    IsDone = false,
                    ReturnMessage = "إعدادات أنواع الفواتير غير صالحة"
                });
            }
        }

        // Operational Thresholds
        if (dto.ExpiryAlertDays.HasValue && dto.ExpiryAlertDays.Value > 0) branch.ExpiryAlertDays = dto.ExpiryAlertDays.Value;
        if (dto.AutoPostExpiredDamage.HasValue) branch.AutoPostExpiredDamage = dto.AutoPostExpiredDamage.Value;
        if (dto.DamageApprovalThreshold.HasValue) branch.DamageApprovalThreshold = dto.DamageApprovalThreshold.Value;
        if (dto.MarginMinPercent.HasValue) branch.MarginMinPercent = dto.MarginMinPercent.Value;
        if (dto.MarginMaxPercent.HasValue) branch.MarginMaxPercent = dto.MarginMaxPercent.Value;
        if (dto.CostDiffWarnPercent.HasValue) branch.CostDiffWarnPercent = dto.CostDiffWarnPercent.Value;
        if (dto.ReturnWindowDays.HasValue) branch.ReturnWindowDays = dto.ReturnWindowDays.Value;
        if (dto.ReturnApprovalThreshold.HasValue) branch.ReturnApprovalThreshold = dto.ReturnApprovalThreshold.Value;

        if (!string.IsNullOrWhiteSpace(dto.Currency))
        {
            var curr = dto.Currency.Trim();
            branch.Currency = curr.Length > 10 ? curr.Substring(0, 10) : curr;
        }

        if (!string.IsNullOrWhiteSpace(dto.TimeZone))
        {
            var tz = dto.TimeZone.Trim();
            branch.TimeZone = tz.Length > 50 ? tz.Substring(0, 50) : tz;
        }

        if (!string.IsNullOrWhiteSpace(dto.IndustryTemplate))
        {
            // PostgreSQL column is character varying(50), guarantee safe length
            var template = dto.IndustryTemplate.Trim();
            branch.IndustryTemplate = template.Length > 50 ? template.Substring(0, 50) : template;
        }

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException dbEx)
        {
            var inner = dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.DataBaseFauiler,
                IsDone = false,
                ReturnMessage = $"خطأ في تحديث قاعدة البيانات: {inner}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.DataBaseFauiler,
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء الحفظ: {ex.Message}"
            });
        }

        return Ok(new SingleObjectResponseModel<Branch>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تم حفظ إعدادات وهوية الورشة بنجاح",
            SingleObject = branch
        });
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public override async Task<IActionResult> Update([FromRoute] string id, [FromBody] BranchUpdateDto updateDto)
    {
        return await base.Update(id, updateDto);
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "SuperAdmin")]
    public override async Task<IActionResult> Delete([FromRoute] string id)
    {
        if (!int.TryParse(id, out var branchId))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "معرف الفرع غير صالح." });

        var existingBranch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId);
        if (existingBranch == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الفرع غير موجود." });

        var activeUsersCount = await _context.Users.CountAsync(u => u.BranchId == branchId && !u.IsDeleted);
        var activeProductsCount = await _context.Products.CountAsync(p => p.BranchId == branchId && !p.IsDeleted);

        if (activeUsersCount > 0 || activeProductsCount > 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"لا يمكن حذف هذا الفرع لوجود ({activeUsersCount} مستخدمين، {activeProductsCount} أصناف مخزون) مرتبطة به حالياً. يرجى نقل أو تسوية الفرع أولاً."
            });
        }

        return await base.Delete(id);
    }

    [HttpPost("{id}/toggle-status")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> ToggleBranchStatus(int id)
    {
        var branch = await _repositoryWrapper.Branches.GetByIdAsync(id);
        if (branch == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "Branch not found"
            });
        }

        branch.IsActive = !branch.IsActive;
        branch.SuspendedDate = branch.IsActive ? null : DateTime.UtcNow;

        await _repositoryWrapper.SaveAsync();

        return Ok(new SingleObjectResponseModel
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = branch.IsActive ? "Branch activated successfully" : "Branch suspended successfully"
        });
    }
}
