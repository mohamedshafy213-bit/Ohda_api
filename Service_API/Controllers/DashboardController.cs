using Contracts.DTOs.DashBoard;
using Contracts.Interfaces.Services;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Service_API.Services;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class DashboardController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IMemoryCache _memoryCache;
    private readonly IBranchClock _clock;

    public DashboardController(RepositoryContext context, IMemoryCache memoryCache, IBranchClock? clock = null)
    {
        _context = context;
        _memoryCache = memoryCache;
        _clock = clock ?? new BranchClock(context);
    }

    [HttpGet]
    [HttpGet("product-status")]
    public async Task<IActionResult> GetProductStatusDashboard()
    {
        var branchId = _context.CurrentBranchId ?? 0;
        var cacheKey = $"Dashboard_ProductStatus_{branchId}";

        if (_memoryCache.TryGetValue(cacheKey, out ProductDashboardDto? cachedDto) && cachedDto != null)
        {
            return Ok(new SingleObjectResponseModel<ProductDashboardDto>
            {
                IsDone = true,
                ReturnMessage = "Product and inventory status dashboard retrieved successfully.",
                SingleObject = cachedDto
            });
        }

        var totalCategories = await _context.Categories.AsNoTracking().CountAsync(c => !c.IsDeleted);
        var totalSuppliers = await _context.Suppliers.AsNoTracking().CountAsync(s => !s.IsDeleted);
        var totalProducts = await _context.Products.AsNoTracking().CountAsync(p => !p.IsDeleted);

        var inventoryStats = await _context.Inventories
            .AsNoTracking()
            .Where(i => !i.IsDeleted)
            .GroupBy(i => 1)
            .Select(g => new
            {
                TotalStockQuantity = g.Sum(i => i.Quantity),
                TotalStockValue = g.Sum(i => (decimal?)i.Quantity * (i.Product != null ? i.Product.UnitPrice ?? 0 : 0)) ?? 0,
                LowStockCount = g.Count(i => i.Quantity <= i.MinStock && i.Quantity > 0),
                OutOfStockCount = g.Count(i => i.Quantity == 0)
            })
            .FirstOrDefaultAsync();

        decimal totalStockQuantity = inventoryStats?.TotalStockQuantity ?? 0m;
        decimal totalStockValue = inventoryStats?.TotalStockValue ?? 0;
        int lowStockCount = inventoryStats?.LowStockCount ?? 0;
        int outOfStockCount = inventoryStats?.OutOfStockCount ?? 0;

        int pendingExitRequestsCount = await _context.ProductExitRequests
            .AsNoTracking()
            .CountAsync(r => !r.IsDeleted && r.Status == RequestStatus.Pending);

        var categoryDistribution = await _context.Products
            .AsNoTracking()
            .Where(p => !p.IsDeleted && p.Category != null)
            .GroupBy(p => p.Category!.Name)
            .Select(g => new CategoryCountDto
            {
                CategoryName = g.Key,
                ProductCount = g.Count()
            })
            .ToListAsync();

        var supplierDistribution = await _context.Products
            .AsNoTracking()
            .Where(p => !p.IsDeleted && p.Supplier != null)
            .GroupBy(p => p.Supplier!.CompanyName)
            .Select(g => new SupplierCountDto
            {
                SupplierName = g.Key,
                ProductCount = g.Count()
            })
            .ToListAsync();

        var lowStockAlerts = await _context.Inventories
            .AsNoTracking()
            .Where(i => !i.IsDeleted && i.Quantity <= i.MinStock && i.Product != null && !i.Product.IsDeleted)
            .OrderBy(i => i.Quantity)
            .Take(50)
            .Select(i => new LowStockItemDto
            {
                ProductId = i.ProductId,
                ProductName = i.Product!.Name,
                SKU = i.Product.SKU,
                Barcode = i.Product.Barcode,
                CurrentQuantity = i.Quantity,
                MinStock = i.MinStock
            })
            .ToListAsync();

        var dashboardDto = new ProductDashboardDto
        {
            TotalProducts = totalProducts,
            TotalCategories = totalCategories,
            TotalSuppliers = totalSuppliers,
            TotalStockQuantity = totalStockQuantity,
            TotalStockValue = totalStockValue,
            LowStockProductsCount = lowStockCount,
            OutOfStockProductsCount = outOfStockCount,
            PendingExitRequestsCount = pendingExitRequestsCount,
            ProductsByCategory = categoryDistribution,
            ProductsBySupplier = supplierDistribution,
            LowStockAlerts = lowStockAlerts
        };

        _memoryCache.Set(cacheKey, dashboardDto, TimeSpan.FromMinutes(2));

        return Ok(new SingleObjectResponseModel<ProductDashboardDto>
        {
            IsDone = true,
            ReturnMessage = "Product and inventory status dashboard retrieved successfully.",
            SingleObject = dashboardDto
        });
    }

    [HttpGet("financial-summary")]
    public async Task<IActionResult> GetFinancialSummary([FromQuery] int? month = null, [FromQuery] int? year = null)
    {
        var branchId = _context.CurrentBranchId ?? 0;
        var localNow = await _clock.GetLocalNowAsync(branchId);
        int targetMonth = month ?? localNow.Month;
        int targetYear = year ?? localNow.Year;

        var todayLocal = localNow.Date;
        var todayStartUtc = await _clock.ToUtcAsync(branchId, todayLocal);
        var todayEndUtc = (await _clock.ToUtcAsync(branchId, todayLocal.AddDays(1))).AddTicks(-1);

        var monthLocalStart = new DateTime(targetYear, targetMonth, 1);
        var monthStartUtc = await _clock.ToUtcAsync(branchId, monthLocalStart);
        var monthEndUtc = (await _clock.ToUtcAsync(branchId, monthLocalStart.AddMonths(1))).AddTicks(-1);

        var queryStartUtc = monthStartUtc < todayStartUtc.AddDays(-6) ? monthStartUtc : todayStartUtc.AddDays(-6);
        var queryEndUtc = monthEndUtc > todayEndUtc ? monthEndUtc : todayEndUtc;

        // 1. JobCard Payments received in range (strictly excluding historical & cancelled/deleted job cards)
        var jobPayments = await _context.JobCardPayments
            .AsNoTracking()
            .Include(p => p.JobCard)
            .Where(p => !p.IsDeleted &&
                        (branchId <= 0 || p.BranchId == branchId) &&
                        p.JobCard != null && !p.JobCard.IsDeleted && !p.JobCard.IsHistorical && p.JobCard.Status != JobCardStatus.Cancelled &&
                        p.PaymentDate >= queryStartUtc && p.PaymentDate <= queryEndUtc)
            .Select(p => new { p.Amount, p.PaymentMethod, p.PaymentDate })
            .ToListAsync();

        // 2. Client direct debt payments received in range
        var clientPayments = await _context.ClientPayments
            .AsNoTracking()
            .Where(p => !p.IsDeleted &&
                        (branchId <= 0 || p.BranchId == branchId) &&
                        p.PaymentDate >= queryStartUtc && p.PaymentDate <= queryEndUtc)
            .Select(p => new { p.Amount, p.PaymentMethod, p.PaymentDate })
            .ToListAsync();

        // 3. POS Invoices in range
        var posInvoices = await _context.PosInvoices
            .AsNoTracking()
            .Where(i => !i.IsDeleted &&
                        (branchId <= 0 || i.BranchId == branchId) &&
                        i.InsertDate.HasValue && i.InsertDate.Value >= queryStartUtc && i.InsertDate.Value <= queryEndUtc)
            .Select(i => new { i.NetAmount, i.PaidAmount, i.PaymentMethod, Date = i.InsertDate!.Value })
            .ToListAsync();

        // 4. Non-historical JobCards invoiced in range (for Invoiced KPIs & legacy fallback)
        var liveJobsInRange = await _context.JobCards
            .AsNoTracking()
            .Include(j => j.Payments)
            .Where(j => !j.IsDeleted && !j.IsHistorical && j.Status != JobCardStatus.Cancelled &&
                        (branchId <= 0 || j.BranchId == branchId) &&
                        ((j.BusinessDate.HasValue && j.BusinessDate.Value >= queryStartUtc && j.BusinessDate.Value <= queryEndUtc) ||
                         (!j.BusinessDate.HasValue && j.InsertDate.HasValue && j.InsertDate.Value >= queryStartUtc && j.InsertDate.Value <= queryEndUtc)))
            .Select(j => new
            {
                j.TotalAmount,
                j.PaidAmount,
                j.PaymentMethod,
                Date = j.BusinessDate ?? j.InsertDate!.Value,
                HasPaymentRows = j.Payments.Any(p => !p.IsDeleted)
            })
            .ToListAsync();

        // 5. Expenses in range
        var expensesInRange = await _context.Expenses
            .AsNoTracking()
            .Where(e => !e.IsDeleted &&
                        (branchId <= 0 || e.BranchId == branchId) &&
                        e.ExpenseDate >= queryStartUtc && e.ExpenseDate <= queryEndUtc)
            .Select(e => new { e.Amount, e.ExpenseType, e.ExpenseDate })
            .ToListAsync();

        decimal SumPaymentsInWindow(DateTime startUtc, DateTime endUtc, PaymentMethod? filterMethod = null)
        {
            bool MethodMatch(PaymentMethod m) =>
                filterMethod == null ||
                (filterMethod == PaymentMethod.Card ? (m == PaymentMethod.Card || m == PaymentMethod.BankTransfer) : m == filterMethod.Value);

            var jp = jobPayments.Where(p => p.PaymentDate >= startUtc && p.PaymentDate <= endUtc && MethodMatch(p.PaymentMethod)).Sum(p => p.Amount);
            var cp = clientPayments.Where(p => p.PaymentDate >= startUtc && p.PaymentDate <= endUtc && MethodMatch(p.PaymentMethod)).Sum(p => p.Amount);
            var pos = posInvoices.Where(i => i.Date >= startUtc && i.Date <= endUtc && MethodMatch(i.PaymentMethod)).Sum(i => i.PaidAmount);
            var legacy = liveJobsInRange.Where(j => !j.HasPaymentRows && j.PaidAmount > 0 && j.Date >= startUtc && j.Date <= endUtc && MethodMatch(j.PaymentMethod ?? PaymentMethod.Cash)).Sum(j => j.PaidAmount);
            return jp + cp + pos + legacy;
        }

        var todayJobPay = jobPayments.Where(p => p.PaymentDate >= todayStartUtc && p.PaymentDate <= todayEndUtc).Sum(p => p.Amount)
                        + liveJobsInRange.Where(j => !j.HasPaymentRows && j.PaidAmount > 0 && j.Date >= todayStartUtc && j.Date <= todayEndUtc).Sum(j => j.PaidAmount);
        var todayClientPay = clientPayments.Where(p => p.PaymentDate >= todayStartUtc && p.PaymentDate <= todayEndUtc).Sum(p => p.Amount);
        var todayPosPay = posInvoices.Where(i => i.Date >= todayStartUtc && i.Date <= todayEndUtc).Sum(i => i.PaidAmount);
        var todayCollected = todayJobPay + todayClientPay + todayPosPay;
        var todayInvoiced = liveJobsInRange.Where(j => j.Date >= todayStartUtc && j.Date <= todayEndUtc).Sum(j => j.TotalAmount)
                          + posInvoices.Where(i => i.Date >= todayStartUtc && i.Date <= todayEndUtc).Sum(i => i.NetAmount);
        var todayExpenses = expensesInRange.Where(e => e.ExpenseDate >= todayStartUtc && e.ExpenseDate <= todayEndUtc).Sum(e => e.Amount);

        var monthJobPay = jobPayments.Where(p => p.PaymentDate >= monthStartUtc && p.PaymentDate <= monthEndUtc).Sum(p => p.Amount)
                        + liveJobsInRange.Where(j => !j.HasPaymentRows && j.PaidAmount > 0 && j.Date >= monthStartUtc && j.Date <= monthEndUtc).Sum(j => j.PaidAmount);
        var monthClientPay = clientPayments.Where(p => p.PaymentDate >= monthStartUtc && p.PaymentDate <= monthEndUtc).Sum(p => p.Amount);
        var monthPosPay = posInvoices.Where(i => i.Date >= monthStartUtc && i.Date <= monthEndUtc).Sum(i => i.PaidAmount);
        var monthCollected = monthJobPay + monthClientPay + monthPosPay;
        var monthInvoiced = liveJobsInRange.Where(j => j.Date >= monthStartUtc && j.Date <= monthEndUtc).Sum(j => j.TotalAmount)
                          + posInvoices.Where(i => i.Date >= monthStartUtc && i.Date <= monthEndUtc).Sum(i => i.NetAmount);
        var monthExpenses = expensesInRange.Where(e => e.ExpenseDate >= monthStartUtc && e.ExpenseDate <= monthEndUtc).Sum(e => e.Amount);

        var unpaidBalances = await _context.JobCards
            .AsNoTracking()
            .Where(j => !j.IsDeleted && !j.IsHistorical && j.Status != JobCardStatus.Cancelled && (branchId <= 0 || j.BranchId == branchId))
            .SumAsync(j => (decimal?)j.RemainingBalance) ?? 0m;

        var openJobsCount = await _context.JobCards
            .AsNoTracking()
            .CountAsync(j => !j.IsDeleted && !j.IsHistorical && (j.Status == JobCardStatus.Open || j.Status == JobCardStatus.Done) && (branchId <= 0 || j.BranchId == branchId));

        var dailyChart = new List<object>();
        for (int i = 6; i >= 0; i--)
        {
            var dLocal = todayLocal.AddDays(-i);
            var dStart = await _clock.ToUtcAsync(branchId, dLocal);
            var dEnd = (await _clock.ToUtcAsync(branchId, dLocal.AddDays(1))).AddTicks(-1);
            var dIncome = SumPaymentsInWindow(dStart, dEnd);
            var dExpense = expensesInRange.Where(e => e.ExpenseDate >= dStart && e.ExpenseDate <= dEnd).Sum(e => e.Amount);
            dailyChart.Add(new
            {
                date = dLocal.ToString("yyyy-MM-dd"),
                income = dIncome,
                expense = dExpense
            });
        }

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم حساب الملخص المالي لليوم والشهر بدقة بنجاح.",
            SingleObject = new
            {
                todayDate = todayLocal.ToString("yyyy-MM-dd"),
                month = targetMonth,
                year = targetYear,
                todaySales = todayCollected,
                todayInvoiced,
                todayJobPayments = todayJobPay,
                todayClientPayments = todayClientPay,
                todayPosSales = todayPosPay,
                todayCashPayments = SumPaymentsInWindow(todayStartUtc, todayEndUtc, PaymentMethod.Cash),
                todayCardPayments = SumPaymentsInWindow(todayStartUtc, todayEndUtc, PaymentMethod.Card),
                todayInstaPayPayments = SumPaymentsInWindow(todayStartUtc, todayEndUtc, PaymentMethod.InstaPay),
                todayExpenses,
                monthSales = monthCollected,
                monthInvoiced,
                monthJobPayments = monthJobPay,
                monthClientPayments = monthClientPay,
                monthPosSales = monthPosPay,
                monthCashPayments = SumPaymentsInWindow(monthStartUtc, monthEndUtc, PaymentMethod.Cash),
                monthCardPayments = SumPaymentsInWindow(monthStartUtc, monthEndUtc, PaymentMethod.Card),
                monthInstaPayPayments = SumPaymentsInWindow(monthStartUtc, monthEndUtc, PaymentMethod.InstaPay),
                monthExpenses,
                netProfit = monthCollected - monthExpenses,
                unpaidBalances,
                openJobsCount,
                dailyChart
            }
        });
    }
}
