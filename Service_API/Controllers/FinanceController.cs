using Contracts.DTOs.Finance;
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
public class FinanceController : ControllerBase
{
    private readonly RepositoryContext _context;

    public FinanceController(RepositoryContext context)
    {
        _context = context;
    }

    // ==========================================
    // 1. Accounts Management
    // ==========================================

    [HttpGet("accounts")]
    public async Task<IActionResult> GetAccounts()
    {
        var accounts = await _context.FinancialAccounts
            .Where(a => !a.IsDeleted)
            .OrderBy(a => a.AccountType)
            .Select(a => new FinancialAccountDto
            {
                Id = a.Id,
                Name = a.Name,
                AccountType = a.AccountType,
                AccountNumber = a.AccountNumber,
                CurrentBalance = a.CurrentBalance,
                IsActive = a.IsActive,
                Notes = a.Notes
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<FinancialAccountDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب الحسابات والخزائن المالية بنجاح",
            Objects = accounts
        });
    }

    [HttpPost("accounts")]
    public async Task<IActionResult> CreateAccount([FromBody] FinancialAccountCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم الحساب مطلوب." });

        var account = new FinancialAccount
        {
            Name = dto.Name.Trim(),
            AccountType = dto.AccountType,
            AccountNumber = dto.AccountNumber?.Trim(),
            CurrentBalance = dto.InitialBalance,
            IsActive = true,
            Notes = dto.Notes,
            BranchId = 1,
            InsertDate = DateTime.UtcNow
        };

        await _context.FinancialAccounts.AddAsync(account);
        await _context.SaveChangesAsync();

        if (dto.InitialBalance > 0)
        {
            var initialTx = new FinancialTransaction
            {
                AccountId = account.Id,
                TransactionType = FinancialTransactionType.Income,
                Amount = dto.InitialBalance,
                BalanceBefore = 0,
                BalanceAfter = dto.InitialBalance,
                TransactionDate = DateTime.UtcNow,
                Reference = "رصيد افتتاحي للحساب",
                Notes = "افتتاح الخزينة / الحساب المالي",
                UserName = User.Identity?.Name ?? "Admin",
                InsertDate = DateTime.UtcNow
            };
            await _context.FinancialTransactions.AddAsync(initialTx);
            await _context.SaveChangesAsync();
        }

        return Ok(new SingleObjectResponseModel<FinancialAccountDto>
        {
            IsDone = true,
            ReturnMessage = "تم إنشاء الحساب المالي بنجاح",
            SingleObject = new FinancialAccountDto
            {
                Id = account.Id,
                Name = account.Name,
                AccountType = account.AccountType,
                AccountNumber = account.AccountNumber,
                CurrentBalance = account.CurrentBalance,
                IsActive = account.IsActive,
                Notes = account.Notes
            }
        });
    }

    // ==========================================
    // 2. Transactions
    // ==========================================

    [HttpGet("transactions")]
    public async Task<IActionResult> GetTransactions(
        [FromQuery] int? accountId = null,
        [FromQuery] FinancialTransactionType? type = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null)
    {
        var query = _context.FinancialTransactions
            .Include(t => t.Account)
            .Where(t => !t.IsDeleted);

        if (accountId.HasValue)
            query = query.Where(t => t.AccountId == accountId.Value);

        if (type.HasValue)
            query = query.Where(t => t.TransactionType == type.Value);

        if (fromDate.HasValue)
            query = query.Where(t => t.TransactionDate >= fromDate.Value.Date);

        if (toDate.HasValue)
            query = query.Where(t => t.TransactionDate <= toDate.Value.Date.AddDays(1).AddTicks(-1));

        var list = await query
            .OrderByDescending(t => t.TransactionDate)
            .Take(200)
            .Select(t => new FinancialTransactionDto
            {
                Id = t.Id,
                AccountId = t.AccountId,
                AccountName = t.Account!.Name,
                TransactionType = t.TransactionType,
                Amount = t.Amount,
                BalanceBefore = t.BalanceBefore,
                BalanceAfter = t.BalanceAfter,
                TransactionDate = t.TransactionDate,
                Reference = t.Reference,
                JobCardId = t.JobCardId,
                ExpenseId = t.ExpenseId,
                Notes = t.Notes,
                UserName = t.UserName
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<FinancialTransactionDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب الحركات المالية بنجاح",
            Objects = list
        });
    }

