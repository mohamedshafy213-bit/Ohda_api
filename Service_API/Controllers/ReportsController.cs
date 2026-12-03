using System.Security.Claims;
using Contracts.DTOs.Reports;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ReportsController : ControllerBase
{
    private readonly RepositoryContext _context;

    public ReportsController(RepositoryContext context)
    {
        _context = context;
    }

    private int GetUserBranchId()
    {
        var branchClaim = User.FindFirst("BranchId")?.Value;
        if (!string.IsNullOrEmpty(branchClaim) && int.TryParse(branchClaim, out int branchId))
            return branchId;
        return 1;
    }

    // ==========================================
    // 1. Overall CRM & Workshop KPIs
    // ==========================================

    [HttpGet("kpis")]
    public async Task<IActionResult> GetSummaryKpis()
    {
        var branchId = GetUserBranchId();
        var today = DateTime.UtcNow.Date;

        var totalCustomers = await _context.Clients
            .CountAsync(c => c.BranchId == branchId && !c.IsDeleted);

        var totalVehicles = await _context.Vehicles
            .CountAsync(v => v.BranchId == branchId && !v.IsDeleted);

        var totalRevenue = await _context.JobCards
            .Where(j => j.BranchId == branchId && !j.IsDeleted && !j.IsHistorical && j.Status != JobCardStatus.Cancelled)
            .SumAsync(j => (decimal?)j.TotalAmount) ?? 0m;

        var totalReceivables = await _context.Clients
            .Where(c => c.BranchId == branchId && !c.IsDeleted && c.CurrentBalance > 0)
            .SumAsync(c => (decimal?)c.CurrentBalance) ?? 0m;

        var activeBookingsToday = await _context.Bookings
            .CountAsync(b => b.BranchId == branchId && !b.IsDeleted && b.BookingDate.Date == today && b.Status != BookingStatus.Cancelled);

        var dueReminders = await _context.ServiceReminders
            .CountAsync(r => r.BranchId == branchId && !r.IsDeleted && r.Status == ReminderStatus.Pending && r.DueDate.Date <= today);

        var openFollowUps = await _context.FollowUpTasks
            .CountAsync(t => t.BranchId == branchId && !t.IsDeleted && t.Status == FollowUpStatus.Open);

        var kpis = new CrmSummaryKpisDto
        {
            TotalCustomers = totalCustomers,
            TotalVehicles = totalVehicles,
            TotalRevenue = totalRevenue,
            TotalReceivables = totalReceivables,
            ActiveBookingsToday = activeBookingsToday,
            DueRemindersCount = dueReminders,
            OpenFollowUpsCount = openFollowUps
        };

        return Ok(new SingleObjectResponseModel<CrmSummaryKpisDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب مؤشرات تقارير CRM بنجاح",
            SingleObject = kpis
        });
    }

    // ==========================================
    // 2. Customers Spending & Retention Report
    // ==========================================

    [HttpGet("customers-spending")]
    public async Task<IActionResult> GetCustomerSpendingReport(
        [FromQuery] int? inactiveMonths = null,
        [FromQuery] string? search = null)
    {
        var branchId = GetUserBranchId();
        var now = DateTime.UtcNow;

        var query = _context.Clients
            .Include(c => c.JobCards.Where(j => !j.IsDeleted && !j.IsHistorical && j.Status != JobCardStatus.Cancelled))
            .Where(c => c.BranchId == branchId && !c.IsDeleted);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(c => c.Name.ToLower().Contains(s) || c.Phone.Contains(s));
        }

        var clients = await query.ToListAsync();

        var list = clients.Select(c =>
        {
            var validJobs = c.JobCards ?? new List<Entities.Models.Tables.JobCard>();
            var totalSpent = validJobs.Sum(j => j.TotalAmount);
            var totalPaid = validJobs.Sum(j => j.PaidAmount);
            var lastJob = validJobs.OrderByDescending(j => j.InsertDate).FirstOrDefault();
            var lastVisitDate = lastJob?.InsertDate;
            var daysSinceLast = lastVisitDate.HasValue ? (int)(now - lastVisitDate.Value).TotalDays : 999;
            var isInactive = lastVisitDate.HasValue
                ? (inactiveMonths.HasValue && daysSinceLast >= (inactiveMonths.Value * 30))
                : true;

            return new CustomerSpendingReportItemDto
            {
                ClientId = c.Id,
                ClientName = c.Name,
                Phone = c.Phone,
                ClientType = c.Type == ClientType.Company ? "شركة / أسطول" : "أفراد",
                TotalSpent = totalSpent,
                TotalPaid = totalPaid,
                RemainingBalance = c.CurrentBalance,
                VisitsCount = validJobs.Count,
                LastVisitDate = lastVisitDate,
                DaysSinceLastVisit = daysSinceLast,
                IsInactive = isInactive
            };
        }).ToList();

        if (inactiveMonths.HasValue && inactiveMonths.Value > 0)
        {
            list = list.Where(x => x.IsInactive).OrderByDescending(x => x.DaysSinceLastVisit).ToList();
        }
        else
        {
            list = list.OrderByDescending(x => x.TotalSpent).ToList();
        }

        return Ok(new ListOfObjectsResponseModel<CustomerSpendingReportItemDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تقرير إنفاق وولاء العملاء بنجاح",
            Objects = list,
            TotalCount = list.Count
        });
    }

    // ==========================================
    // 3. Customer Acquisition Monthly Trend
    // ==========================================

    [HttpGet("customer-acquisition")]
    public async Task<IActionResult> GetCustomerAcquisition([FromQuery] int months = 6)
    {
        var branchId = GetUserBranchId();
        var startDate = DateTime.UtcNow.AddMonths(-months).Date;

        var clients = await _context.Clients
            .Where(c => c.BranchId == branchId && !c.IsDeleted && c.InsertDate >= startDate)
            .ToListAsync();

        var jobs = await _context.JobCards
            .Where(j => j.BranchId == branchId && !j.IsDeleted && j.InsertDate >= startDate)
            .ToListAsync();

        var result = new List<CustomerAcquisitionItemDto>();

        for (int i = months - 1; i >= 0; i--)
        {
            var targetMonth = DateTime.UtcNow.AddMonths(-i);
            var m = targetMonth.Month;
            var y = targetMonth.Year;

            var newClientsCount = clients.Count(c => c.InsertDate?.Month == m && c.InsertDate?.Year == y);
            var visitsCount = jobs.Count(j => j.InsertDate?.Month == m && j.InsertDate?.Year == y);

            result.Add(new CustomerAcquisitionItemDto
            {
                Month = m,
                Year = y,
                MonthName = targetMonth.ToString("MMMM yyyy"),
                NewCustomersCount = newClientsCount,
                VisitsCount = visitsCount
            });
        }

        return Ok(new ListOfObjectsResponseModel<CustomerAcquisitionItemDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تقرير نمو العملاء والزيارات بنجاح",
            Objects = result
        });
    }

    // ==========================================
    // 4. Bookings & Bay Utilization Report
    // ==========================================

    [HttpGet("bookings-analytics")]
    public async Task<IActionResult> GetBookingsAnalytics([FromQuery] DateTime? fromDate = null, [FromQuery] DateTime? toDate = null)
    {
        var branchId = GetUserBranchId();
        var from = fromDate.HasValue ? DateTime.SpecifyKind(fromDate.Value.Date, DateTimeKind.Utc) : DateTime.UtcNow.AddDays(-30).Date;
        var to = toDate.HasValue ? DateTime.SpecifyKind(toDate.Value.Date, DateTimeKind.Utc) : DateTime.UtcNow.Date;

        var bookings = await _context.Bookings
            .Include(b => b.Bay)
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.BookingDate.Date >= from && b.BookingDate.Date <= to)
            .ToListAsync();

        int total = bookings.Count;
        int completed = bookings.Count(b => b.Status == BookingStatus.Completed);
        int inProgress = bookings.Count(b => b.Status == BookingStatus.InProgress);
        int confirmed = bookings.Count(b => b.Status == BookingStatus.Confirmed);
        int cancelled = bookings.Count(b => b.Status == BookingStatus.Cancelled);
        int noShow = bookings.Count(b => b.Status == BookingStatus.NoShow);

        double noShowRate = total > 0 ? Math.Round(((double)noShow / total) * 100, 1) : 0;

        // Breakdown by Source
        var bySource = bookings
            .GroupBy(b => b.Source)
            .Select(g => new BookingSourceStatDto
            {
                SourceName = g.Key switch
                {
                    BookingSource.Phone => "هاتفياً",
                    BookingSource.WalkIn => "حضور مباشر",
                    BookingSource.Online => "رابط الحجز",
                    BookingSource.WhatsApp => "واتساب",
                    _ => "أخرى"
                },
                Count = g.Count(),
                Percentage = total > 0 ? Math.Round(((double)g.Count() / total) * 100, 1) : 0
            })
            .OrderByDescending(s => s.Count)
            .ToList();

        // Breakdown by Bay
        var bays = await _context.Bays.Where(b => b.BranchId == branchId && !b.IsDeleted).ToListAsync();
        int daysCount = Math.Max(1, (int)(to - from).TotalDays + 1);
        double totalAvailableHoursPerBay = daysCount * 12.0; // 12 working hours per day

        var byBay = bays.Select(bay =>
        {
            var bayBookings = bookings.Where(b => b.BayId == bay.Id && b.Status != BookingStatus.Cancelled).ToList();
            double bookedHours = bayBookings.Sum(b => b.DurationMinutes) / 60.0;
            double util = totalAvailableHoursPerBay > 0 ? Math.Min(100.0, Math.Round((bookedHours / totalAvailableHoursPerBay) * 100, 1)) : 0;

            return new BayUtilizationStatDto
            {
                BayId = bay.Id,
                BayName = bay.Name,
                BookingsCount = bayBookings.Count,
                TotalBookedHours = Math.Round(bookedHours, 1),
                UtilizationPercentage = util
            };
        }).OrderByDescending(b => b.UtilizationPercentage).ToList();

        // Daily trend
        var dailyTrend = bookings
            .GroupBy(b => b.BookingDate.Date)
            .Select(g => new DailyBookingTrendDto
            {
                Date = g.Key,
                FormattedDate = g.Key.ToString("yyyy-MM-dd"),
                BookingsCount = g.Count(),
                CompletedCount = g.Count(b => b.Status == BookingStatus.Completed)
            })
            .OrderBy(d => d.Date)
            .ToList();

        var report = new BookingsReportDto
        {
            TotalBookings = total,
            ConfirmedCount = confirmed,
            InProgressCount = inProgress,
            CompletedCount = completed,
            CancelledCount = cancelled,
            NoShowCount = noShow,
            NoShowRate = noShowRate,
            BySource = bySource,
            ByBay = byBay,
            DailyTrend = dailyTrend
        };

        return Ok(new SingleObjectResponseModel<BookingsReportDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تقرير تحليل الحجوزات والرافعات بنجاح",
            SingleObject = report
        });
    }

    // ==========================================
    // 5. Service Reminders Conversion Report
    // ==========================================

    [HttpGet("reminders-conversion")]
    public async Task<IActionResult> GetRemindersConversionReport([FromQuery] DateTime? fromDate = null, [FromQuery] DateTime? toDate = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.ServiceReminders
            .Include(r => r.WorkshopService)
            .Where(r => r.BranchId == branchId && !r.IsDeleted);

        if (fromDate.HasValue)
        {
            var f = DateTime.SpecifyKind(fromDate.Value.Date, DateTimeKind.Utc);
            query = query.Where(r => r.InsertDate >= f);
        }
        if (toDate.HasValue)
        {
            var t = DateTime.SpecifyKind(toDate.Value.Date, DateTimeKind.Utc);
            query = query.Where(r => r.InsertDate <= t);
        }

        var reminders = await query.ToListAsync();

        int total = reminders.Count;
        int pending = reminders.Count(r => r.Status == ReminderStatus.Pending);
        int contacted = reminders.Count(r => r.Status == ReminderStatus.Contacted);
        int booked = reminders.Count(r => r.Status == ReminderStatus.Booked);
        int dismissed = reminders.Count(r => r.Status == ReminderStatus.Dismissed);

        double conversionRate = total > 0 ? Math.Round(((double)booked / total) * 100, 1) : 0;

        var byService = reminders
            .GroupBy(r => new { r.WorkshopServiceId, ServiceName = r.WorkshopService?.Name ?? "خدمة دورية" })
            .Select(g => new ServiceReminderConversionStatDto
            {
                WorkshopServiceId = g.Key.WorkshopServiceId,
                ServiceName = g.Key.ServiceName,
                TotalReminders = g.Count(),
                BookedCount = g.Count(r => r.Status == ReminderStatus.Booked),
                ConversionRate = g.Any() ? Math.Round(((double)g.Count(r => r.Status == ReminderStatus.Booked) / g.Count()) * 100, 1) : 0
            })
            .OrderByDescending(s => s.TotalReminders)
            .ToList();

        var report = new RemindersConversionReportDto
        {
            TotalReminders = total,
            PendingCount = pending,
            ContactedCount = contacted,
            BookedCount = booked,
            DismissedCount = dismissed,
            ConversionRate = conversionRate,
            ByService = byService
        };

        return Ok(new SingleObjectResponseModel<RemindersConversionReportDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تقرير تحويل التذكيرات إلى حجوزات بنجاح",
            SingleObject = report
        });
    }

    // ==========================================
    // 6. Stock by Category Report
    // ==========================================

    [HttpGet("stock-by-category")]
    public async Task<IActionResult> GetStockByCategoryReport()
    {
        var branchId = GetUserBranchId();

        var products = await _context.Products
            .Include(p => p.Category)
            .Where(p => p.BranchId == branchId && !p.IsDeleted)
            .ToListAsync();

        var grouped = products
            .GroupBy(p => new { Id = p.CategoryId, Name = p.Category != null ? p.Category.Name : "غير مصنف" })
            .Select(g => new StockByCategoryItemDto
            {
                CategoryId = g.Key.Id,
                CategoryName = g.Key.Name,
                ProductsCount = g.Count(),
                TotalQuantity = g.Sum(p => p.CurrentQuantity),
                TotalCostValue = g.Sum(p => p.CurrentQuantity * (p.PurchasePrice ?? 0)),
                TotalSellingValue = g.Sum(p => p.CurrentQuantity * (p.UnitPrice ?? 0))
            })
            .OrderByDescending(x => x.TotalSellingValue)
            .ToList();

        var report = new StockByCategoryReportDto
        {
            TotalProducts = products.Count,
            TotalQuantity = grouped.Sum(x => x.TotalQuantity),
            TotalCostValue = grouped.Sum(x => x.TotalCostValue),
            TotalSellingValue = grouped.Sum(x => x.TotalSellingValue),
            Items = grouped
        };

        return Ok(new SingleObjectResponseModel<StockByCategoryReportDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تقرير المخزون حسب التصنيف بنجاح",
            SingleObject = report
        });
    }
}
