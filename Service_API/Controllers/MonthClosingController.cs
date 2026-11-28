using Contracts.DTOs.Closing;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class MonthClosingController : ControllerBase
{
    private readonly RepositoryContext _context;

    public MonthClosingController(RepositoryContext context)
    {
        _context = context;
    }

    private int GetBranchId()
    {
        try
        {
            if (HttpContext?.Request?.Headers?.TryGetValue("X-Branch-Id", out var hVal) == true && int.TryParse(hVal, out var hId) && hId > 0)
                return hId;
            var claim = User?.FindFirst("branch_id")?.Value ?? User?.FindFirst("BranchId")?.Value ?? User?.FindFirst("branchId")?.Value;
            if (int.TryParse(claim, out var bId) && bId > 0)
                return bId;
            if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
                return _context.CurrentBranchId.Value;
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
        var now = DateTime.UtcNow;
        var m = month ?? now.Month;
        var y = year ?? now.Year;
        int branchId = GetBranchId();

        DateTime startDate;
        DateTime endDate;
        if (fromDate.HasValue && toDate.HasValue)
        {
            startDate = DateTime.SpecifyKind(fromDate.Value.Date, DateTimeKind.Utc);
            endDate = DateTime.SpecifyKind(toDate.Value.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc);
            m = fromDate.Value.Month;
            y = fromDate.Value.Year;
        }
        else
        {
            int daysInM = DateTime.DaysInMonth(y, m);
            startDate = new DateTime(y, m, 1, 0, 0, 0, DateTimeKind.Utc);
            endDate = new DateTime(y, m, daysInM, 23, 59, 59, 999, DateTimeKind.Utc);
        }

        // Check lock status
        var existingClosing = await _context.MonthClosings
            .FirstOrDefaultAsync(c => c.BranchId == branchId && c.Month == m && c.Year == y && !c.IsDeleted);

        // 0. Calendar & Operational Days Tracking
        int totalDaysInPeriod = (endDate.Date - startDate.Date).Days + 1;
        int workingDaysCount = 0;
        int vacationDaysCount = 0;
        for (var curr = startDate.Date; curr <= endDate.Date; curr = curr.AddDays(1))
        {
            if (curr.DayOfWeek == DayOfWeek.Friday)
                vacationDaysCount++;
            else
                workingDaysCount++;
        }

        int cashDrawerOpenedDaysCount = await _context.DailyClosings
            .Where(d => d.BranchId == branchId && !d.IsDeleted && d.ClosingDate >= startDate && d.ClosingDate <= endDate)
            .Select(d => d.ClosingDate.Date)
            .Distinct()
            .CountAsync();

        // 1. Invoices & Sales Query (Job Cards + POS)
        var jobsQuery = _context.JobCards
            .Include(j => j.Products)
            .Where(j => j.BranchId == branchId && !j.IsDeleted && j.Status != JobCardStatus.Cancelled &&
                        j.InsertDate.HasValue && j.InsertDate.Value >= startDate && j.InsertDate.Value <= endDate);

        var jobs = await jobsQuery.ToListAsync();

        var posInvoices = await _context.PosInvoices
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                        p.InsertDate.HasValue && p.InsertDate.Value >= startDate && p.InsertDate.Value <= endDate)
            .ToListAsync();

        decimal totalJobCardsIncome = jobs.Sum(j => j.TotalAmount);
        decimal totalPosSales = posInvoices.Sum(p => p.NetAmount);
        decimal posCollected = posInvoices.Sum(p => p.PaidAmount);
        decimal posUnpaid = posInvoices.Sum(p => Math.Max(0, p.NetAmount - p.PaidAmount));

        decimal totalInvoiced = totalJobCardsIncome + totalPosSales;
        decimal totalCollected = jobs.Sum(j => j.PaidAmount) + posCollected;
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
                JobDate = j.InsertDate ?? DateTime.UtcNow,
                IsDoneButUnpaid = j.Status == JobCardStatus.Done
            })
            .ToList();

        // Estimated parts cost consumed
        decimal estimatedPartsCost = jobs
            .SelectMany(j => j.Products)
            .Sum(p => p.Quantity * p.CostPrice);

        // 2. Expenses Query
        var expensesQuery = _context.Expenses
            .Where(e => !e.IsDeleted && e.ExpenseDate >= startDate && e.ExpenseDate <= endDate);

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
            .Where(a => !a.IsDeleted)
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
        var cairoToday = DateTime.UtcNow.AddHours(2).Date;
        var stockValue = await _context.ProductBatches
            .Where(b => !b.IsDeleted && b.QuantityRemaining > 0 && (!b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > cairoToday))
            .SumAsync(b => b.QuantityRemaining * b.CostPerBaseUnit);

        // 4.b Damage Losses for the period
        var monthDamages = await _context.DamageDocuments
            .Where(d => !d.IsDeleted && d.Status == DamageDocumentStatus.Posted && d.DamageDate >= startDate && d.DamageDate <= endDate)
            .ToListAsync();
        decimal totalDamageLoss = monthDamages.Sum(d => d.TotalCostValue);
        decimal expiryLoss = monthDamages.Where(d => d.Reason == DamageReason.Expired).Sum(d => d.TotalCostValue);

        // 5. Payroll & Salaries Summary
        var payrolls = await _context.Payrolls
            .Include(p => p.Employee)
            .Where(p => !p.IsDeleted && p.Month == m && p.Year == y)
            .ToListAsync();

        decimal payrollTotal = payrolls.Sum(p => p.NetSalary);
        decimal totalSalariesPaid = payrolls.Where(p => p.IsPaid).Sum(p => p.NetSalary);

        // Check if salary expenses were recorded in Expenses table
        decimal recordedSalaryExpenses = expenses.Where(e => e.ExpenseType == ExpenseType.Salaries).Sum(e => e.Amount);
        if (totalSalariesPaid == 0 && recordedSalaryExpenses > 0)
        {
            totalSalariesPaid = recordedSalaryExpenses;
        }

        // 6. Purchases & Returns
        var purchases = await _context.Purchases
            .Where(p => !p.IsDeleted && p.PurchaseDate >= startDate && p.PurchaseDate <= endDate)
            .ToListAsync();
        decimal totalPurchases = purchases.Sum(p => p.TotalAmount);

        var returns = await _context.ProductReturns
            .Include(r => r.Supplier)
            .Include(r => r.Client)
            .Include(r => r.OriginalJobCard)
            .Include(r => r.OriginalPurchase)
            .Where(r => !r.IsDeleted && r.ReturnDate >= startDate && r.ReturnDate <= endDate)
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
            .Where(c => !c.IsDeleted && c.CurrentBalance > 0)
            .SumAsync(c => c.CurrentBalance);

        decimal totalSupplierPayables = await _context.Suppliers
            .Where(s => !s.IsDeleted && s.CurrentBalance > 0)
            .SumAsync(s => s.CurrentBalance);

        // 8. Cash In / Out
        var transactions = await _context.FinancialTransactions
            .Where(t => !t.IsDeleted && t.TransactionDate >= startDate && t.TransactionDate <= endDate)
            .ToListAsync();
        decimal totalCashIn = transactions.Where(t => t.TransactionType == FinancialTransactionType.Income).Sum(t => t.Amount);
        decimal totalCashOut = transactions.Where(t => t.TransactionType == FinancialTransactionType.Expense).Sum(t => t.Amount);

        var clientPayments = await _context.ClientPayments
            .Where(p => !p.IsDeleted && p.PaymentDate >= startDate && p.PaymentDate <= endDate)
            .ToListAsync();
        decimal totalClientPayments = clientPayments.Sum(p => p.Amount);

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
        decimal effectiveSalaries = totalSalariesPaid > 0
            ? totalSalariesPaid
            : (payrollTotal > 0 ? payrollTotal : totalSalariesDue);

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
    public async Task<IActionResult> CloseMonth([FromBody] MonthCloseActionDto dto)
    {
        int branchId = GetBranchId();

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

        // Live stats calculation
        var jobs = await _context.JobCards
            .Where(j => j.BranchId == branchId && !j.IsDeleted && j.Status != JobCardStatus.Cancelled &&
                        j.InsertDate.HasValue && j.InsertDate.Value.Month == dto.Month && j.InsertDate.Value.Year == dto.Year)
            .ToListAsync();

        var expenses = await _context.Expenses
            .Where(e => e.BranchId == branchId && !e.IsDeleted && e.ExpenseDate.Month == dto.Month && e.ExpenseDate.Year == dto.Year)
            .ToListAsync();

        var cairoToday = DateTime.UtcNow.AddHours(2).Date;
        var stockValue = await _context.ProductBatches
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.QuantityRemaining > 0 && (!b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > cairoToday))
            .SumAsync(b => b.QuantityRemaining * b.CostPerBaseUnit);

        decimal estimatedPartsCost = jobs.SelectMany(j => j.Products).Sum(p => p.Quantity * p.CostPrice);
        decimal totalDamageLoss = await _context.DamageDocuments
            .Where(d => d.BranchId == branchId && !d.IsDeleted && d.Status == DamageDocumentStatus.Posted && d.DamageDate.Month == dto.Month && d.DamageDate.Year == dto.Year)
            .SumAsync(d => d.TotalCostValue);

        decimal totalInvoiced = jobs.Sum(j => j.TotalAmount);
        decimal totalCollected = jobs.Sum(j => j.PaidAmount);
        decimal totalUnpaid = jobs.Sum(j => j.RemainingBalance);
        decimal totalExpenses = expenses.Where(e => e.ExpenseType != ExpenseType.Salaries && e.ExpenseType != ExpenseType.SupplierPurchase).Sum(e => e.Amount);
        decimal netProfit = totalCollected - (estimatedPartsCost + totalExpenses + totalDamageLoss);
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
            existing.ClosedAt = DateTime.UtcNow;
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
            existing.LastUpdate = DateTime.UtcNow;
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
                ClosedAt = DateTime.UtcNow,
                ClosedByUserName = userName,
                Notes = dto.Notes,
                InsertDate = DateTime.UtcNow
            };
            await _context.MonthClosings.AddAsync(closing);
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم إقفال واعتماد شهر {dto.Month}/{dto.Year} بنجاح. أصبحت بيانات الشهر مقفلة."
        });
    }

    [HttpPost("reopen")]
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

        var userName = User.Identity?.Name ?? "Admin";

        existing.IsLocked = false;
        existing.ReopenedAt = DateTime.UtcNow;
        existing.ReopenedByUserName = userName;
        existing.Notes = (existing.Notes ?? "") + $" [أعيد فتحه بواسطة {userName}: {dto.Reason}]";
        existing.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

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
