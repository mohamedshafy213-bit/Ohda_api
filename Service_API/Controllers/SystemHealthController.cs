using Contracts.Interfaces.Repository;
using Contracts.Interfaces.Services;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.Services;

namespace Service_API.Controllers;

[Authorize(Roles = "SuperAdmin,Admin,Manager")]
[ApiController]
[Route("api/[controller]")]
public class SystemHealthController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IInventoryAllocationService _allocationService;
    private readonly Contracts.interfaces.Repository.IRepositoryWrapper _repositoryWrapper;
    private readonly IBranchClock _clock;

    public SystemHealthController(
        RepositoryContext context,
        IInventoryAllocationService allocationService,
        Contracts.interfaces.Repository.IRepositoryWrapper repositoryWrapper,
        IBranchClock? clock = null)
    {
        _context = context;
        _allocationService = allocationService;
        _repositoryWrapper = repositoryWrapper;
        _clock = clock ?? new BranchClock(context);
    }

    private int GetCurrentBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }

    [HttpGet("run")]
    public async Task<IActionResult> RunDiagnostics([FromQuery] int draftDaysThreshold = 3)
    {
        var branchId = GetCurrentBranchId();
        var branchToday = await _clock.GetLocalTodayAsync(branchId);
        var checks = new List<object>();

        var products = await _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Batches.Where(b => !b.IsDeleted))
            .Where(p => p.BranchId == branchId && !p.IsDeleted)
            .ToListAsync();

        var serialCounts = await _context.ProductItems
            .AsNoTracking()
            .Where(pi => pi.BranchId == branchId && !pi.IsDeleted && pi.Status == ProductItemStatus.InStock)
            .GroupBy(pi => pi.ProductId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        // 1. Products with stock > 0 not sellable in POS and why
        var posHiddenReasons = new List<string>();
        foreach (var p in products.Where(p => p.CurrentQuantity > 0))
        {
            if (p.CategoryId <= 0 || p.Category == null || p.Category.IsDeleted)
                posHiddenReasons.Add($"{p.Name} (بدون تصنيف نشط)");
            else if (!p.UnitPrice.HasValue || p.UnitPrice.Value <= 0)
                posHiddenReasons.Add($"{p.Name} (بدون سعر بيع)");
            else if (p.HasExpiryDate && p.Batches.Any(b => b.QuantityRemaining > 0) && p.Batches.All(b => b.QuantityRemaining <= 0 || (b.ExpiryDate.HasValue && b.ExpiryDate.Value.Date <= branchToday)))
                posHiddenReasons.Add($"{p.Name} (كافة الدفعات منتهية الصلاحية)");
        }
        checks.Add(new
        {
            Key = "pos_visibility",
            Title = "أصناف لها رصيد وغير جاهزة للبيع في نقطة البيع",
            Status = posHiddenReasons.Count == 0 ? "ok" : "error",
            Count = posHiddenReasons.Count,
            Details = posHiddenReasons.Take(10),
            FixRoute = "/ohda/products",
            FixLabel = "مراجعة الأصناف"
        });

        // 2. Products without a category
        var noCategory = products.Where(p => p.CategoryId <= 0 || p.Category == null || p.Category.IsDeleted).Select(p => p.Name).ToList();
        checks.Add(new
        {
            Key = "no_category",
            Title = "أصناف بدون تصنيف / فئة",
            Status = noCategory.Count == 0 ? "ok" : "error",
            Count = noCategory.Count,
            Details = noCategory.Take(10),
            FixRoute = "/ohda/products",
            FixLabel = "تعيين التصنيفات"
        });

        // 3. Products with stock > 0 but no price
        var noPrice = products.Where(p => p.CurrentQuantity > 0 && (!p.UnitPrice.HasValue || p.UnitPrice.Value <= 0)).Select(p => $"{p.Name} (رصيد {p.CurrentQuantity})").ToList();
        checks.Add(new
        {
            Key = "no_price",
            Title = "أصناف لها رصيد وبدون سعر بيع",
            Status = noPrice.Count == 0 ? "ok" : "error",
            Count = noPrice.Count,
            Details = noPrice.Take(10),
            FixRoute = "/ohda/pos",
            FixLabel = "تسعير الأصناف"
        });

        // 4. Quantity mismatch vs batches
        var batchMismatch = products.Where(p => Math.Abs(p.CurrentQuantity - p.Batches.Sum(b => b.QuantityRemaining)) > 0.001m)
            .Select(p => $"{p.Name}: مسجل={p.CurrentQuantity} | مجموع الدفعات={p.Batches.Sum(b => b.QuantityRemaining)}")
            .ToList();
        checks.Add(new
        {
            Key = "qty_mismatch",
            Title = "عدم تطابق رصيد الصنف مع مجموع الدفعات",
            Status = batchMismatch.Count == 0 ? "ok" : "error",
            Count = batchMismatch.Count,
            Details = batchMismatch.Take(10),
            CanAutoFix = true,
            FixAction = "sync_batches",
            FixLabel = "مزامنة الأرصدة من الدفعات"
        });

        // 5. Expired batches not yet written off
        var expiredBatches = products.SelectMany(p => p.Batches.Where(b => b.QuantityRemaining > 0 && b.ExpiryDate.HasValue && b.ExpiryDate.Value.Date <= branchToday)
            .Select(b => $"{p.Name} - دفعة {b.BatchCode} (كمية: {b.QuantityRemaining})"))
            .ToList();
        checks.Add(new
        {
            Key = "expired_batches",
            Title = "دفعات منتهية الصلاحية لم تُكهّن كتالف",
            Status = expiredBatches.Count == 0 ? "ok" : "error",
            Count = expiredBatches.Count,
            Details = expiredBatches.Take(10),
            FixRoute = "/ohda/damage",
            FixLabel = "تسجيل التالف"
        });

        // 6. Serialized units missing serials
        var missingSerials = new List<string>();
        foreach (var p in products.Where(p => p.TrackSerialNumbers && p.CurrentQuantity > 0))
        {
            int inStockSer = serialCounts.TryGetValue(p.Id, out int c) ? c : 0;
            int missing = (int)p.CurrentQuantity - inStockSer;
            if (missing > 0) missingSerials.Add($"{p.Name} (ناقص {missing} سيريال)");
        }
        checks.Add(new
        {
            Key = "missing_serials",
            Title = "أصناف تتطلب سيريال وبها وحدات ناقصة أرقام تسلسلية",
            Status = missingSerials.Count == 0 ? "ok" : "warning",
            Count = missingSerials.Count,
            Details = missingSerials.Take(10),
            FixRoute = "/ohda/products",
            FixLabel = "استكمال السيريالات"
        });

        // 7. Negative or inconsistent stock
        var negativeStock = products.Where(p => p.CurrentQuantity < 0 || p.Batches.Any(b => b.QuantityRemaining < 0))
            .Select(p => $"{p.Name} ({p.CurrentQuantity})")
            .ToList();
        checks.Add(new
        {
            Key = "negative_stock",
            Title = "أرصدة سالبة أو شاذة",
            Status = negativeStock.Count == 0 ? "ok" : "error",
            Count = negativeStock.Count,
            Details = negativeStock.Take(10),
            FixRoute = "/ohda/inventory",
            FixLabel = "مراجعة المخزون"
        });

        // 8. Open drafts older than N days (or previous open drawers)
        var oldDrawers = await _context.DailyClosings
            .AsNoTracking()
            .Where(d => d.BranchId == branchId && !d.IsDeleted && d.Status == CashDrawerStatus.Open && d.ClosingDate.Date < branchToday)
            .Select(d => $"وردية مفتوحة منذ {d.ClosingDate:yyyy-MM-dd} (بواسطة: {d.OpenedByUserName})")
            .ToListAsync();
        checks.Add(new
        {
            Key = "old_drawers",
            Title = "أدراج نقدية مفتوحة من أيام سابقة ولم تُغلق",
            Status = oldDrawers.Count == 0 ? "ok" : "warning",
            Count = oldDrawers.Count,
            Details = oldDrawers.Take(10),
            FixRoute = "/ohda/finance",
            FixLabel = "إغلاق الدرج"
        });

        // 9. Past-date bookings without a job
        var staleBookings = await _context.Bookings
            .AsNoTracking()
            .Include(b => b.Client)
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.BookingDate.Date < branchToday &&
                        (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Arrived) &&
                        !_context.JobCards.Any(j => j.BookingId == b.Id && !j.IsDeleted))
            .Select(b => $"حجز #{b.BookingNumber} بتاريخ {b.BookingDate:yyyy-MM-dd} - {b.Client!.Name}")
            .ToListAsync();
        checks.Add(new
        {
            Key = "stale_bookings",
            Title = "حجوزات سابقة لم يتم تحويلها لأمر شغل أو إلغاؤها",
            Status = staleBookings.Count == 0 ? "ok" : "warning",
            Count = staleBookings.Count,
            Details = staleBookings.Take(10),
            FixRoute = "/ohda/bookings-calendar",
            FixLabel = "مراجعة الحجوزات"
        });

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "اكتمل فحص سلامة النظام.",
            SingleObject = new
            {
                CheckedAt = _clock.UtcNow,
                TotalChecks = checks.Count,
                PassedChecks = checks.Count(c => ((dynamic)c).Status == "ok"),
                Checks = checks
            }
        });
    }

    [HttpPost("fix-stock-sync")]
    public async Task<IActionResult> FixStockSync()
    {
        var branchId = GetCurrentBranchId();
        var products = await _context.Products
            .Include(p => p.Batches.Where(b => !b.IsDeleted))
            .Where(p => p.BranchId == branchId && !p.IsDeleted)
            .ToListAsync();

        int fixedCount = 0;
        foreach (var p in products)
        {
            decimal batchSum = p.Batches.Sum(b => b.QuantityRemaining);
            if (Math.Abs(p.CurrentQuantity - batchSum) > 0.001m)
            {
                p.CurrentQuantity = batchSum;
                p.LastUpdate = _clock.UtcNow;
                var inv = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == p.Id && i.BranchId == branchId && !i.IsDeleted);
                if (inv != null)
                {
                    inv.Quantity = batchSum;
                    inv.LastUpdate = _clock.UtcNow;
                }
                fixedCount++;
            }
        }

        await _context.SaveChangesAsync();
        _repositoryWrapper.Products.InvalidateCache();
        _repositoryWrapper.Inventories.InvalidateCache();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = fixedCount > 0
                ? $"تمت مزامنة أرصدة {fixedCount} صنف لتتطابق تماماً مع مجموع الدفعات."
                : "جميع أرصدة الأصناف متطابقة بالفعل مع الدفعات."
        });
    }

    [HttpPost("pos-self-test")]
    public async Task<IActionResult> PosSelfTest()
    {
        var branchId = GetCurrentBranchId();
        var sw = System.Diagnostics.Stopwatch.StartNew();

        var activeDrawer = await _context.DailyClosings
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

        var sellableProduct = await _context.Products
            .AsNoTracking()
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.CurrentQuantity >= 1 && p.UnitPrice > 0)
            .FirstOrDefaultAsync();

        bool dryRunSuccess = false;
        string dryRunMessage = "";

        if (sellableProduct != null)
        {
            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var res = await _allocationService.AllocateAndDeductSaleAsync(
                    branchId,
                    new List<Contracts.DTOs.Inventory.SalePostingItemRequest>
                    {
                        new() { ProductId = sellableProduct.Id, Quantity = 1, PackageMultiplier = 1 }
                    },
                    "POS_SELF_TEST",
                    0,
                    "DRY-RUN-TEST",
                    "اختبار ذاتي",
                    User.Identity?.Name ?? "SystemTest"
                );
                dryRunSuccess = res.Success;
                dryRunMessage = res.Success
                    ? $"تمت محاكاة بيع وحدة من '{sellableProduct.Name}' بنجاح والتراجع الفوري (Rollback)."
                    : (res.ErrorMessage ?? "فشلت محاكاة الصرف.");
                await tx.RollbackAsync();
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                dryRunSuccess = false;
                dryRunMessage = ex.Message;
            }
        }
        else
        {
            dryRunMessage = "لا يوجد صنف متاح برصيد وسعر بيع لتنفيذ البيع التجريبي.";
        }

        sw.Stop();
        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "اكتمل الاختبار الذاتي لنقطة البيع.",
            SingleObject = new
            {
                DurationMs = sw.ElapsedMilliseconds,
                DrawerOpen = activeDrawer != null,
                HasSellableProduct = sellableProduct != null,
                DryRunPassed = dryRunSuccess,
                DryRunMessage = dryRunMessage
            }
        });
    }
}