    [HttpPost("transfer")]
    public async Task<IActionResult> TransferFunds([FromBody] AccountTransferDto dto)
    {
        if (dto.FromAccountId == dto.ToAccountId)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن التحويل لنفس الحساب." });

        if (dto.Amount <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مبلغ التحويل يجب أن يكون أكبر من صفر." });

        var fromAcc = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.FromAccountId && !a.IsDeleted);
        var toAcc = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.ToAccountId && !a.IsDeleted);

        if (fromAcc == null || toAcc == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أحد الحسابات غير موجود." });

        if (fromAcc.CurrentBalance < dto.Amount)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"رصيد {fromAcc.Name} غير كافٍ لإتمام التحويل ({fromAcc.CurrentBalance:N2} ج.م)." });

        var date = dto.TransferDate ?? DateTime.UtcNow;
        var userName = User.Identity?.Name ?? "Admin";

        // From Account (Deduct)
        var fromBefore = fromAcc.CurrentBalance;
        fromAcc.CurrentBalance -= dto.Amount;
        fromAcc.LastUpdate = DateTime.UtcNow;

        var txOut = new FinancialTransaction
        {
            AccountId = fromAcc.Id,
            TransactionType = FinancialTransactionType.Transfer,
            Amount = dto.Amount,
            BalanceBefore = fromBefore,
            BalanceAfter = fromAcc.CurrentBalance,
            TransactionDate = date,
            Reference = $"تحويل إلى {toAcc.Name}",
            Notes = dto.Notes,
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };
        await _context.FinancialTransactions.AddAsync(txOut);

        // To Account (Add)
        var toBefore = toAcc.CurrentBalance;
        toAcc.CurrentBalance += dto.Amount;
        toAcc.LastUpdate = DateTime.UtcNow;

        var txIn = new FinancialTransaction
        {
            AccountId = toAcc.Id,
            TransactionType = FinancialTransactionType.Transfer,
            Amount = dto.Amount,
            BalanceBefore = toBefore,
            BalanceAfter = toAcc.CurrentBalance,
            TransactionDate = date,
            Reference = $"تحويل وارد من {fromAcc.Name}",
            Notes = dto.Notes,
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };
        await _context.FinancialTransactions.AddAsync(txIn);

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم تحويل {dto.Amount:N2} ج.م من {fromAcc.Name} إلى {toAcc.Name} بنجاح"
        });
    }

    // ==========================================
    // 3. Daily Cash Closing & Reconciliation
    // ==========================================

    [HttpGet("daily-closing/calculate")]
    public async Task<IActionResult> CalculateDailyClosing([FromQuery] int? accountId = null, [FromQuery] DateTime? date = null)
    {
        var targetDate = (date ?? DateTime.UtcNow).Date;
        var startOfDay = targetDate;
        var endOfDay = targetDate.AddDays(1).AddTicks(-1);

        // Find primary CashBox account if not specified
        var account = accountId.HasValue
            ? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == accountId.Value && !a.IsDeleted)
            : await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);

        if (account == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الخزينة النقدية غير موجودة." });

        // Calculate cash inflows today
        var cashInFromJobs = await _context.JobCardPayments
            .Where(p => !p.IsDeleted && p.PaymentMethod == PaymentMethod.Cash && p.PaymentDate >= startOfDay && p.PaymentDate <= endOfDay)
            .SumAsync(p => p.Amount);

        // Calculate cash outflows today (expenses paid in Cash)
        var cashOutFromExpenses = await _context.Expenses
            .Where(e => !e.IsDeleted && e.PaymentMethod == PaymentMethod.Cash && e.ExpenseDate >= startOfDay && e.ExpenseDate <= endOfDay)
            .SumAsync(e => e.Amount);

        // Net expected movement
        var openingBalance = account.CurrentBalance - cashInFromJobs + cashOutFromExpenses;
        var expectedCash = account.CurrentBalance;

        var calc = new DailyClosingCalculationDto
        {
            ClosingDate = targetDate,
            AccountId = account.Id,
            AccountName = account.Name,
            OpeningBalance = openingBalance,
            TotalCashIn = cashInFromJobs,
            TotalCashOut = cashOutFromExpenses,
            ExpectedCash = expectedCash
        };

        return Ok(new SingleObjectResponseModel<DailyClosingCalculationDto>
        {
            IsDone = true,
            ReturnMessage = "تم حساب إجماليات الخزينة اليومية بنجاح",
            SingleObject = calc
        });
    }

    [HttpPost("daily-closing")]
    public async Task<IActionResult> SubmitDailyClosing([FromBody] DailyClosingSubmitDto dto)
    {
        var targetDate = dto.ClosingDate.Date;
        var account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.AccountId && !a.IsDeleted);
        if (account == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الخزينة غير موجودة." });

        var expected = account.CurrentBalance;
        var diff = dto.ActualCash - expected;
        var userName = User.Identity?.Name ?? "Admin";

        var closing = new DailyClosing
        {
            ClosingDate = targetDate,
            AccountId = account.Id,
            OpeningBalance = account.CurrentBalance,
            TotalCashIn = 0,
            TotalCashOut = 0,
            ExpectedCash = expected,
            ActualCash = dto.ActualCash,
            Difference = diff,
            Notes = dto.Notes,
            ClosedByUserName = userName,
            IsSettled = true,
            InsertDate = DateTime.UtcNow
        };

        await _context.DailyClosings.AddAsync(closing);

        // If difference exists, optionally record an Adjustment transaction to keep ledger balanced
        if (diff != 0)
        {
            var adjTx = new FinancialTransaction
            {
                AccountId = account.Id,
                TransactionType = FinancialTransactionType.Adjustment,
                Amount = Math.Abs(diff),
                BalanceBefore = account.CurrentBalance,
                BalanceAfter = dto.ActualCash,
                TransactionDate = DateTime.UtcNow,
                Reference = $"تسوية تقفيل درج نقدية - {(diff > 0 ? "فائض / زيادة" : "عجز نقدي")}",
                Notes = dto.Notes ?? $"تسوية تقفيل يوم {targetDate:yyyy-MM-dd}",
                UserName = userName,
                InsertDate = DateTime.UtcNow
            };
            account.CurrentBalance = dto.ActualCash;
            account.LastUpdate = DateTime.UtcNow;
            await _context.FinancialTransactions.AddAsync(adjTx);
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = diff == 0
                ? "تم تقفيل الخزينة بنجاح، والنقدية الفعلية مطابقة تماماً للنقدية الدفترية!"
                : $"تم تسجيل تقفيل الخزينة. يوجد فرق قدره {Math.Abs(diff):N2} ج.م ({(diff > 0 ? "زيادة" : "عجز")}) وتمت تسويته."
        });
    }

    [HttpGet("daily-closing/history")]
    public async Task<IActionResult> GetClosingHistory()
    {
        var history = await _context.DailyClosings
            .Include(c => c.Account)
            .Where(c => !c.IsDeleted)
            .OrderByDescending(c => c.ClosingDate)
            .Take(60)
            .Select(c => new DailyClosingDto
            {
                Id = c.Id,
                ClosingDate = c.ClosingDate,
                AccountId = c.AccountId,
                AccountName = c.Account!.Name,
                OpeningBalance = c.OpeningBalance,
                TotalCashIn = c.TotalCashIn,
                TotalCashOut = c.TotalCashOut,
                ExpectedCash = c.ExpectedCash,
                ActualCash = c.ActualCash,
                Difference = c.Difference,
                Notes = c.Notes,
                ClosedByUserName = c.ClosedByUserName,
                IsSettled = c.IsSettled,
                InsertDate = c.InsertDate ?? DateTime.UtcNow
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<DailyClosingDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب سجل تقفيلات الخزينة بنجاح",
            Objects = history
        });
    }
}
