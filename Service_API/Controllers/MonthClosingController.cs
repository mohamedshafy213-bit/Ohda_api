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

    [HttpGet("preview")]
    public async Task<IActionResult> GetMonthClosingPreview([FromQuery] int? month = null, [FromQuery] int? year = null)
    {
        var now = DateTime.UtcNow;
        var m = month ?? now.Month;
        var y = year ?? now.Year;

        // Check lock status
        var existingClosing = await _context.MonthClosings
            .FirstOrDefaultAsync(c => c.Month == m && c.Year == y && !c.IsDeleted);

        // 1. Invoices & Sales Query
        var jobsQuery = _context.JobCards
            .Include(j => j.Products)
            .Where(j => !j.IsDeleted && j.Status != JobCardStatus.Cancelled &&
                        j.InsertDate.HasValue && j.InsertDate.Value.Month == m && j.InsertDate.Value.Year == y);

        var jobs = await jobsQuery.ToListAsync();

        decimal totalInvoiced = jobs.Sum(j => j.TotalAmount);
        decimal totalCollected = jobs.Sum(j => j.PaidAmount);
        decimal totalUnpaid = jobs.Sum(j => j.RemainingBalance);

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
            .Where(e => !e.IsDeleted && e.ExpenseDate.Month == m && e.ExpenseDate.Year == y);

        var expenses = await expensesQuery.ToListAsync();
        decimal totalExpenses = expenses.Sum(e => e.Amount);

        var expensesBreakdown = expenses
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
                    ExpenseType.SupplierPurchase => "مشتريات بضاعة وقطع غيار",
                    ExpenseType.Salaries => "رواتب وأجور العمال",
                    ExpenseType.Maintenance => "صيانة معدات الورشة",
                    _ => "مصروفات ونثريات أخرى"
                },
                TotalAmount = g.Sum(x => x.Amount),
                Percentage = totalExpenses > 0 ? Math.Round((g.Sum(x => x.Amount) / totalExpenses) * 100, 1) : 0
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

        // 4.b Damage Losses for the month
        var monthDamages = await _context.DamageDocuments
            .Where(d => !d.IsDeleted && d.Status == DamageDocumentStatus.Posted && d.DamageDate.Month == m && d.DamageDate.Year == y)
            .ToListAsync();
        decimal totalDamageLoss = monthDamages.Sum(d => d.TotalCostValue);
        decimal expiryLoss = monthDamages.Where(d => d.Reason == DamageReason.Expired).Sum(d => d.TotalCostValue);

        // 5. Payroll Summary
        var payrollTotal = await _context.Payrolls
            .Where(p => !p.IsDeleted && p.Month == m && p.Year == y)
            .SumAsync(p => p.NetSalary);

        // 6. Purchases & Returns
        var purchases = await _context.Purchases
            .Where(p => !p.IsDeleted && p.PurchaseDate.Month == m && p.PurchaseDate.Year == y)
            .ToListAsync();
        decimal totalPurchases = purchases.Sum(p => p.TotalAmount);

        var returns = await _context.ProductReturns
            .Include(r => r.Supplier)
            .Include(r => r.Client)
            .Include(r => r.OriginalJobCard)
            .Include(r => r.OriginalPurchase)
            .Where(r => !r.IsDeleted && r.ReturnDate.Month == m && r.ReturnDate.Year == y)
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
            .Where(t => !t.IsDeleted && t.TransactionDate.Month == m && t.TransactionDate.Year == y)
            .ToListAsync();
        decimal totalCashIn = transactions.Where(t => t.TransactionType == FinancialTransactionType.Income).Sum(t => t.Amount);
        decimal totalCashOut = transactions.Where(t => t.TransactionType == FinancialTransactionType.Expense).Sum(t => t.Amount);

        // Profit Calculations (includes COGS, Expenses, Salaries, Damage Loss)
        decimal netProfit = totalCollected - (estimatedPartsCost + totalExpenses + totalDamageLoss);
        decimal estimatedGrossProfit = totalInvoiced - estimatedPartsCost - totalDamageLoss;

        var result = new MonthClosingSummaryDto
        {
            Month = m,
            Year = y,
            IsLocked = existingClosing?.IsLocked ?? false,
            ClosedAt = existingClosing?.ClosedAt,
            ClosedByUserName = existingClosing?.ClosedByUserName,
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
            TotalDamageLoss = totalDamageLoss,
            ExpiryLoss = expiryLoss,
            NetProfit = netProfit,
            EstimatedPartsCost = estimatedPartsCost,
            EstimatedGrossProfit = estimatedGrossProfit,
            StockValue = stockValue,
            PayrollTotal = payrollTotal,
            UnpaidJobs = unpaidJobs,
            ExpensesBreakdown = expensesBreakdown,
            ReturnsBreakdown = returnsBreakdown,
            AccountsReconciliation = accounts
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
        var existing = await _context.MonthClosings
            .FirstOrDefaultAsync(c => c.Month == dto.Month && c.Year == dto.Year && !c.IsDeleted);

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
            .Where(j => !j.IsDeleted && j.Status != JobCardStatus.Cancelled &&
                        j.InsertDate.HasValue && j.InsertDate.Value.Month == dto.Month && j.InsertDate.Value.Year == dto.Year)
            .ToListAsync();

        var expenses = await _context.Expenses
            .Where(e => !e.IsDeleted && e.ExpenseDate.Month == dto.Month && e.ExpenseDate.Year == dto.Year)
            .ToListAsync();

        var cairoToday = DateTime.UtcNow.AddHours(2).Date;
        var stockValue = await _context.ProductBatches
            .Where(b => !b.IsDeleted && b.QuantityRemaining > 0 && (!b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > cairoToday))
            .SumAsync(b => b.QuantityRemaining * b.CostPerBaseUnit);

        decimal estimatedPartsCost = jobs.SelectMany(j => j.Products).Sum(p => p.Quantity * p.CostPrice);
        decimal totalDamageLoss = await _context.DamageDocuments
            .Where(d => !d.IsDeleted && d.Status == DamageDocumentStatus.Posted && d.DamageDate.Month == dto.Month && d.DamageDate.Year == dto.Year)
            .SumAsync(d => d.TotalCostValue);

        decimal totalInvoiced = jobs.Sum(j => j.TotalAmount);
        decimal totalCollected = jobs.Sum(j => j.PaidAmount);
        decimal totalUnpaid = jobs.Sum(j => j.RemainingBalance);
        decimal totalExpenses = expenses.Sum(e => e.Amount);
        decimal netProfit = totalCollected - (estimatedPartsCost + totalExpenses + totalDamageLoss);
        int unpaidJobsCount = jobs.Count(j => j.RemainingBalance > 0);

        // 6. Purchases & Returns
        var purchases = await _context.Purchases
            .Where(p => !p.IsDeleted && p.PurchaseDate.Month == dto.Month && p.PurchaseDate.Year == dto.Year)
            .ToListAsync();
        decimal totalPurchases = purchases.Sum(p => p.TotalAmount);

        var returns = await _context.ProductReturns
            .Where(r => !r.IsDeleted && r.ReturnDate.Month == dto.Month && r.ReturnDate.Year == dto.Year)
            .ToListAsync();
        decimal totalSupplierReturns = returns.Where(r => r.ReturnType == ProductReturnType.SupplierReturn).Sum(r => r.TotalAmount);
        decimal totalClientReturns = returns.Where(r => r.ReturnType == ProductReturnType.ClientReturn).Sum(r => r.TotalAmount);

        decimal totalClientReceivables = await _context.Clients
            .Where(c => !c.IsDeleted && c.CurrentBalance > 0)
            .SumAsync(c => c.CurrentBalance);

        decimal totalSupplierPayables = await _context.Suppliers
            .Where(s => !s.IsDeleted && s.CurrentBalance > 0)
            .SumAsync(s => s.CurrentBalance);

        var transactions = await _context.FinancialTransactions
            .Where(t => !t.IsDeleted && t.TransactionDate.Month == dto.Month && t.TransactionDate.Year == dto.Year)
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
                BranchId = 1,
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
        var existing = await _context.MonthClosings
            .FirstOrDefaultAsync(c => c.Month == dto.Month && c.Year == dto.Year && !c.IsDeleted);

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
        var history = await _context.MonthClosings
            .Where(c => !c.IsDeleted)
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
