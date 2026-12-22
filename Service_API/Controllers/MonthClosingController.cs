using Contracts.DTOs.Closing;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Contracts.Interfaces.Services;
using Service_API.Services;
using Service_API.Filters;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class MonthClosingController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IBranchClock _clock;
    private readonly IBranchOperationsService _operations;
    private readonly IAuditTrailService _auditTrail;

    public MonthClosingController(
        RepositoryContext context,
        IBranchClock? clock = null,
        IBranchOperationsService? operations = null,
        IAuditTrailService? auditTrail = null)
    {
        _context = context;
        _clock = clock ?? new BranchClock(context);
        _operations = operations ?? new BranchOperationsService(context, _clock, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        _auditTrail = auditTrail ?? new AuditTrailService(context, _clock);
    }

    private int GetBranchId()
    {
        try
        {
            if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
                return _context.CurrentBranchId.Value;
            var claim = User?.FindFirst("branch_id")?.Value ?? User?.FindFirst("BranchId")?.Value ?? User?.FindFirst("branchId")?.Value;
            if (int.TryParse(claim, out var bId) && bId > 0)
                return bId;
            if (HttpContext?.Request?.Headers?.TryGetValue("X-Branch-Id", out var hVal) == true && int.TryParse(hVal, out var hId) && hId > 0)
                return hId;
            return 1;
        }
        catch
        {
            return _context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0 ? _context.CurrentBranchId.Value : 1;
        }
    }

    [HttpGet("preview")]
    public async Task<IActionResult> GetMonthClosingPreview([FromQuery] int? month = null, [FromQuery] int? year = null, [FromQuery] DateTime? fromDate = null, [FromQuery] DateTime? toDate = null)
    {
        int branchId = GetBranchId();
        var nowCairo = await _clock.GetLocalNowAsync(branchId);
        var m = month ?? nowCairo.Month;
        var y = year ?? nowCairo.Year;

        DateTime startDate;
        DateTime endDate;
        DateTime periodStartDay;
        DateTime periodEndDay;
        if (fromDate.HasValue && toDate.HasValue)
        {
            periodStartDay = fromDate.Value.Date;
            periodEndDay = toDate.Value.Date;
            startDate = await _clock.ToUtcAsync(branchId, DateTime.SpecifyKind(periodStartDay, DateTimeKind.Unspecified));
            endDate = (await _clock.ToUtcAsync(branchId, DateTime.SpecifyKind(periodEndDay.AddDays(1), DateTimeKind.Unspecified))).AddTicks(-1);
            m = fromDate.Value.Month;
            y = fromDate.Value.Year;
        }
        else
        {
            int daysInM = DateTime.DaysInMonth(y, m);
            periodStartDay = new DateTime(y, m, 1, 0, 0, 0, DateTimeKind.Unspecified);
            periodEndDay = new DateTime(y, m, daysInM, 0, 0, 0, DateTimeKind.Utc);
            periodEndDay = DateTime.SpecifyKind(periodEndDay, DateTimeKind.Unspecified);
            startDate = await _clock.ToUtcAsync(branchId, periodStartDay);
            endDate = (await _clock.ToUtcAsync(branchId, periodStartDay.AddMonths(1))).AddTicks(-1);
        }

        // Check lock status
        var existingClosing = await _context.MonthClosings
            .FirstOrDefaultAsync(c => c.BranchId == branchId && c.Month == m && c.Year == y && !c.IsDeleted);

        // 0. Calendar & Operational Days Tracking
        int totalDaysInPeriod = (periodEndDay.Date - periodStartDay.Date).Days + 1;
        int workingDaysCount = 0;
        int vacationDaysCount = 0;
        var configuredWorkingDays = await _context.WorkingHoursConfigs
            .Where(w => w.BranchId == branchId && !w.IsDeleted)
            .ToDictionaryAsync(w => w.DayOfWeek, w => w.IsWorkingDay);
        for (var curr = periodStartDay.Date; curr <= periodEndDay.Date; curr = curr.AddDays(1))
        {
            var isWorkingDay = configuredWorkingDays.TryGetValue((int)curr.DayOfWeek, out var configured)
                ? configured
                : curr.DayOfWeek != DayOfWeek.Sunday;
            if (!isWorkingDay)
                vacationDaysCount++;
            else
                workingDaysCount++;
        }

        int cashDrawerOpenedDaysCount = await _context.DailyClosings
            .Where(d => d.BranchId == branchId && !d.IsDeleted && d.ClosingDate >= startDate && d.ClosingDate <= endDate)
            .Select(d => d.ClosingDate.Date)
            .Distinct()
            .CountAsync();

        // 1. Invoices & Sales Query (Exclude Historical / Imported archives!)
        var jobsQuery = _context.JobCards
            .Include(j => j.Products)
            .Include(j => j.Payments)
            .Where(j => j.BranchId == branchId && !j.IsDeleted && !j.IsHistorical && j.Status != JobCardStatus.Cancelled &&
                        ((j.BusinessDate.HasValue && j.BusinessDate.Value >= startDate && j.BusinessDate.Value <= endDate) ||
                         (!j.BusinessDate.HasValue && j.InsertDate.HasValue && j.InsertDate.Value >= startDate && j.InsertDate.Value <= endDate)));

        var jobs = await jobsQuery.ToListAsync();

        // Payments actually collected within this exact month/period (differentiates exact payment date from invoice date)
        var monthJobPayments = await _context.JobCardPayments
            .Include(p => p.JobCard)
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                        p.JobCard != null && !p.JobCard.IsDeleted && !p.JobCard.IsHistorical && p.JobCard.Status != JobCardStatus.Cancelled &&
                        p.PaymentDate >= startDate && p.PaymentDate <= endDate)
            .ToListAsync();

        var clientPayments = await _context.ClientPayments
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.PaymentDate >= startDate && p.PaymentDate <= endDate)
            .ToListAsync();
        decimal totalClientPayments = clientPayments.Sum(p => p.Amount);

        var posInvoices = await _context.PosInvoices
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                        p.InsertDate.HasValue && p.InsertDate.Value >= startDate && p.InsertDate.Value <= endDate)
            .ToListAsync();

        decimal totalJobCardsInvoiced = jobs.Sum(j => j.TotalAmount);
        decimal legacyJobsPaidWithoutRows = jobs
            .Where(j => !j.Payments.Any(p => !p.IsDeleted))
            .Sum(j => j.PaidAmount);
        decimal totalJobCardsIncome = monthJobPayments.Sum(p => p.Amount) + legacyJobsPaidWithoutRows;
        decimal totalPosSales = posInvoices.Sum(p => p.NetAmount);
        decimal posCollected = posInvoices.Sum(p => p.PaidAmount);
        decimal posUnpaid = posInvoices.Sum(p => Math.Max(0, p.NetAmount - p.PaidAmount));

        decimal totalInvoiced = totalJobCardsInvoiced + totalPosSales;
        decimal totalCollected = totalJobCardsIncome + posCollected + totalClientPayments;
        decimal totalUnpaid = jobs.Sum(j => j.RemainingBalance) + posUnpaid;

        // Flagged unpaid customers
        var unpaidJobs = jobs
            .Where(j => j.RemainingBalance > 0)
            .OrderByDescending(j => j.RemainingBalance)
            .Select(j => new UnpaidCustomerJobDto
            {
                JobId = j.Id,
                JobNumber = j.JobNumber,
                CustomerName = j.CustomerName,
                CustomerPhone = j.CustomerPhone,
                CarPlate = j.CarPlate,
                CarModel = j.CarModel,
                TotalAmount = j.TotalAmount,
                PaidAmount = j.PaidAmount,
                RemainingBalance = j.RemainingBalance,
                StatusName = j.Status switch
                {
                    JobCardStatus.Open => "قيد الصيانة",
                    JobCardStatus.Done => "جاهزة للتسليم",
                    JobCardStatus.Paid => "مسددة",
                    _ => "أخرى"
                },
                JobDate = j.BusinessDate ?? j.InsertDate ?? _clock.UtcNow,
                IsDoneButUnpaid = j.Status == JobCardStatus.Done
            })
            .ToList();

        // Estimated parts cost consumed
        decimal estimatedPartsCost = jobs
            .SelectMany(j => j.Products)
            .Sum(p => p.Quantity * p.CostPrice);

        // 2. Expenses Query
        var expensesQuery = _context.Expenses
            .Where(e => e.BranchId == branchId && !e.IsDeleted && e.ExpenseDate >= startDate && e.ExpenseDate <= endDate);

        var expenses = await expensesQuery.ToListAsync();

        // Operational expenses strictly exclude Salaries and SupplierPurchase (which are accounted for independently)
        var operatingExpensesList = expenses
            .Where(e => e.ExpenseType != ExpenseType.Salaries && e.ExpenseType != ExpenseType.SupplierPurchase)
            .ToList();
        decimal totalOperatingExpenses = operatingExpensesList.Sum(e => e.Amount);
        decimal totalExpenses = totalOperatingExpenses;

        var expensesBreakdown = operatingExpensesList
            .GroupBy(e => e.ExpenseType)
            .Select(g => new ClosingExpenseItemDto
            {
                ExpenseType = (int)g.Key,
                TypeName = g.Key switch
                {
                    ExpenseType.Water => "فواتير المياه",
                    ExpenseType.Electricity => "فواتير الكهرباء",
                    ExpenseType.Rent => "إيجار مقر الورشة",
                    ExpenseType.Internet => "الإنترنت والاتصالات",
                    ExpenseType.Maintenance => "صيانة معدات الورشة",
                    _ => "مصروفات ونثريات تشغيلية"
                },
                TotalAmount = g.Sum(x => x.Amount),
                Percentage = totalOperatingExpenses > 0 ? Math.Round((g.Sum(x => x.Amount) / totalOperatingExpenses) * 100, 1) : 0
            })
            .OrderByDescending(x => x.TotalAmount)
            .ToList();

        // 3. Financial Accounts
        var rawAccounts = await _context.FinancialAccounts
            .Where(a => a.BranchId == branchId && !a.IsDeleted)
            .ToListAsync();

        var accounts = rawAccounts.Select(a => new AccountReconciliationDto
        {
            AccountId = a.Id,
            AccountName = a.Name,
            AccountTypeName = a.AccountType switch
            {
                FinancialAccountType.CashBox => "خزينة نقدية (كاش)",
                FinancialAccountType.BankAccount => "حساب بنكي",
                FinancialAccountType.InstaPay => "محفظة إنستاباي",
                _ => "محفظة رقمية"
            },
            CurrentBalance = a.CurrentBalance
        }).ToList();

        // 4. Stock Inventory Asset Value (strictly excludes expired batches and damaged stock)
        var cairoToday = await _clock.GetLocalTodayAsync(branchId);
        var stockValue = await _context.ProductBatches
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.QuantityRemaining > 0 && (!b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > cairoToday))
            .SumAsync(b => b.QuantityRemaining * b.CostPerBaseUnit);

        // 4.b Damage Losses for the period
        var monthDamages = await _context.DamageDocuments
            .Where(d => d.BranchId == branchId && !d.IsDeleted && d.Status == DamageDocumentStatus.Posted && d.DamageDate >= startDate && d.DamageDate <= endDate)
            .ToListAsync();
        decimal totalDamageLoss = monthDamages.Sum(d => d.TotalCostValue);
        decimal expiryLoss = monthDamages.Where(d => d.Reason == DamageReason.Expired).Sum(d => d.TotalCostValue);

        // 5. Payroll & Salaries Summary
        var payrolls = await _context.Payrolls
            .Include(p => p.Employee)
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.Month == m && p.Year == y)
            .ToListAsync();

        decimal payrollTotal = payrolls.Sum(p => p.NetSalary);
        decimal totalSalariesPaid = payrolls.Sum(p => p.PaidAmount);
        decimal paidPayrollAmount = totalSalariesPaid;

        // Check if salary expenses were recorded in Expenses table
        decimal recordedSalaryExpenses = expenses.Where(e => e.ExpenseType == ExpenseType.Salaries).Sum(e => e.Amount);
        if (totalSalariesPaid == 0 && recordedSalaryExpenses > 0)
        {
            totalSalariesPaid = recordedSalaryExpenses;
        }

        // 6. Purchases & Returns
        var purchases = await _context.Purchases
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.PurchaseDate >= startDate && p.PurchaseDate <= endDate)
            .ToListAsync();
        decimal totalPurchases = purchases.Sum(p => p.TotalAmount);

        var returns = await _context.ProductReturns
            .Include(r => r.Supplier)
            .Include(r => r.Client)
            .Include(r => r.OriginalJobCard)
            .Include(r => r.OriginalPurchase)
            .Where(r => r.BranchId == branchId && !r.IsDeleted && r.ReturnDate >= startDate && r.ReturnDate <= endDate)
            .ToListAsync();

        decimal totalSupplierReturns = returns.Where(r => r.ReturnType == ProductReturnType.SupplierReturn).Sum(r => r.TotalAmount);
        decimal totalClientReturns = returns.Where(r => r.ReturnType == ProductReturnType.ClientReturn).Sum(r => r.TotalAmount);

        var returnsBreakdown = returns
            .OrderByDescending(r => r.ReturnDate)
            .Select(r => new ClosingReturnItemDto
            {
                ReturnId = r.Id,
                ReturnNumber = r.ReturnNumber,
                ReturnType = (int)r.ReturnType,
                ReturnDate = r.ReturnDate,
                PartyName = r.ReturnType == ProductReturnType.ClientReturn
                    ? (r.Client?.Name ?? "عميل")
                    : (r.Supplier?.CompanyName ?? "مورد"),
                RelatedInvoiceNumber = r.ReturnType == ProductReturnType.ClientReturn
                    ? (r.OriginalJobCard != null ? $"أمر شغل #{r.OriginalJobCard.JobNumber}" : "مرتجع مبيعات مباشر")
                    : (r.OriginalPurchase != null ? $"فاتورة شراء #{r.OriginalPurchase.InvoiceNumber}" : "مرتجع مشتريات مباشر"),
                TotalAmount = r.TotalAmount,
                RefundMethodName = r.RefundMethod == RefundMethod.CashRefund ? "استرداد نقدي (خزينة)" : "تسوية رصيد آجل",
                Reason = r.Reason
            })
            .ToList();

        // 7. Receivables (Clients) & Payables (Suppliers)
        decimal totalClientReceivables = await _context.Clients
            .Where(c => c.BranchId == branchId && !c.IsDeleted && c.CurrentBalance > 0)
            .SumAsync(c => c.CurrentBalance);

        decimal totalSupplierPayables = await _context.Suppliers
            .Where(s => s.BranchId == branchId && !s.IsDeleted && s.CurrentBalance > 0)
            .SumAsync(s => s.CurrentBalance);

        // 8. Cash In / Out
        var transactions = await _context.FinancialTransactions
            .Where(t => t.BranchId == branchId && !t.IsDeleted && t.TransactionDate >= startDate && t.TransactionDate <= endDate)
            .ToListAsync();
        decimal totalCashIn = transactions.Where(t => t.TransactionType == FinancialTransactionType.Income).Sum(t => t.Amount);
        decimal totalCashOut = transactions.Where(t => t.TransactionType == FinancialTransactionType.Expense).Sum(t => t.Amount);

        // 9. Bookings & Reservations
        var bookings = await _context.Bookings
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.BookingDate >= startDate && b.BookingDate <= endDate)
            .ToListAsync();

        int totalBookingsCount = bookings.Count;
        int completedBookingsCount = bookings.Count(b => b.Status == BookingStatus.Completed || b.Status == BookingStatus.InProgress);
        int cancelledBookingsCount = bookings.Count(b => b.Status == BookingStatus.Cancelled);
        int pendingBookingsCount = bookings.Count(b => b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed);

        // 10. Employee Attendance & Jobs Performance Breakdown & Accrued Salaries
        var employees = await _context.Employees
            .Where(e => e.BranchId == branchId && !e.IsDeleted && e.IsActive)
            .ToListAsync();

        var attendances = await _context.EmployeeAttendances
            .Where(a => a.BranchId == branchId && !a.IsDeleted && a.AttendanceDate >= startDate && a.AttendanceDate <= endDate)
            .ToListAsync();

        var monthJobIds = jobs.Select(j => j.Id).ToList();
        var jobServices = await _context.JobCardServices
            .Where(s => !s.IsDeleted && monthJobIds.Contains(s.JobCardId))
            .ToListAsync();

        var employeePerformances = new List<EmployeeMonthPerformanceDto>();
        decimal calculatedAccruedSalaries = 0;

        foreach (var emp in employees)
        {
            var empAtt = attendances.Where(a => a.EmployeeId == emp.Id).ToList();
            int daysAttended = empAtt.Count(a => a.Status == AttendanceStatus.Present || a.Status == AttendanceStatus.Late);
            int daysAbsent = empAtt.Count(a => a.Status == AttendanceStatus.Absent);

            var empServices = jobServices.Where(s => s.TechnicianId == emp.Id).ToList();
            int finishedJobs = empServices.Select(s => s.JobCardId).Distinct().Count();
            decimal totalLabor = empServices.Sum(s => s.Price);
            decimal totalComm = empServices.Sum(s => s.CommissionAmount);

            var empPayroll = payrolls.FirstOrDefault(p => p.EmployeeId == emp.Id);
            decimal empPaid = empPayroll != null && empPayroll.IsPaid ? empPayroll.NetSalary : 0;
            bool empIsPaid = empPayroll != null && empPayroll.IsPaid;

            decimal baseSalary;
            decimal dailyRate = 0;
            if (emp.SalaryType == SalaryType.Daily)
            {
                dailyRate = emp.BaseSalary;
                baseSalary = daysAttended * dailyRate;
            }
            else
            {
                baseSalary = emp.BaseSalary;
            }

            if (empPayroll != null && empPayroll.BaseSalary > 0)
            {
                baseSalary = empPayroll.BaseSalary;
            }

            decimal totalDue = empPayroll != null && empPayroll.NetSalary > 0
                ? empPayroll.NetSalary
                : (baseSalary + totalComm);

            calculatedAccruedSalaries += totalDue;

            employeePerformances.Add(new EmployeeMonthPerformanceDto
            {
                EmployeeId = emp.Id,
                EmployeeName = emp.Name,
                JobTitle = emp.JobTitle,
                SalaryType = (int)emp.SalaryType,
                DailyRate = dailyRate,
                DaysAttended = daysAttended,
                DaysAbsent = daysAbsent,
                FinishedJobsCount = finishedJobs,
                TotalLaborRevenue = totalLabor,
                TotalCommissionEarned = totalComm,
                BaseSalary = baseSalary,
                PaidSalary = empPaid,
                IsPaid = empIsPaid
            });
        }

        decimal totalSalariesDue = calculatedAccruedSalaries;
        decimal effectiveSalaries = MonthProfitCalculator.EffectiveSalaryExpense(
            paidPayrollAmount, payrollTotal, totalSalariesDue > 0 ? totalSalariesDue : recordedSalaryExpenses);

        // Profit Calculations (strictly includes COGS, Operating Expenses, Salaries, Damage Loss, Client Returns)
        decimal netProfit = totalInvoiced - (estimatedPartsCost + totalOperatingExpenses + effectiveSalaries + totalDamageLoss + totalClientReturns);
        decimal estimatedGrossProfit = totalInvoiced - estimatedPartsCost - totalDamageLoss;

        var result = new MonthClosingSummaryDto
        {
            Month = m,
            Year = y,
            StartDate = startDate,
            EndDate = endDate,
            IsLocked = existingClosing?.IsLocked ?? false,
            ClosedAt = existingClosing?.ClosedAt,
            ClosedByUserName = existingClosing?.ClosedByUserName,
            DaysInMonth = totalDaysInPeriod,
            WorkingDaysCount = workingDaysCount,
            VacationDaysCount = vacationDaysCount,
            CashDrawerOpenedDaysCount = cashDrawerOpenedDaysCount,
            TotalBookingsCount = totalBookingsCount,
            CompletedBookingsCount = completedBookingsCount,
            CancelledBookingsCount = cancelledBookingsCount,
            PendingBookingsCount = pendingBookingsCount,
            TotalInvoiced = totalInvoiced,
            TotalCollected = totalCollected,
            TotalUnpaid = totalUnpaid,
            TotalPosSales = totalPosSales,
            TotalJobCardsIncome = totalJobCardsIncome,
            TotalClientPayments = totalClientPayments,
            TotalCashIn = totalCashIn,
            TotalCashOut = totalCashOut,
            TotalPurchases = totalPurchases,
            TotalSupplierReturns = totalSupplierReturns,
            TotalClientReturns = totalClientReturns,
            TotalClientReceivables = totalClientReceivables,
            TotalSupplierPayables = totalSupplierPayables,
            TotalExpenses = totalExpenses,
            TotalOperatingExpenses = totalOperatingExpenses,
            TotalSalariesPaid = totalSalariesPaid,
            TotalSalariesDue = totalSalariesDue,
            TotalSalaries = effectiveSalaries,
            TotalDamageLoss = totalDamageLoss,
            ExpiryLoss = expiryLoss,
            NetProfit = netProfit,
            EstimatedPartsCost = estimatedPartsCost,
            EstimatedGrossProfit = estimatedGrossProfit,
            StockValue = stockValue,
            PayrollTotal = effectiveSalaries,
            UnpaidJobs = unpaidJobs,
            ExpensesBreakdown = expensesBreakdown,
            ReturnsBreakdown = returnsBreakdown,
            AccountsReconciliation = accounts,
            EmployeePerformances = employeePerformances
        };

        return Ok(new SingleObjectResponseModel<MonthClosingSummaryDto>
        {
            IsDone = true,
            ReturnMessage = "تم احتساب تقرير الإقفال الشهري بنجاح",
            SingleObject = result
        });
    }

    [HttpPost("close")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> CloseMonth([FromBody] MonthCloseActionDto dto)
    {
        int branchId = GetBranchId();
        var period = await _context.Periods.FirstOrDefaultAsync(item =>
            item.BranchId == branchId && !item.IsDeleted && item.Year == dto.Year && item.Month == dto.Month);
        if (period == null || period.Status != AccountingPeriodStatus.Open)
            return Conflict(new { code = "MONTH_NOT_OPEN", message = "هذا الشهر ليس مفتوحاً للإقفال.", redirectTo = "/ohda/open-month" });

        var existing = await _context.MonthClosings
            .FirstOrDefaultAsync(c => c.BranchId == branchId && c.Month == dto.Month && c.Year == dto.Year && !c.IsDeleted);

        if (existing != null && existing.IsLocked)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"شهر {dto.Month}/{dto.Year} مغلق ومعتمد مسبقاً."
            });
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();

        // Live stats calculation (Cairo exact month & exclude historical archives)
        var closeLocalStart = new DateTime(dto.Year, dto.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var closeLocalEnd = closeLocalStart.AddMonths(1);
        var closeStartUtc = await _clock.ToUtcAsync(branchId, closeLocalStart);
        var closeEndUtc = (await _clock.ToUtcAsync(branchId, closeLocalEnd)).AddTicks(-1);

        var jobs = await _context.JobCards
            .Include(j => j.Products)
            .Include(j => j.Payments)
            .Where(j => j.BranchId == branchId && !j.IsDeleted && !j.IsHistorical && j.Status != JobCardStatus.Cancelled &&
                        ((j.BusinessDate.HasValue && j.BusinessDate.Value >= closeStartUtc && j.BusinessDate.Value <= closeEndUtc) ||
                         (!j.BusinessDate.HasValue && j.InsertDate.HasValue && j.InsertDate.Value >= closeStartUtc && j.InsertDate.Value <= closeEndUtc)))
            .ToListAsync();

        var monthJobPayments = await _context.JobCardPayments
            .Include(p => p.JobCard)
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                        p.JobCard != null && !p.JobCard.IsDeleted && !p.JobCard.IsHistorical && p.JobCard.Status != JobCardStatus.Cancelled &&
                        p.PaymentDate >= closeStartUtc && p.PaymentDate <= closeEndUtc)
            .ToListAsync();

        var clientPayments = await _context.ClientPayments
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.PaymentDate >= closeStartUtc && p.PaymentDate <= closeEndUtc)
            .ToListAsync();

        var posInvoices = await _context.PosInvoices
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                        p.InsertDate.HasValue && p.InsertDate.Value >= closeStartUtc && p.InsertDate.Value <= closeEndUtc)
            .ToListAsync();

        var expenses = await _context.Expenses
            .Where(e => e.BranchId == branchId && !e.IsDeleted && e.ExpenseDate >= closeStartUtc && e.ExpenseDate <= closeEndUtc)
            .ToListAsync();

        var cairoToday = await _clock.GetLocalTodayAsync(branchId);
        var stockValue = await _context.ProductBatches
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.QuantityRemaining > 0 && (!b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > cairoToday))
            .SumAsync(b => b.QuantityRemaining * b.CostPerBaseUnit);

        decimal estimatedPartsCost = jobs.SelectMany(j => j.Products).Sum(p => p.Quantity * p.CostPrice);
        decimal totalDamageLoss = await _context.DamageDocuments
            .Where(d => d.BranchId == branchId && !d.IsDeleted && d.Status == DamageDocumentStatus.Posted && d.DamageDate >= closeStartUtc && d.DamageDate <= closeEndUtc)
            .SumAsync(d => d.TotalCostValue);

        decimal totalInvoiced = jobs.Sum(j => j.TotalAmount) + posInvoices.Sum(p => p.NetAmount);
        decimal legacyPaidWithoutRows = jobs.Where(j => !j.Payments.Any(p => !p.IsDeleted)).Sum(j => j.PaidAmount);
        decimal totalCollected = monthJobPayments.Sum(p => p.Amount) + legacyPaidWithoutRows + posInvoices.Sum(p => p.PaidAmount) + clientPayments.Sum(p => p.Amount);
        decimal totalUnpaid = jobs.Sum(j => j.RemainingBalance) + posInvoices.Sum(p => Math.Max(0, p.NetAmount - p.PaidAmount));
        decimal totalExpenses = expenses.Where(e => e.ExpenseType != ExpenseType.Salaries && e.ExpenseType != ExpenseType.SupplierPurchase).Sum(e => e.Amount);
        var payrolls = await _context.Payrolls
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.Month == dto.Month && p.Year == dto.Year)
            .ToListAsync();
        decimal payrollTotal = payrolls.Sum(p => p.NetSalary);
        decimal paidPayroll = payrolls.Sum(p => p.PaidAmount);
        decimal recordedSalaryExpenses = expenses.Where(e => e.ExpenseType == ExpenseType.Salaries).Sum(e => e.Amount);
        decimal effectiveSalaries = MonthProfitCalculator.EffectiveSalaryExpense(
            paidPayroll, payrollTotal, recordedSalaryExpenses);
        decimal totalClientReturnsAmt = await _context.ProductReturns
            .Where(r => r.BranchId == branchId && !r.IsDeleted && r.ReturnType == ProductReturnType.ClientReturn && r.ReturnDate >= closeStartUtc && r.ReturnDate <= closeEndUtc)
            .SumAsync(r => r.TotalAmount);
        decimal netProfit = totalInvoiced - (estimatedPartsCost + totalExpenses + effectiveSalaries + totalDamageLoss + totalClientReturnsAmt);
        int unpaidJobsCount = jobs.Count(j => j.RemainingBalance > 0);

        // 6. Purchases & Returns
        var purchases = await _context.Purchases
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.PurchaseDate.Month == dto.Month && p.PurchaseDate.Year == dto.Year)
            .ToListAsync();
        decimal totalPurchases = purchases.Sum(p => p.TotalAmount);

        var returns = await _context.ProductReturns
            .Where(r => r.BranchId == branchId && !r.IsDeleted && r.ReturnDate.Month == dto.Month && r.ReturnDate.Year == dto.Year)
            .ToListAsync();
        decimal totalSupplierReturns = returns.Where(r => r.ReturnType == ProductReturnType.SupplierReturn).Sum(r => r.TotalAmount);
        decimal totalClientReturns = returns.Where(r => r.ReturnType == ProductReturnType.ClientReturn).Sum(r => r.TotalAmount);

        decimal totalClientReceivables = await _context.Clients
            .Where(c => c.BranchId == branchId && !c.IsDeleted && c.CurrentBalance > 0)
            .SumAsync(c => c.CurrentBalance);

        decimal totalSupplierPayables = await _context.Suppliers
            .Where(s => s.BranchId == branchId && !s.IsDeleted && s.CurrentBalance > 0)
            .SumAsync(s => s.CurrentBalance);

        var transactions = await _context.FinancialTransactions
            .Where(t => t.BranchId == branchId && !t.IsDeleted && t.TransactionDate.Month == dto.Month && t.TransactionDate.Year == dto.Year)
            .ToListAsync();
        decimal totalCashIn = transactions.Where(t => t.TransactionType == FinancialTransactionType.Income).Sum(t => t.Amount);
        decimal totalCashOut = transactions.Where(t => t.TransactionType == FinancialTransactionType.Expense).Sum(t => t.Amount);

        var userName = User.Identity?.Name ?? "Admin";

        if (existing != null)
        {
            existing.IsLocked = true;
            existing.ClosedAt = _clock.UtcNow;
            existing.ClosedByUserName = userName;
            existing.TotalInvoiced = totalInvoiced;
            existing.TotalCollected = totalCollected;
            existing.TotalUnpaid = totalUnpaid;
            existing.TotalCashIn = totalCashIn;
            existing.TotalCashOut = totalCashOut;
            existing.TotalPurchases = totalPurchases;
            existing.TotalSupplierReturns = totalSupplierReturns;
            existing.TotalClientReturns = totalClientReturns;
            existing.TotalClientReceivables = totalClientReceivables;
            existing.TotalSupplierPayables = totalSupplierPayables;
            existing.TotalExpenses = totalExpenses;
            existing.NetProfit = netProfit;
            existing.StockValueAtClosing = stockValue;
            existing.UnpaidJobsCount = unpaidJobsCount;
            existing.Notes = dto.Notes;
            existing.LastUpdate = _clock.UtcNow;
        }
        else
        {
            var closing = new MonthClosing
            {
                BranchId = branchId,
                Month = dto.Month,
                Year = dto.Year,
                TotalInvoiced = totalInvoiced,
                TotalCollected = totalCollected,
                TotalUnpaid = totalUnpaid,
                TotalCashIn = totalCashIn,
                TotalCashOut = totalCashOut,
                TotalPurchases = totalPurchases,
                TotalSupplierReturns = totalSupplierReturns,
                TotalClientReturns = totalClientReturns,
                TotalClientReceivables = totalClientReceivables,
                TotalSupplierPayables = totalSupplierPayables,
                TotalExpenses = totalExpenses,
                NetProfit = netProfit,
                StockValueAtClosing = stockValue,
                UnpaidJobsCount = unpaidJobsCount,
                IsLocked = true,
                ClosedAt = _clock.UtcNow,
                ClosedByUserName = userName,
                Notes = dto.Notes,
                InsertDate = _clock.UtcNow
            };
            await _context.MonthClosings.AddAsync(closing);
        }

        period.Status = AccountingPeriodStatus.Closed;
        period.ClosedAt = _clock.UtcNow;
        period.ClosedByUserName = userName;
        period.LastUpdate = _clock.UtcNow;
        _auditTrail.Record(branchId, "Period.Closed", dto.Notes,
            new { status = AccountingPeriodStatus.Open.ToString() },
            new { status = AccountingPeriodStatus.Closed.ToString(), period.Year, period.Month },
            null,
            User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            userName,
            HttpContext.Connection.RemoteIpAddress?.ToString());
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        _operations.Invalidate(branchId);

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم إقفال واعتماد شهر {dto.Month}/{dto.Year} بنجاح. أصبحت بيانات الشهر مقفلة."
        });
    }

    [HttpPost("reopen")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> ReopenMonth([FromBody] MonthReopenActionDto dto)
    {
        int branchId = GetBranchId();
        var existing = await _context.MonthClosings
            .FirstOrDefaultAsync(c => c.BranchId == branchId && c.Month == dto.Month && c.Year == dto.Year && !c.IsDeleted);

        if (existing == null || !existing.IsLocked)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"شهر {dto.Month}/{dto.Year} غير مقفل بالفعل."
            });
        }

        var period = await _context.Periods.FirstOrDefaultAsync(item =>
            item.BranchId == branchId && !item.IsDeleted && item.Year == dto.Year && item.Month == dto.Month);
        if (period == null)
            return Conflict(new { code = "MONTH_NOT_OPEN", message = "لم يتم ترحيل سجل الفترة لهذا الشهر.", redirectTo = "/ohda/month-closing" });

        var userName = User.Identity?.Name ?? "Admin";

        existing.IsLocked = false;
        existing.ReopenedAt = _clock.UtcNow;
        existing.ReopenedByUserName = userName;
        existing.Notes = (existing.Notes ?? "") + $" [أعيد فتحه بواسطة {userName}: {dto.Reason}]";
        existing.LastUpdate = _clock.UtcNow;
        if (await _context.Periods.AnyAsync(item =>
            item.BranchId == branchId && !item.IsDeleted && item.Status == AccountingPeriodStatus.Open && item.Id != period.Id))
            return Conflict(new { code = "MONTH_NOT_OPEN", message = "يوجد شهر آخر مفتوح بالفعل.", redirectTo = "/ohda/month-closing" });
        await using var transaction = await _context.Database.BeginTransactionAsync();
        period.Status = AccountingPeriodStatus.Open;
        period.ClosedAt = null;
        period.ClosedByUserName = null;
        period.LastUpdate = _clock.UtcNow;
        _auditTrail.Record(branchId, "Period.Reopened", dto.Reason,
            new { status = AccountingPeriodStatus.Closed.ToString() },
            new { status = AccountingPeriodStatus.Open.ToString(), dto.Year, dto.Month },
            User.Identity?.Name,
            User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            User.Identity?.Name,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        _operations.Invalidate(branchId);

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم إعادة فتح شهر {dto.Month}/{dto.Year} بنجاح."
        });
    }

    [HttpGet("history")]
    public async Task<IActionResult> GetClosingHistory()
    {
        int branchId = GetBranchId();
        var history = await _context.MonthClosings
            .Where(c => c.BranchId == branchId && !c.IsDeleted)
            .OrderByDescending(c => c.Year)
            .ThenByDescending(c => c.Month)
            .Select(c => new MonthClosingHistoryDto
            {
                Id = c.Id,
                Month = c.Month,
                Year = c.Year,
                TotalInvoiced = c.TotalInvoiced,
                TotalCollected = c.TotalCollected,
                TotalUnpaid = c.TotalUnpaid,
                TotalExpenses = c.TotalExpenses,
                NetProfit = c.NetProfit,
                StockValueAtClosing = c.StockValueAtClosing,
                IsLocked = c.IsLocked,
                ClosedAt = c.ClosedAt,
                ClosedByUserName = c.ClosedByUserName
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<MonthClosingHistoryDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب سجل تقارير الإقفال الشهري بنجاح",
            Objects = history
        });
    }
}
