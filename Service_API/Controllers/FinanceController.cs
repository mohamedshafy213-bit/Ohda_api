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
    private static readonly System.Threading.SemaphoreSlim _accountLock = new(1, 1);

    public FinanceController(RepositoryContext context)
    {
        _context = context;
    }

    // ==========================================
    // 1. Accounts Management
    // ==========================================

    private async Task EnsureDefaultAccountsAsync(int? branchId = null)
    {
        var bId = branchId ?? GetCurrentBranchId();
        await _accountLock.WaitAsync();
        try
        {
            var hasCash = await _context.FinancialAccounts.IgnoreQueryFilters().AnyAsync(a => a.BranchId == bId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);
            if (!hasCash)
            {
                await _context.FinancialAccounts.AddAsync(new FinancialAccount
                {
                    Name = "درج الكاش والخزينة الرئيسية",
                    AccountType = FinancialAccountType.CashBox,
                    CurrentBalance = 0,
                    IsActive = true,
                    BranchId = bId,
                    InsertDate = DateTime.UtcNow
                });
            }

            var hasBank = await _context.FinancialAccounts.IgnoreQueryFilters().AnyAsync(a => a.BranchId == bId && a.AccountType == FinancialAccountType.BankAccount && !a.IsDeleted);
            if (!hasBank)
            {
                await _context.FinancialAccounts.AddAsync(new FinancialAccount
                {
                    Name = "الحساب البنكي الرئيسي",
                    AccountType = FinancialAccountType.BankAccount,
                    CurrentBalance = 0,
                    IsActive = true,
                    BranchId = bId,
                    InsertDate = DateTime.UtcNow
                });
            }

            var hasInsta = await _context.FinancialAccounts.IgnoreQueryFilters().AnyAsync(a => a.BranchId == bId && a.AccountType == FinancialAccountType.InstaPay && !a.IsDeleted);
            if (!hasInsta)
            {
                await _context.FinancialAccounts.AddAsync(new FinancialAccount
                {
                    Name = "محفظة إنستاباي (InstaPay)",
                    AccountType = FinancialAccountType.InstaPay,
                    CurrentBalance = 0,
                    IsActive = true,
                    BranchId = bId,
                    InsertDate = DateTime.UtcNow
                });
            }

            await _context.SaveChangesAsync();
        }
        finally
        {
            _accountLock.Release();
        }
    }

    [HttpGet("accounts")]
    public async Task<IActionResult> GetAccounts()
    {
        var branchId = GetCurrentBranchId();
        await EnsureDefaultAccountsAsync(branchId);

        var accounts = await _context.FinancialAccounts
            .Where(a => a.BranchId == branchId && !a.IsDeleted)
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

        var branchId = GetCurrentBranchId();
        var account = new FinancialAccount
        {
            Name = dto.Name.Trim(),
            AccountType = dto.AccountType,
            AccountNumber = dto.AccountNumber?.Trim(),
            CurrentBalance = dto.InitialBalance,
            IsActive = true,
            Notes = dto.Notes,
            BranchId = branchId,
            InsertDate = DateTime.UtcNow
        };

        await _context.FinancialAccounts.AddAsync(account);
        await _context.SaveChangesAsync();

        if (dto.InitialBalance > 0)
        {
            var initialTx = new FinancialTransaction
            {
                BranchId = branchId,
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

    [HttpPut("accounts/{id}")]
    public async Task<IActionResult> UpdateAccount(int id, [FromBody] FinancialAccountUpdateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم الحساب مطلوب." });

        var branchId = GetCurrentBranchId();
        var account = await _context.FinancialAccounts
            .FirstOrDefaultAsync(a => a.Id == id && a.BranchId == branchId && !a.IsDeleted);

        if (account == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحساب المالي غير موجود." });

        account.Name = dto.Name.Trim();
        account.AccountType = dto.AccountType;
        account.AccountNumber = dto.AccountNumber?.Trim();
        account.IsActive = dto.IsActive;
        account.Notes = dto.Notes;
        account.LastUpdate = DateTime.UtcNow;
        account.UpdateUserCode = User.Identity?.Name ?? "Admin";

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<FinancialAccountDto>
        {
            IsDone = true,
            ReturnMessage = "تم تحديث الحساب المالي بنجاح",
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

    [HttpDelete("accounts/{id}")]
    public async Task<IActionResult> DeleteAccount(int id)
    {
        var branchId = GetCurrentBranchId();
        var account = await _context.FinancialAccounts
            .FirstOrDefaultAsync(a => a.Id == id && a.BranchId == branchId && !a.IsDeleted);

        if (account == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحساب المالي غير موجود." });

        // Check if there is an active/open cash drawer session
        var hasOpenSession = await _context.DailyClosings
            .AnyAsync(c => c.AccountId == id && c.Status == CashDrawerStatus.Open && !c.IsDeleted);

        if (hasOpenSession)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن حذف الحساب لأن درج النقدية التابع له مفتوح حالياً. يرجى تقفيل الوردية أولاً."
            });
        }

        // Soft delete
        account.IsDeleted = true;
        account.DeleteDate = DateTime.UtcNow;
        account.DeleteUserCode = User.Identity?.Name ?? "Admin";

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف الحساب المالي بنجاح"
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

        // Calculate cash inflows today (Jobs + POS)
        var cashInFromJobs = await _context.JobCardPayments
            .Where(p => !p.IsDeleted && p.PaymentMethod == PaymentMethod.Cash && p.PaymentDate >= startOfDay && p.PaymentDate <= endOfDay)
            .SumAsync(p => p.Amount);

        var cashInFromPos = await _context.PosInvoices
            .Where(i => !i.IsDeleted && i.PaymentMethod == PaymentMethod.Cash && i.InsertDate >= startOfDay && i.InsertDate <= endOfDay)
            .SumAsync(i => (decimal?)i.PaidAmount) ?? 0m;

        var totalCashIn = cashInFromJobs + cashInFromPos;

        // Calculate cash outflows today (expenses paid in Cash)
        var cashOutFromExpenses = await _context.Expenses
            .Where(e => !e.IsDeleted && e.PaymentMethod == PaymentMethod.Cash && e.ExpenseDate >= startOfDay && e.ExpenseDate <= endOfDay)
            .SumAsync(e => e.Amount);

        // Net expected movement
        var openingBalance = account.CurrentBalance - totalCashIn + cashOutFromExpenses;
        var expectedCash = account.CurrentBalance;

        var calc = new DailyClosingCalculationDto
        {
            ClosingDate = targetDate,
            AccountId = account.Id,
            AccountName = account.Name,
            OpeningBalance = openingBalance,
            TotalCashIn = totalCashIn,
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
                Status = c.Status,
                OpenedAt = c.OpenedAt,
                OpenedByUserName = c.OpenedByUserName,
                OpeningBalance = c.OpeningBalance,
                TotalCashIn = c.TotalCashIn,
                TotalCashOut = c.TotalCashOut,
                ExpectedCash = c.ExpectedCash,
                ActualCash = c.ActualCash,
                Difference = c.Difference,
                ClosedAt = c.ClosedAt,
                Notes = c.Notes,
                ClosingNotes = c.ClosingNotes,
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

    // ==========================================
    // 5. Cash Drawer & Shift Management
    // ==========================================

    [HttpGet("cash-drawer/current")]
    public async Task<IActionResult> GetCurrentCashDrawer()
    {
        await EnsureDefaultAccountsAsync();
        var branchId = GetCurrentBranchId();

        var session = await _context.DailyClosings
            .Include(c => c.Account)
            .Where(c => c.BranchId == branchId && c.Status == CashDrawerStatus.Open && !c.IsDeleted)
            .OrderByDescending(c => c.OpenedAt)
            .FirstOrDefaultAsync();

        var defaultAccount = await _context.FinancialAccounts
            .Where(a => !a.IsDeleted && a.AccountType == FinancialAccountType.CashBox)
            .FirstOrDefaultAsync();

        if (session == null)
        {
            return Ok(new SingleObjectResponseModel<object>
            {
                ErrorCode = Contracts.enums.ErrorCatalog.noError,
                IsDone = true,
                ReturnMessage = "لا يوجد درج نقدية مفتوح حالياً",
                SingleObject = new
                {
                    HasActiveSession = false,
                    DefaultAccountId = defaultAccount?.Id ?? 1,
                    DefaultAccountName = defaultAccount?.Name ?? "درج الكاش والخزينة الرئيسية",
                    CurrentAccountBalance = defaultAccount?.CurrentBalance ?? 0
                }
            });
        }

        var openedAt = session.OpenedAt;

        var cashFromJobs = await _context.JobCardPayments
            .Where(p => !p.IsDeleted && p.PaymentMethod == PaymentMethod.Cash && p.InsertDate >= openedAt)
            .SumAsync(p => (decimal?)p.Amount) ?? 0m;

        var cashFromClients = await _context.ClientPayments
            .Where(p => !p.IsDeleted && p.PaymentMethod == PaymentMethod.Cash && p.InsertDate >= openedAt)
            .SumAsync(p => (decimal?)p.Amount) ?? 0m;

        var cashFromPos = await _context.PosInvoices
            .Where(i => !i.IsDeleted && i.PaymentMethod == PaymentMethod.Cash && i.InsertDate >= openedAt)
            .SumAsync(i => (decimal?)i.PaidAmount) ?? 0m;

        var totalCashIn = cashFromJobs + cashFromClients + cashFromPos;

        var cashExpenses = await _context.Expenses
            .Where(e => !e.IsDeleted && e.PaymentMethod == PaymentMethod.Cash && e.InsertDate >= openedAt)
            .SumAsync(e => (decimal?)e.Amount) ?? 0m;

        var cashRefunds = await _context.ProductReturns
            .Where(r => !r.IsDeleted && r.ReturnType == ProductReturnType.ClientReturn && r.RefundMethod == RefundMethod.CashRefund && r.InsertDate >= openedAt)
            .SumAsync(r => (decimal?)r.TotalAmount) ?? 0m;

        var totalCashOut = cashExpenses + cashRefunds;
        var expectedCash = session.OpeningBalance + totalCashIn - totalCashOut;

        var dto = new CashDrawerSessionDto
        {
            Id = session.Id,
            AccountId = session.AccountId,
            AccountName = session.Account?.Name ?? defaultAccount?.Name ?? "درج الكاش",
            Status = session.Status,
            OpenedAt = session.OpenedAt,
            OpenedByUserName = session.OpenedByUserName ?? "المستخدم",
            OpeningBalance = session.OpeningBalance,
            TotalCashIn = totalCashIn,
            TotalCashOut = totalCashOut,
            ExpectedCash = expectedCash,
            ActualCash = session.ActualCash,
            Difference = session.Difference,
            ClosedAt = session.ClosedAt,
            ClosedByUserName = session.ClosedByUserName,
            Notes = session.Notes,
            ClosingNotes = session.ClosingNotes
        };

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = Contracts.enums.ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "درج النقدية مفتوح ويوم العمل جاري",
            SingleObject = new
            {
                HasActiveSession = true,
                Session = dto
            }
        });
    }

    [HttpPost("cash-drawer/open")]
    public async Task<IActionResult> OpenCashDrawer([FromBody] OpenCashDrawerDto dto)
    {
        await EnsureDefaultAccountsAsync();
        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        var existingSession = await _context.DailyClosings
            .FirstOrDefaultAsync(c => c.BranchId == branchId && c.Status == CashDrawerStatus.Open && !c.IsDeleted);

        if (existingSession != null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "يوجد درج نقدية مفتوح بالفعل لهذا اليوم. يرجى تقفيله أولاً لبدء يوم عمل جديد."
            });
        }

        var account = dto.AccountId.HasValue
            ? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.AccountId.Value && !a.IsDeleted)
            : await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);

        if (account == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "خزينة درج النقدية غير موجودة."
            });
        }

        var session = new DailyClosing
        {
            BranchId = branchId,
            AccountId = account.Id,
            Status = CashDrawerStatus.Open,
            OpenedAt = DateTime.UtcNow,
            ClosingDate = DateTime.UtcNow.Date,
            OpenedByUserId = userId,
            OpenedByUserName = userName,
            OpeningBalance = dto.OpeningBalance,
            TotalCashIn = 0,
            TotalCashOut = 0,
            ExpectedCash = dto.OpeningBalance,
            ActualCash = 0,
            Difference = 0,
            Notes = dto.Notes,
            IsSettled = false,
            InsertDate = DateTime.UtcNow
        };

        await _context.DailyClosings.AddAsync(session);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = Contracts.enums.ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = $"تم فتح درج النقدية وبدء يوم العمل بنجاح برصيد افتتاحي: {dto.OpeningBalance:N2} ج.م",
            SingleObject = new
            {
                SessionId = session.Id,
                session.AccountId,
                AccountName = account.Name,
                session.OpeningBalance,
                session.OpenedAt,
                session.OpenedByUserName
            }
        });
    }

    [HttpPost("cash-drawer/close")]
    public async Task<IActionResult> CloseCashDrawer([FromBody] CloseCashDrawerDto dto)
    {
        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        DailyClosing? session = null;
        if (dto.SessionId.HasValue && dto.SessionId.Value > 0)
        {
            session = await _context.DailyClosings
                .Include(c => c.Account)
                .FirstOrDefaultAsync(c => c.Id == dto.SessionId.Value && !c.IsDeleted);
        }
        else
        {
            session = await _context.DailyClosings
                .Include(c => c.Account)
                .Where(c => c.BranchId == branchId && c.Status == CashDrawerStatus.Open && !c.IsDeleted)
                .OrderByDescending(c => c.OpenedAt)
                .FirstOrDefaultAsync();
        }

        if (session == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يوجد درج نقدية مفتوح حالياً للتقفيل."
            });
        }

        var openedAt = session.OpenedAt;

        var cashFromJobs = await _context.JobCardPayments
            .Where(p => !p.IsDeleted && p.PaymentMethod == PaymentMethod.Cash && p.InsertDate >= openedAt)
            .SumAsync(p => (decimal?)p.Amount) ?? 0m;

        var cashFromClients = await _context.ClientPayments
            .Where(p => !p.IsDeleted && p.PaymentMethod == PaymentMethod.Cash && p.InsertDate >= openedAt)
            .SumAsync(p => (decimal?)p.Amount) ?? 0m;

        var cashFromPos = await _context.PosInvoices
            .Where(i => !i.IsDeleted && i.PaymentMethod == PaymentMethod.Cash && i.InsertDate >= openedAt)
            .SumAsync(i => (decimal?)i.PaidAmount) ?? 0m;

        var totalCashIn = cashFromJobs + cashFromClients + cashFromPos;

        var cashExpenses = await _context.Expenses
            .Where(e => !e.IsDeleted && e.PaymentMethod == PaymentMethod.Cash && e.InsertDate >= openedAt)
            .SumAsync(e => (decimal?)e.Amount) ?? 0m;

        var cashRefunds = await _context.ProductReturns
            .Where(r => !r.IsDeleted && r.ReturnType == ProductReturnType.ClientReturn && r.RefundMethod == RefundMethod.CashRefund && r.InsertDate >= openedAt)
            .SumAsync(r => (decimal?)r.TotalAmount) ?? 0m;

        var totalCashOut = cashExpenses + cashRefunds;

        var expectedCash = session.OpeningBalance + totalCashIn - totalCashOut;
        var diff = dto.ActualCash - expectedCash;

        session.Status = CashDrawerStatus.Closed;
        session.TotalCashIn = totalCashIn;
        session.TotalCashOut = totalCashOut;
        session.ExpectedCash = expectedCash;
        session.ActualCash = dto.ActualCash;
        session.Difference = diff;
        session.ClosedAt = DateTime.UtcNow;
        session.ClosedByUserId = userId;
        session.ClosedByUserName = userName;
        session.ClosingNotes = dto.Notes;
        session.IsSettled = true;
        session.LastUpdate = DateTime.UtcNow;

        var account = session.Account ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == session.AccountId);
        if (account != null && diff != 0)
        {
            var adjTx = new FinancialTransaction
            {
                BranchId = branchId,
                AccountId = account.Id,
                TransactionType = FinancialTransactionType.Adjustment,
                Amount = Math.Abs(diff),
                BalanceBefore = account.CurrentBalance,
                BalanceAfter = dto.ActualCash,
                TransactionDate = DateTime.UtcNow,
                Reference = $"تسوية درج النقدية - {(diff > 0 ? "فائض / زيادة" : "عجز نقدي")}",
                Notes = dto.Notes ?? $"تسوية تقفيل وردية يوم {session.OpenedAt:yyyy-MM-dd}",
                UserName = userName,
                InsertDate = DateTime.UtcNow
            };
            account.CurrentBalance = dto.ActualCash;
            account.LastUpdate = DateTime.UtcNow;
            await _context.FinancialTransactions.AddAsync(adjTx);
        }

        await _context.SaveChangesAsync();

        var message = diff == 0
            ? "تم تقفيل درج النقدية وإنهاء يوم العمل بنجاح! النقدية الفعلية مطابقة تماماً."
            : $"تم تقفيل درج النقدية وإنهاء يوم العمل بنجاح. يوجد فرق {(diff > 0 ? "فائض" : "عجز")} بمقدار {Math.Abs(diff):N2} ج.م وتمت تسويته.";

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = Contracts.enums.ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = message,
            SingleObject = new
            {
                session.Id,
                session.OpeningBalance,
                TotalCashIn = totalCashIn,
                TotalCashOut = totalCashOut,
                ExpectedCash = expectedCash,
                ActualCash = dto.ActualCash,
                Difference = diff,
                session.ClosedAt,
                session.ClosedByUserName
            }
        });
    }

    [HttpGet("cash-drawer/history")]
    public async Task<IActionResult> GetCashDrawerHistory()
    {
        var branchId = GetCurrentBranchId();

        var list = await _context.DailyClosings
            .Include(c => c.Account)
            .Where(c => c.BranchId == branchId && !c.IsDeleted)
            .OrderByDescending(c => c.OpenedAt)
            .Take(50)
            .Select(c => new CashDrawerSessionDto
            {
                Id = c.Id,
                AccountId = c.AccountId,
                AccountName = c.Account != null ? c.Account.Name : "درج الكاش",
                Status = c.Status,
                OpenedAt = c.OpenedAt,
                OpenedByUserName = c.OpenedByUserName,
                OpeningBalance = c.OpeningBalance,
                TotalCashIn = c.TotalCashIn,
                TotalCashOut = c.TotalCashOut,
                ExpectedCash = c.ExpectedCash,
                ActualCash = c.ActualCash,
                Difference = c.Difference,
                ClosedAt = c.ClosedAt,
                ClosedByUserName = c.ClosedByUserName,
                Notes = c.Notes,
                ClosingNotes = c.ClosingNotes
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<CashDrawerSessionDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب سجل ورديات درج النقدية بنجاح",
            Objects = list
        });
    }

    private int GetCurrentBranchId()
    {
        if (HttpContext.Request.Query.TryGetValue("branchId", out var qVal) && int.TryParse(qVal, out var qId) && qId > 0)
            return qId;

        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;

        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }
}
