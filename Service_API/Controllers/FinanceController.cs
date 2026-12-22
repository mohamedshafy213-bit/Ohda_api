using Contracts.DTOs.Finance;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Contracts.Interfaces.Services;
using Service_API.Services;
using Service_API.Filters;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class FinanceController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IBranchClock _clock;
    private readonly IBranchOperationsService _operations;
    private readonly IAuditTrailService _auditTrail;
    private static readonly System.Threading.SemaphoreSlim _accountLock = new(1, 1);

    public FinanceController(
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

    // ==========================================
    // 1. Accounts Management
    // ==========================================

    private async Task EnsureDefaultAccountsAsync(int? branchId = null)
    {
        var bId = branchId ?? GetCurrentBranchId();
        await _accountLock.WaitAsync();
        try
        {
            // Only seed each default account type if it has NEVER been created for this branch
            // (so intentionally deleted accounts are not re-created automatically).
            var hasCash = await _context.FinancialAccounts.IgnoreQueryFilters().AnyAsync(a => a.BranchId == bId && a.AccountType == FinancialAccountType.CashBox);
            if (!hasCash)
            {
                await _context.FinancialAccounts.AddAsync(new FinancialAccount
                {
                    Name = "درج الكاش والخزينة الرئيسية",
                    AccountType = FinancialAccountType.CashBox,
                    CurrentBalance = 0,
                    IsActive = true,
                    BranchId = bId,
                    InsertDate = _clock.UtcNow
                });
            }

            var hasBank = await _context.FinancialAccounts.IgnoreQueryFilters().AnyAsync(a => a.BranchId == bId && a.AccountType == FinancialAccountType.BankAccount);
            if (!hasBank)
            {
                await _context.FinancialAccounts.AddAsync(new FinancialAccount
                {
                    Name = "الحساب البنكي الرئيسي",
                    AccountType = FinancialAccountType.BankAccount,
                    CurrentBalance = 0,
                    IsActive = true,
                    BranchId = bId,
                    InsertDate = _clock.UtcNow
                });
            }

            var hasInsta = await _context.FinancialAccounts.IgnoreQueryFilters().AnyAsync(a => a.BranchId == bId && a.AccountType == FinancialAccountType.InstaPay);
            if (!hasInsta)
            {
                await _context.FinancialAccounts.AddAsync(new FinancialAccount
                {
                    Name = "محفظة إنستاباي (InstaPay)",
                    AccountType = FinancialAccountType.InstaPay,
                    CurrentBalance = 0,
                    IsActive = true,
                    BranchId = bId,
                    InsertDate = _clock.UtcNow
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
                OpeningBalance = a.OpeningBalance,
                IsOpeningBalanceLocked = a.IsOpeningBalanceLocked,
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
            InsertDate = _clock.UtcNow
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
                TransactionDate = _clock.UtcNow,
                Reference = "رصيد افتتاحي للحساب",
                Notes = "افتتاح الخزينة / الحساب المالي",
                UserName = User.Identity?.Name ?? "Admin",
                InsertDate = _clock.UtcNow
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
    [PostingGate]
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
        account.LastUpdate = _clock.UtcNow;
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
        account.DeleteDate = _clock.UtcNow;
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

    [HttpPost("accounts/{id}/deposit")]
    [PostingGate]
    public async Task<IActionResult> DepositFunds(int id, [FromBody] AccountDepositDto dto)
    {
        if (dto == null || dto.Amount <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مبلغ الإيداع يجب أن يكون أكبر من صفر." });

        var branchId = GetCurrentBranchId();
        var account = await _context.FinancialAccounts
            .FirstOrDefaultAsync(a => a.Id == id && a.BranchId == branchId && !a.IsDeleted);

        if (account == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحساب المالي غير موجود." });

        var userName = User.Identity?.Name ?? "Admin";
        var before = account.CurrentBalance;
        account.CurrentBalance += dto.Amount;
        account.LastUpdate = _clock.UtcNow;
        var (postingDate, _, _, _) =
            await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId, HttpContext.RequestAborted);

        var tx = new FinancialTransaction
        {
            BranchId = branchId,
            AccountId = account.Id,
            TransactionType = FinancialTransactionType.Income,
            Amount = dto.Amount,
            BalanceBefore = before,
            BalanceAfter = account.CurrentBalance,
            TransactionDate = postingDate,
            Reference = string.IsNullOrWhiteSpace(dto.Reference) ? "إيداع وتغذية رصيد" : dto.Reference.Trim(),
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? $"إضافة رصيد إلى {account.Name}" : dto.Notes.Trim(),
            UserName = userName,
            InsertDate = _clock.UtcNow
        };
        tx.Reference = $"MANUAL_DEPOSIT | {tx.Reference}";
        await _context.FinancialTransactions.AddAsync(tx);

        // Keep open cash drawer session channel totals in sync when depositing funds
        var activeDrawer = await _context.DailyClosings
            .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
        if (activeDrawer != null)
        {
            if (account.AccountType == FinancialAccountType.CashBox)
            {
                activeDrawer.TotalCashIn += dto.Amount;
                activeDrawer.ExpectedCash += dto.Amount;
            }
            else if (account.AccountType == FinancialAccountType.BankAccount)
            {
                activeDrawer.TotalVisaIn += dto.Amount;
                activeDrawer.ExpectedVisa += dto.Amount;
            }
            else
            {
                activeDrawer.TotalInstaPayIn += dto.Amount;
                activeDrawer.ExpectedInstaPay += dto.Amount;
            }
            activeDrawer.LastUpdate = _clock.UtcNow;
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<FinancialAccountDto>
        {
            IsDone = true,
            ReturnMessage = $"تم إضافة {dto.Amount:N2} ج.م إلى {account.Name} بنجاح (الرصيد الجديد: {account.CurrentBalance:N2} ج.م)",
            SingleObject = new FinancialAccountDto
            {
                Id = account.Id,
                Name = account.Name,
                AccountType = account.AccountType,
                AccountNumber = account.AccountNumber,
                CurrentBalance = account.CurrentBalance,
                OpeningBalance = account.OpeningBalance,
                IsOpeningBalanceLocked = account.IsOpeningBalanceLocked,
                IsActive = account.IsActive,
                Notes = account.Notes
            }
        });
    }

    [HttpPost("transfer")]
    public async Task<IActionResult> TransferFunds([FromBody] AccountTransferDto dto)
    {
        if (dto.FromAccountId == dto.ToAccountId)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن التحويل لنفس الحساب." });

        if (dto.Amount <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مبلغ التحويل يجب أن يكون أكبر من صفر." });

        var branchId = GetCurrentBranchId();
        var fromAcc = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.FromAccountId && a.BranchId == branchId && !a.IsDeleted);
        var toAcc = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.ToAccountId && a.BranchId == branchId && !a.IsDeleted);

        if (fromAcc == null || toAcc == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أحد الحسابات غير موجود." });

        var requiresDrawer = fromAcc.AccountType == FinancialAccountType.CashBox
            || toAcc.AccountType == FinancialAccountType.CashBox;
        var gate = await _operations.CheckPostingGateAsync(branchId, requiresDrawer, HttpContext.RequestAborted);
        if (gate != null)
            return Conflict(new { code = gate.Code, message = gate.Message, redirectTo = gate.RedirectTo });

        if (fromAcc.CurrentBalance < dto.Amount)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"رصيد {fromAcc.Name} غير كافٍ لإتمام التحويل ({fromAcc.CurrentBalance:N2} ج.م)." });

        var (effectiveBusinessUtc, _, _, activeDrawer) =
            await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId, HttpContext.RequestAborted);
        var date = activeDrawer?.IsBackdatedWorkingDay == true
            ? effectiveBusinessUtc
            : dto.TransferDate.HasValue
            ? dto.TransferDate.Value.Kind == DateTimeKind.Utc
                ? dto.TransferDate.Value
                : await _clock.ToUtcAsync(branchId, dto.TransferDate.Value)
            : effectiveBusinessUtc;
        var userName = User.Identity?.Name ?? "Admin";

        // From Account (Deduct)
        var fromBefore = fromAcc.CurrentBalance;
        fromAcc.CurrentBalance -= dto.Amount;
        fromAcc.LastUpdate = _clock.UtcNow;

        var txOut = new FinancialTransaction
        {
            BranchId = branchId,
            AccountId = fromAcc.Id,
            TransactionType = FinancialTransactionType.Transfer,
            Amount = dto.Amount,
            BalanceBefore = fromBefore,
            BalanceAfter = fromAcc.CurrentBalance,
            TransactionDate = date,
            Reference = $"تحويل إلى {toAcc.Name}",
            Notes = dto.Notes,
            UserName = userName,
            InsertDate = _clock.UtcNow
        };
        await _context.FinancialTransactions.AddAsync(txOut);

        // To Account (Add)
        var toBefore = toAcc.CurrentBalance;
        toAcc.CurrentBalance += dto.Amount;
        toAcc.LastUpdate = _clock.UtcNow;

        var txIn = new FinancialTransaction
        {
            BranchId = branchId,
            AccountId = toAcc.Id,
            TransactionType = FinancialTransactionType.Transfer,
            Amount = dto.Amount,
            BalanceBefore = toBefore,
            BalanceAfter = toAcc.CurrentBalance,
            TransactionDate = date,
            Reference = $"تحويل وارد من {fromAcc.Name}",
            Notes = dto.Notes,
            UserName = userName,
            InsertDate = _clock.UtcNow
        };
        await _context.FinancialTransactions.AddAsync(txIn);

        _auditTrail.Record(
            branchId,
            "Finance.AccountTransfer",
            dto.Notes,
            new { fromAccount = fromAcc.Id, fromBalance = fromBefore, toAccount = toAcc.Id, toBalance = toBefore },
            new { fromAccount = fromAcc.Id, fromBalance = fromAcc.CurrentBalance, toAccount = toAcc.Id, toBalance = toAcc.CurrentBalance, dto.Amount },
            null,
            User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            userName,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم تحويل {dto.Amount:N2} ج.م من {fromAcc.Name} إلى {toAcc.Name} بنجاح"
        });
    }

    // ==========================================
    // 3. Daily Cash Closing & Reconciliation & Multi-Channel Shift Management
    // ==========================================

    private async Task<(
        decimal CashIn, decimal CashOut,
        decimal VisaIn, decimal VisaOut,
        decimal InstaPayIn, decimal InstaPayOut,
        object Details)> CalculateChannelMovementsAsync(int branchId, DateTime fromDate, DateTime toDate)
    {
        // 1. JobCard Payments (strictly exclude historical & cancelled/deleted invoices, filter by payment date)
        var jobPayments = await _context.JobCardPayments
            .Include(p => p.JobCard)
            .Where(p => !p.IsDeleted && p.BranchId == branchId &&
                        p.JobCard != null && !p.JobCard.IsDeleted && !p.JobCard.IsHistorical && p.JobCard.Status != JobCardStatus.Cancelled &&
                        p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .ToListAsync();

        var cashFromJobs = jobPayments.Where(p => p.PaymentMethod == PaymentMethod.Cash).Sum(p => p.Amount);
        var visaFromJobs = jobPayments.Where(p => p.PaymentMethod == PaymentMethod.Card || p.PaymentMethod == PaymentMethod.BankTransfer).Sum(p => p.Amount);
        var instaPayFromJobs = jobPayments.Where(p => p.PaymentMethod == PaymentMethod.InstaPay).Sum(p => p.Amount);

        // 2. Client Payments (strictly filter by exact PaymentDate within window)
        var clientPayments = await _context.ClientPayments
            .Where(p => !p.IsDeleted && p.BranchId == branchId && p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .ToListAsync();

        var cashFromClients = clientPayments.Where(p => p.PaymentMethod == PaymentMethod.Cash).Sum(p => p.Amount);
        var visaFromClients = clientPayments.Where(p => p.PaymentMethod == PaymentMethod.Card || p.PaymentMethod == PaymentMethod.BankTransfer).Sum(p => p.Amount);
        var instaPayFromClients = clientPayments.Where(p => p.PaymentMethod == PaymentMethod.InstaPay).Sum(p => p.Amount);

        // 3. POS Invoices
        var posInvoices = await _context.PosInvoices
            .Where(i => !i.IsDeleted && i.BranchId == branchId && i.InsertDate >= fromDate && i.InsertDate <= toDate)
            .ToListAsync();

        // POS may split one invoice across cash and bank. Use its ledger postings
        // so each received portion is assigned to the account that actually received it.
        var posInvoiceNumbers = posInvoices.Select(i => i.InvoiceNumber).ToHashSet();
        var posTransactions = await _context.FinancialTransactions
            .Include(t => t.Account)
            .Where(t => !t.IsDeleted && t.BranchId == branchId
                && t.TransactionType == FinancialTransactionType.Income
                && t.TransactionDate >= fromDate && t.TransactionDate <= toDate
                && t.Notes != null && t.Notes.Contains("POS"))
            .ToListAsync();
        posTransactions = posTransactions.Where(t => posInvoiceNumbers.Contains(t.Reference)).ToList();
        var cashFromPos = posTransactions.Where(t => t.Account?.AccountType == FinancialAccountType.CashBox).Sum(t => t.Amount);
        var visaFromPos = posTransactions.Where(t => t.Account?.AccountType == FinancialAccountType.BankAccount).Sum(t => t.Amount);
        var instaPayFromPos = posTransactions.Where(t => t.Account?.AccountType is FinancialAccountType.InstaPay or FinancialAccountType.DigitalWallet).Sum(t => t.Amount);

        // 4. Supplier Returns (Cash refund received into workshop)
        var supplierRefunds = await _context.ProductReturns
            .Where(r => !r.IsDeleted && r.BranchId == branchId && r.ReturnType == ProductReturnType.SupplierReturn && r.RefundMethod == RefundMethod.CashRefund && r.InsertDate >= fromDate && r.InsertDate <= toDate)
            .SumAsync(r => (decimal?)r.TotalAmount) ?? 0m;

        // 5. General Expenses & Purchases
        var expenses = await _context.Expenses
            .Where(e => !e.IsDeleted && e.BranchId == branchId && ((e.InsertDate >= fromDate && e.InsertDate <= toDate) || (e.ExpenseDate >= fromDate && e.ExpenseDate <= toDate)))
            .ToListAsync();

        var loanAdvanceExpenses = expenses
            .Where(e => e.Notes != null && e.Notes.StartsWith("EMPLOYEE_LOAN_ADVANCE | "))
            .ToList();
        var expenseIds = expenses.Select(e => e.Id).ToHashSet();
        var expenseTransactions = await _context.FinancialTransactions
            .Include(t => t.Account)
            .Where(t => !t.IsDeleted && t.BranchId == branchId && t.TransactionType == FinancialTransactionType.Expense
                && t.ExpenseId.HasValue && expenseIds.Contains(t.ExpenseId.Value)
                && t.TransactionDate >= fromDate && t.TransactionDate <= toDate)
            .ToListAsync();
        var linkedExpenseIds = expenseTransactions.Where(t => t.ExpenseId.HasValue).Select(t => t.ExpenseId!.Value).ToHashSet();
        var legacyExpenses = expenses
            .Except(loanAdvanceExpenses)
            .Where(e => !linkedExpenseIds.Contains(e.Id))
            .ToList();
        var cashExpenses = expenseTransactions.Where(t => t.Account?.AccountType == FinancialAccountType.CashBox).Sum(t => t.Amount)
            + legacyExpenses.Where(e => e.PaymentMethod == PaymentMethod.Cash).Sum(e => e.Amount);
        var visaExpenses = expenseTransactions.Where(t => t.Account?.AccountType == FinancialAccountType.BankAccount).Sum(t => t.Amount)
            + legacyExpenses.Where(e => e.PaymentMethod == PaymentMethod.Card || e.PaymentMethod == PaymentMethod.BankTransfer).Sum(e => e.Amount);
        var instaPayExpenses = expenseTransactions.Where(t => t.Account?.AccountType is FinancialAccountType.InstaPay or FinancialAccountType.DigitalWallet).Sum(t => t.Amount)
            + legacyExpenses.Where(e => e.PaymentMethod == PaymentMethod.InstaPay).Sum(e => e.Amount);

        // Supplier balance payments are stored separately from Expenses. Include
        // these actual disbursements by their recorded payment channel.
        var supplierPayments = await _context.SupplierPayments
            .Include(p => p.FinancialAccount)
            .Where(p => !p.IsDeleted && p.BranchId == branchId && p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .ToListAsync();
        FinancialAccountType? SupplierChannel(SupplierPayment payment) => payment.FinancialAccount?.AccountType
            ?? (payment.PaymentMethod is PaymentMethod.Card or PaymentMethod.BankTransfer
                ? FinancialAccountType.BankAccount
                : payment.PaymentMethod == PaymentMethod.InstaPay
                    ? FinancialAccountType.InstaPay
                    : payment.PaymentMethod == PaymentMethod.Cash ? FinancialAccountType.CashBox : null);
        var supplierCashOut = supplierPayments.Where(p => SupplierChannel(p) == FinancialAccountType.CashBox).Sum(p => p.Amount);
        var supplierVisaOut = supplierPayments.Where(p => SupplierChannel(p) == FinancialAccountType.BankAccount).Sum(p => p.Amount);
        var supplierInstaPayOut = supplierPayments.Where(p => SupplierChannel(p) is FinancialAccountType.InstaPay or FinancialAccountType.DigitalWallet).Sum(p => p.Amount);

        // 6. Customer Returns (Refund paid back to client)
        var customerRefunds = await _context.ProductReturns
            .Where(r => !r.IsDeleted && r.BranchId == branchId && r.ReturnType == ProductReturnType.ClientReturn && r.RefundMethod == RefundMethod.CashRefund && r.InsertDate >= fromDate && r.InsertDate <= toDate)
            .SumAsync(r => (decimal?)r.TotalAmount) ?? 0m;

        // 7. Check direct payrolls if not captured in expenses
        var payrolls = await _context.Payrolls
            .Where(p => !p.IsDeleted && p.BranchId == branchId && p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .ToListAsync();

        var salaryExpensesRecorded = expenses.Where(e => e.ExpenseType == ExpenseType.Salaries).Sum(e => e.Amount);
        var directPayrollSum = payrolls.Where(p => !p.ExpenseId.HasValue).Sum(p => p.PaidAmount);
        var unrecordedPayrollCash = 0m;
        var unrecordedPayrollVisa = 0m;
        var unrecordedPayrollInstaPay = 0m;
        if (directPayrollSum > salaryExpensesRecorded)
        {
            var remainingPayroll = directPayrollSum - salaryExpensesRecorded;
            var cashPayroll = payrolls.Where(p => !p.ExpenseId.HasValue
                && (p.PaymentMethod == PaymentMethod.Cash || p.PaymentMethod == null)).Sum(p => p.PaidAmount);
            unrecordedPayrollCash = Math.Min(cashPayroll, remainingPayroll);
            remainingPayroll -= unrecordedPayrollCash;
            var visaPayroll = payrolls.Where(p => !p.ExpenseId.HasValue
                && (p.PaymentMethod == PaymentMethod.Card || p.PaymentMethod == PaymentMethod.BankTransfer)).Sum(p => p.PaidAmount);
            unrecordedPayrollVisa = Math.Min(visaPayroll, remainingPayroll);
            remainingPayroll -= unrecordedPayrollVisa;
            var instaPayroll = payrolls.Where(p => !p.ExpenseId.HasValue && p.PaymentMethod == PaymentMethod.InstaPay).Sum(p => p.PaidAmount);
            unrecordedPayrollInstaPay = Math.Min(instaPayroll, remainingPayroll);
        }

        // Account transfers are balance movements, not income or expenses. Include
        // both legs in their respective channels so a cash-to-bank exchange reduces
        // drawer cash and increases the bank balance without changing total funds.
        var transfers = await _context.FinancialTransactions
            .Include(t => t.Account)
            .Where(t => !t.IsDeleted && t.BranchId == branchId
                && t.TransactionType == FinancialTransactionType.Transfer
                && t.TransactionDate >= fromDate && t.TransactionDate <= toDate)
            .ToListAsync();
        decimal transferCashIn = 0m, transferCashOut = 0m;
        decimal transferVisaIn = 0m, transferVisaOut = 0m;
        decimal transferInstaPayIn = 0m, transferInstaPayOut = 0m;
        foreach (var transfer in transfers)
        {
            var isIncoming = transfer.BalanceAfter > transfer.BalanceBefore;
            var accountType = transfer.Account?.AccountType;
            if (accountType == FinancialAccountType.CashBox)
            {
                if (isIncoming) transferCashIn += transfer.Amount; else transferCashOut += transfer.Amount;
            }
            else if (accountType == FinancialAccountType.BankAccount)
            {
                if (isIncoming) transferVisaIn += transfer.Amount; else transferVisaOut += transfer.Amount;
            }
            else if (accountType is FinancialAccountType.InstaPay or FinancialAccountType.DigitalWallet)
            {
                if (isIncoming) transferInstaPayIn += transfer.Amount; else transferInstaPayOut += transfer.Amount;
            }
        }

        // Employee loan advances are already recorded as expenses. Repayments are
        // separate installment records and must be added back to the receiving channel.
        var loanRepayments = await _context.EmployeeLoanInstallments
            .Where(i => !i.IsDeleted && i.BranchId == branchId && i.Type == "Repayment"
                && i.InstallmentDate >= fromDate && i.InstallmentDate <= toDate)
            .ToListAsync();
        var loanRepaymentsCash = loanRepayments.Where(i => i.PaymentMethod == PaymentMethod.Cash).Sum(i => i.Amount);
        var loanRepaymentsInstaPay = loanRepayments.Where(i => i.PaymentMethod == PaymentMethod.InstaPay).Sum(i => i.Amount);

        var employeeLoans = await _context.EmployeeLoans
            .Where(l => !l.IsDeleted && l.BranchId == branchId && l.LoanDate >= fromDate && l.LoanDate <= toDate)
            .ToListAsync();
        var loanAdvancesCash = employeeLoans.Where(l => l.PaymentMethod == PaymentMethod.Cash).Sum(l => l.Amount);
        var loanAdvancesInstaPay = employeeLoans.Where(l => l.PaymentMethod == PaymentMethod.InstaPay).Sum(l => l.Amount);
        var outstandingEmployeeLoanBalance = await _context.EmployeeLoans
            .Where(l => !l.IsDeleted && l.BranchId == branchId && l.Status == "Active")
            .SumAsync(l => (decimal?)l.RemainingBalance) ?? 0m;

        var manualDeposits = await _context.FinancialTransactions
            .Include(t => t.Account)
            .Where(t => !t.IsDeleted && t.BranchId == branchId
                && t.TransactionType == FinancialTransactionType.Income
                && t.Reference.StartsWith("MANUAL_DEPOSIT | ")
                && t.TransactionDate >= fromDate && t.TransactionDate <= toDate)
            .ToListAsync();
        var depositCash = manualDeposits.Where(t => t.Account?.AccountType == FinancialAccountType.CashBox).Sum(t => t.Amount);
        var depositVisa = manualDeposits.Where(t => t.Account?.AccountType == FinancialAccountType.BankAccount).Sum(t => t.Amount);
        var depositInstaPay = manualDeposits.Where(t => t.Account?.AccountType is FinancialAccountType.InstaPay or FinancialAccountType.DigitalWallet).Sum(t => t.Amount);

        var totalCashIn = cashFromJobs + cashFromClients + cashFromPos + supplierRefunds + loanRepaymentsCash + depositCash + transferCashIn;
        var totalCashOut = cashExpenses + loanAdvancesCash + supplierCashOut + customerRefunds + unrecordedPayrollCash + transferCashOut;

        var totalVisaIn = visaFromJobs + visaFromClients + visaFromPos + depositVisa + transferVisaIn;
        var totalVisaOut = visaExpenses + unrecordedPayrollVisa + supplierVisaOut + transferVisaOut;

        var totalInstaPayIn = instaPayFromJobs + instaPayFromClients + instaPayFromPos + loanRepaymentsInstaPay + depositInstaPay + transferInstaPayIn;
        var totalInstaPayOut = instaPayExpenses + unrecordedPayrollInstaPay + loanAdvancesInstaPay + supplierInstaPayOut + transferInstaPayOut;

        var details = new
        {
            EmployeeLoanSummary = new
            {
                AdvancesToday = loanAdvancesCash + loanAdvancesInstaPay,
                RepaymentsToday = loanRepaymentsCash + loanRepaymentsInstaPay,
                OutstandingEmployeeLoanBalance = outstandingEmployeeLoanBalance
            },
            CashInBreakdown = new
            {
                JobCards = cashFromJobs,
                ClientPayments = cashFromClients,
                PosSales = cashFromPos,
                SupplierRefunds = supplierRefunds,
                EmployeeLoanRepayments = loanRepaymentsCash,
                ManualDeposits = depositCash,
                AccountTransfersIn = transferCashIn,
                Total = totalCashIn
            },
            CashOutBreakdown = new
            {
                ExpensesAndPurchases = cashExpenses,
                SupplierPayments = supplierCashOut,
                CustomerRefunds = customerRefunds,
                EmployeeLoanAdvances = loanAdvancesCash,
                PayrollNotCapturedAsExpense = unrecordedPayrollCash,
                AccountTransfersOut = transferCashOut,
                Total = totalCashOut
            },
            VisaInBreakdown = new
            {
                JobCards = visaFromJobs,
                ClientPayments = visaFromClients,
                PosSales = visaFromPos,
                ManualDeposits = depositVisa,
                AccountTransfersIn = transferVisaIn,
                Total = totalVisaIn
            },
            VisaOutBreakdown = new
            {
                ExpensesAndPurchases = visaExpenses,
                PayrollNotCapturedAsExpense = unrecordedPayrollVisa,
                SupplierPayments = supplierVisaOut,
                AccountTransfersOut = transferVisaOut,
                Total = totalVisaOut
            },
            InstaPayInBreakdown = new
            {
                JobCards = instaPayFromJobs,
                ClientPayments = instaPayFromClients,
                PosSales = instaPayFromPos,
                EmployeeLoanRepayments = loanRepaymentsInstaPay,
                ManualDeposits = depositInstaPay,
                AccountTransfersIn = transferInstaPayIn,
                Total = totalInstaPayIn
            },
            InstaPayOutBreakdown = new
            {
                ExpensesAndPurchases = instaPayExpenses,
                PayrollNotCapturedAsExpense = unrecordedPayrollInstaPay,
                SupplierPayments = supplierInstaPayOut,
                EmployeeLoanAdvances = loanAdvancesInstaPay,
                AccountTransfersOut = transferInstaPayOut,
                Total = totalInstaPayOut
            }
        };

        return (totalCashIn, totalCashOut, totalVisaIn, totalVisaOut, totalInstaPayIn, totalInstaPayOut, details);
    }

    private async Task<(DateTime FromUtc, DateTime ToUtc)> ResolveSessionWindowUtcAsync(int branchId, DailyClosing session, DateTime localToday)
    {
        var (dayStartUtc, dayEndUtc) = await BusinessDateHelper.GetLocalDayBoundsUtcAsync(_clock, branchId, session.ClosingDate.Date);
        if (session.ClosingDate.Date < localToday)
        {
            return (dayStartUtc, dayEndUtc);
        }

        var fromUtc = session.OpenedAt < dayStartUtc ? session.OpenedAt : dayStartUtc;
        var utcNow = _clock.UtcNow;
        var toUtc = utcNow > dayEndUtc ? utcNow : dayEndUtc;
        return (fromUtc, toUtc);
    }

    [HttpGet("daily-closing/calculate")]
    public async Task<IActionResult> CalculateDailyClosing([FromQuery] int? accountId = null, [FromQuery] DateTime? date = null)
    {
        var branchId = GetCurrentBranchId();
        var localToday = await _clock.GetLocalTodayAsync(branchId);

        var activeSession = await _context.DailyClosings
            .Include(c => c.Account)
            .Where(c => c.BranchId == branchId && c.Status == CashDrawerStatus.Open && !c.IsDeleted)
            .OrderByDescending(c => c.IsBackdatedWorkingDay)
            .ThenByDescending(c => c.ClosingDate)
            .ThenByDescending(c => c.OpenedAt)
            .FirstOrDefaultAsync();

        DateTime fromDate;
        DateTime toDate;
        DateTime closingDate;
        decimal openingCash;
        decimal openingVisa;
        decimal openingInstaPay;

        if (activeSession != null && !date.HasValue)
        {
            (fromDate, toDate) = await ResolveSessionWindowUtcAsync(branchId, activeSession, localToday);
            closingDate = activeSession.ClosingDate.Date;
            openingCash = activeSession.OpeningCash != 0 || activeSession.OpeningVisa != 0 || activeSession.OpeningInstaPay != 0
                ? activeSession.OpeningCash : activeSession.OpeningBalance;
            openingVisa = activeSession.OpeningVisa;
            openingInstaPay = activeSession.OpeningInstaPay;
        }
        else
        {
            closingDate = date?.Date ?? localToday;
            (fromDate, toDate) = await BusinessDateHelper.GetLocalDayBoundsUtcAsync(_clock, branchId, closingDate);

            openingCash = await _context.FinancialAccounts
                .Where(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted)
                .SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m;
            openingVisa = await _context.FinancialAccounts
                .Where(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.BankAccount && !a.IsDeleted)
                .SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m;
            openingInstaPay = await _context.FinancialAccounts
                .Where(a => a.BranchId == branchId && (a.AccountType == FinancialAccountType.InstaPay || a.AccountType == FinancialAccountType.DigitalWallet) && !a.IsDeleted)
                .SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m;
        }

        var m = await CalculateChannelMovementsAsync(branchId, fromDate, toDate);

        var expectedCash = openingCash + m.CashIn - m.CashOut;
        var expectedVisa = openingVisa + m.VisaIn - m.VisaOut;
        var expectedInstaPay = openingInstaPay + m.InstaPayIn - m.InstaPayOut;

        var totalOpening = openingCash + openingVisa + openingInstaPay;
        var totalDayIncome = m.CashIn + m.VisaIn + m.InstaPayIn;
        var totalDayOutflow = m.CashOut + m.VisaOut + m.InstaPayOut;
        var totalDayNet = totalDayIncome - totalDayOutflow;
        var totalExpectedAll = expectedCash + expectedVisa + expectedInstaPay;

        var calc = new DailyClosingCalculationDto
        {
            ClosingDate = closingDate,
            AccountId = activeSession?.AccountId ?? accountId ?? 1,
            AccountName = activeSession?.Account?.Name ?? "درج الكاش والخزينة الرئيسية",
            OpeningBalance = totalOpening,
            TotalCashIn = m.CashIn,
            TotalCashOut = m.CashOut,
            ExpectedCash = expectedCash,

            OpeningCash = openingCash,
            OpeningVisa = openingVisa,
            OpeningInstaPay = openingInstaPay,

            TotalVisaIn = m.VisaIn,
            TotalVisaOut = m.VisaOut,
            ExpectedVisa = expectedVisa,

            TotalInstaPayIn = m.InstaPayIn,
            TotalInstaPayOut = m.InstaPayOut,
            ExpectedInstaPay = expectedInstaPay,

            TotalDayIncome = totalDayIncome,
            TotalDayOutflow = totalDayOutflow,
            TotalDayNet = totalDayNet,
            TotalExpectedAll = totalExpectedAll
        };

        return Ok(new SingleObjectResponseModel<DailyClosingCalculationDto>
        {
            IsDone = true,
            ReturnMessage = "تم حساب إجماليات الخزينة اليومية بنجاح",
            SingleObject = calc
        });
    }

    [HttpGet("daily-detail")]
    public async Task<IActionResult> GetDailyDetail([FromQuery] DateTime date)
    {
        var branchId = GetCurrentBranchId();
        var localDate = date.Date;
        var localToday = await _clock.GetLocalTodayAsync(branchId, HttpContext.RequestAborted);
        if (localDate > localToday)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن عرض تفاصيل يوم مستقبلي." });

        var (fromUtc, toUtc) = await BusinessDateHelper.GetLocalDayBoundsUtcAsync(_clock, branchId, localDate, HttpContext.RequestAborted);
        var jobs = await _context.JobCards.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted && !item.IsHistorical
                && ((item.BusinessDate.HasValue && item.BusinessDate.Value >= fromUtc && item.BusinessDate.Value <= toUtc)
                    || (!item.BusinessDate.HasValue && item.InsertDate >= fromUtc && item.InsertDate <= toUtc)))
            .OrderBy(item => item.BusinessDate ?? item.InsertDate)
            .Select(item => new { item.Id, documentNumber = item.JobNumber, customer = item.CustomerName,
                item.CarPlate, item.CarModel, item.TotalAmount, item.PaidAmount, item.RemainingBalance,
                date = item.BusinessDate ?? item.InsertDate, status = item.Status.ToString() })
            .ToListAsync(HttpContext.RequestAborted);
        var pos = await _context.PosInvoices.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted && item.InvoiceDate >= fromUtc && item.InvoiceDate <= toUtc)
            .OrderBy(item => item.InvoiceDate)
            .Select(item => new { item.Id, documentNumber = item.InvoiceNumber, customer = item.Client == null ? "نقدي" : item.Client.Name,
                item.NetAmount, item.PaidAmount, remainingBalance = item.NetAmount - item.PaidAmount,
                item.PaymentMethod, date = item.InvoiceDate })
            .ToListAsync(HttpContext.RequestAborted);
        var purchases = await _context.Purchases.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted && !item.IsDraft && item.PurchaseDate >= fromUtc && item.PurchaseDate <= toUtc)
            .OrderBy(item => item.PurchaseDate)
            .Select(item => new { item.Id, documentNumber = item.InvoiceNumber, supplier = item.Supplier!.CompanyName,
                item.TotalAmount, item.PaidAmount, item.RemainingBalance, date = item.PurchaseDate })
            .ToListAsync(HttpContext.RequestAborted);
        var expenses = await _context.Expenses.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted
                && ((item.ExpenseDate >= fromUtc && item.ExpenseDate <= toUtc) || (item.InsertDate >= fromUtc && item.InsertDate <= toUtc)))
            .OrderBy(item => item.ExpenseDate)
            .Select(item => new { item.Id, documentNumber = item.InvoiceNumber, description = item.Notes,
                item.Amount, item.PaymentMethod, date = item.ExpenseDate })
            .ToListAsync(HttpContext.RequestAborted);
        var supplierPayments = await _context.SupplierPayments.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted && item.PaymentDate >= fromUtc && item.PaymentDate <= toUtc)
            .OrderBy(item => item.PaymentDate)
            .Select(item => new { item.Id, supplier = item.Supplier!.CompanyName, item.Amount, item.PaymentMethod, date = item.PaymentDate })
            .ToListAsync(HttpContext.RequestAborted);
        var clientPayments = await _context.ClientPayments.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted && item.PaymentDate >= fromUtc && item.PaymentDate <= toUtc)
            .OrderBy(item => item.PaymentDate)
            .Select(item => new { item.Id, customer = item.Client!.Name, item.Amount, item.PaymentMethod, date = item.PaymentDate })
            .ToListAsync(HttpContext.RequestAborted);
        var returns = await _context.ProductReturns.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted && item.ReturnDate >= fromUtc && item.ReturnDate <= toUtc)
            .OrderBy(item => item.ReturnDate)
            .Select(item => new { item.Id, documentNumber = item.ReturnNumber, type = item.ReturnType.ToString(),
                item.TotalAmount, date = item.ReturnDate, item.RefundMethod })
            .ToListAsync(HttpContext.RequestAborted);
        var damages = await _context.DamageDocuments.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted && item.Status == DamageDocumentStatus.Posted
                && item.DamageDate >= fromUtc && item.DamageDate <= toUtc)
            .OrderBy(item => item.DamageDate)
            .Select(item => new { item.Id, documentNumber = item.DocumentNumber, product = item.Product!.Name,
                item.Quantity, item.TotalCostValue, date = item.DamageDate })
            .ToListAsync(HttpContext.RequestAborted);

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم تحميل تفاصيل اليوم.",
            SingleObject = new { date = localDate, jobs, pos, purchases, expenses, supplierPayments, clientPayments, returns, damages }
        });
    }

    [HttpPost("daily-closing")]
    public async Task<IActionResult> SubmitDailyClosing([FromBody] DailyClosingSubmitDto dto)
    {
        return await CloseCashDrawer(new CloseCashDrawerDto
        {
            ActualCash = dto.ActualCash,
            ActualVisa = dto.ActualVisa,
            ActualInstaPay = dto.ActualInstaPay,
            Notes = dto.Notes
        });
    }

    [HttpGet("daily-closing/history")]
    public async Task<IActionResult> GetClosingHistory()
    {
        var branchId = GetCurrentBranchId();

        var history = await _context.DailyClosings
            .Include(c => c.Account)
            .Where(c => c.BranchId == branchId && !c.IsDeleted)
            .OrderByDescending(c => c.OpenedAt)
            .Take(60)
            .Select(c => new DailyClosingDto
            {
                Id = c.Id,
                ClosingDate = c.ClosingDate,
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

                OpeningCash = c.OpeningCash != 0 || c.OpeningVisa != 0 || c.OpeningInstaPay != 0 ? c.OpeningCash : c.OpeningBalance,
                OpeningVisa = c.OpeningVisa,
                OpeningInstaPay = c.OpeningInstaPay,

                TotalVisaIn = c.TotalVisaIn,
                TotalVisaOut = c.TotalVisaOut,
                ExpectedVisa = c.ExpectedVisa,
                ActualVisa = c.ActualVisa,
                DifferenceVisa = c.DifferenceVisa,

                TotalInstaPayIn = c.TotalInstaPayIn,
                TotalInstaPayOut = c.TotalInstaPayOut,
                ExpectedInstaPay = c.ExpectedInstaPay,
                ActualInstaPay = c.ActualInstaPay,
                DifferenceInstaPay = c.DifferenceInstaPay,

                TotalDayIncome = c.TotalDayIncome,
                TotalDayOutflow = c.TotalDayOutflow,
                TotalDayNet = c.TotalDayNet,
                ReportJson = c.ReportJson,

                ClosedAt = c.ClosedAt,
                Notes = c.Notes,
                ClosingNotes = c.ClosingNotes,
                ClosedByUserName = c.ClosedByUserName,
                IsSettled = c.IsSettled,
                InsertDate = c.InsertDate ?? _clock.UtcNow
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
        var localToday = await _clock.GetLocalTodayAsync(branchId);

        var session = await _context.DailyClosings
            .Include(c => c.Account)
            .Where(c => c.BranchId == branchId && c.Status == CashDrawerStatus.Open && !c.IsDeleted)
            .OrderByDescending(c => c.IsBackdatedWorkingDay)
            .ThenByDescending(c => c.ClosingDate)
            .ThenByDescending(c => c.OpenedAt)
            .FirstOrDefaultAsync();

        var cashAccounts = _context.FinancialAccounts
            .Where(a => a.BranchId == branchId && !a.IsDeleted && a.AccountType == FinancialAccountType.CashBox);
        var bankAccounts = _context.FinancialAccounts
            .Where(a => a.BranchId == branchId && !a.IsDeleted && a.AccountType == FinancialAccountType.BankAccount);
        var digitalAccounts = _context.FinancialAccounts
            .Where(a => a.BranchId == branchId && !a.IsDeleted
                && (a.AccountType == FinancialAccountType.InstaPay || a.AccountType == FinancialAccountType.DigitalWallet));
        var defaultAccount = await cashAccounts.OrderBy(a => a.Id).FirstOrDefaultAsync();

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
                    RealLocalToday = localToday.ToString("yyyy-MM-dd"),
                    DefaultAccountId = defaultAccount?.Id ?? 1,
                    DefaultAccountName = defaultAccount?.Name ?? "درج الكاش والخزينة الرئيسية",
                    CurrentAccountBalance = defaultAccount?.CurrentBalance ?? 0,
                    CashBalance = await cashAccounts.SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m,
                    BankBalance = await bankAccounts.SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m,
                    InstaPayBalance = await digitalAccounts.SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m,
                    TotalBalance = (await cashAccounts.SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m)
                        + (await bankAccounts.SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m)
                        + (await digitalAccounts.SumAsync(a => (decimal?)a.CurrentBalance) ?? 0m)
                }
            });
        }

        var (fromDate, toDate) = await ResolveSessionWindowUtcAsync(branchId, session, localToday);

        var openingCash = session.OpeningCash != 0 || session.OpeningVisa != 0 || session.OpeningInstaPay != 0
            ? session.OpeningCash : session.OpeningBalance;
        var openingVisa = session.OpeningVisa;
        var openingInstaPay = session.OpeningInstaPay;

        var m = await CalculateChannelMovementsAsync(branchId, fromDate, toDate);

        var expectedCash = openingCash + m.CashIn - m.CashOut;
        var expectedVisa = openingVisa + m.VisaIn - m.VisaOut;
        var expectedInstaPay = openingInstaPay + m.InstaPayIn - m.InstaPayOut;

        var totalOpening = openingCash + openingVisa + openingInstaPay;
        var totalDayIncome = m.CashIn + m.VisaIn + m.InstaPayIn;
        var totalDayOutflow = m.CashOut + m.VisaOut + m.InstaPayOut;
        var totalDayNet = totalDayIncome - totalDayOutflow;
        var totalExpectedAll = expectedCash + expectedVisa + expectedInstaPay;

        var dto = new CashDrawerSessionDto
        {
            Id = session.Id,
            AccountId = session.AccountId,
            AccountName = session.Account?.Name ?? defaultAccount?.Name ?? "درج الكاش",
            ClosingDate = session.ClosingDate.Date,
            IsBackdatedWorkingDay = session.IsBackdatedWorkingDay || session.ClosingDate.Date < localToday,
            Status = session.Status,
            OpenedAt = session.OpenedAt,
            OpenedByUserName = session.OpenedByUserName ?? "المستخدم",
            OpeningBalance = totalOpening,
            TotalCashIn = m.CashIn,
            TotalCashOut = m.CashOut,
            ExpectedCash = expectedCash,
            ActualCash = session.ActualCash,
            Difference = session.Difference,

            OpeningCash = openingCash,
            OpeningVisa = openingVisa,
            OpeningInstaPay = openingInstaPay,

            TotalVisaIn = m.VisaIn,
            TotalVisaOut = m.VisaOut,
            ExpectedVisa = expectedVisa,
            ActualVisa = session.ActualVisa,
            DifferenceVisa = session.DifferenceVisa,

            TotalInstaPayIn = m.InstaPayIn,
            TotalInstaPayOut = m.InstaPayOut,
            ExpectedInstaPay = expectedInstaPay,
            ActualInstaPay = session.ActualInstaPay,
            DifferenceInstaPay = session.DifferenceInstaPay,

            TotalDayIncome = totalDayIncome,
            TotalDayOutflow = totalDayOutflow,
            TotalDayNet = totalDayNet,
            TotalExpectedAll = totalExpectedAll,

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
                RealLocalToday = localToday.ToString("yyyy-MM-dd"),
                Session = dto,
                Details = m.Details
            }
        });
    }

    private async Task<IActionResult> ReopenSessionInternalAsync(
        DailyClosing session,
        DateTime localToday,
        int branchId,
        long? userId,
        string userName,
        string? notes)
    {
        var isLockedMonth = await _context.MonthClosings.AnyAsync(c =>
            c.BranchId == branchId && !c.IsDeleted && c.IsLocked &&
            c.Month == session.ClosingDate.Month && c.Year == session.ClosingDate.Year);
        if (isLockedMonth)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"لا يمكن إعادة فتح يوم {session.ClosingDate:yyyy-MM-dd} لأن شهر {session.ClosingDate.Month}/{session.ClosingDate.Year} مقفل ومعتمد رسمياً."
            });
        }

        var prevStatus = session.Status.ToString();
        session.Status = CashDrawerStatus.Open;
        session.IsBackdatedWorkingDay = session.ClosingDate.Date < localToday;
        session.ClosedAt = null;
        session.ClosedByUserId = null;
        session.ClosedByUserName = null;
        session.IsSettled = false;
        session.LastUpdate = _clock.UtcNow;
        if (!string.IsNullOrWhiteSpace(notes))
            session.Notes = string.IsNullOrWhiteSpace(session.Notes) ? notes.Trim() : $"{session.Notes} | إعادة فتح: {notes.Trim()}";

        _auditTrail.Record(
            branchId,
            "CashDrawer.Reopened",
            notes ?? $"إعادة فتح يوم {session.ClosingDate:yyyy-MM-dd}",
            new { status = prevStatus, closingDate = session.ClosingDate },
            new { status = CashDrawerStatus.Open.ToString(), closingDate = session.ClosingDate, session.IsBackdatedWorkingDay },
            null,
            userId?.ToString(),
            userName,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        await _context.SaveChangesAsync();
        _operations.Invalidate(branchId);

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = Contracts.enums.ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = $"تم إعادة فتح درج النقدية ليوم {session.ClosingDate:yyyy-MM-dd} بنجاح! جميع الفواتير والمدفوعات والحركات المسجلة الآن ستُربط بهذا اليوم.",
            SingleObject = new
            {
                SessionId = session.Id,
                session.AccountId,
                ClosingDate = session.ClosingDate.Date,
                session.IsBackdatedWorkingDay,
                session.OpeningBalance,
                session.OpeningCash,
                session.OpeningVisa,
                session.OpeningInstaPay,
                session.OpenedAt,
                session.OpenedByUserName,
                WasReopened = true
            }
        });
    }

    [HttpPost("cash-drawer/reopen")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> ReopenCashDrawer([FromBody] ReopenCashDrawerDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Notes))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سبب إعادة فتح اليومية مطلوب." });

        var branchId = GetCurrentBranchId();
        var localToday = await _clock.GetLocalTodayAsync(branchId);
        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        DailyClosing? targetSession = null;
        if (dto.SessionId.HasValue && dto.SessionId.Value > 0)
        {
            targetSession = await _context.DailyClosings
                .Include(c => c.Account)
                .FirstOrDefaultAsync(c => c.Id == dto.SessionId.Value && c.BranchId == branchId && !c.IsDeleted);
        }
        else if (dto.BusinessDate.HasValue)
        {
            var d = dto.BusinessDate.Value.Date;
            targetSession = await _context.DailyClosings
                .Include(c => c.Account)
                .FirstOrDefaultAsync(c => c.BranchId == branchId && c.ClosingDate.Date == d && !c.IsDeleted);
        }

        if (targetSession == null)
        {
            if (dto.BusinessDate.HasValue)
            {
                return await OpenCashDrawer(new OpenCashDrawerDto
                {
                    BusinessDate = dto.BusinessDate,
                    ReopenIfClosed = true,
                    Notes = dto.Notes
                });
            }
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لم يتم العثور على يومية مطابقة لإعادة فتحها." });
        }

        var targetDate = targetSession.ClosingDate.Date;
        var branchSettings = await _context.Branches.AsNoTracking()
            .Where(branch => branch.Id == branchId)
            .Select(branch => new { branch.AllowOvernightShifts })
            .FirstOrDefaultAsync();
        var otherOpen = await _context.DailyClosings
            .FirstOrDefaultAsync(item => item.BranchId == branchId && !item.IsDeleted
                && item.Status == CashDrawerStatus.Open && item.ClosingDate.Date != targetDate);
        if (otherOpen != null && !(branchSettings?.AllowOvernightShifts ?? false))
        {
            return Conflict(new
            {
                code = "PREVIOUS_DRAWER_OPEN",
                message = $"يوجد درج نقدية مفتوح حالياً ليوم {otherOpen.ClosingDate:yyyy-MM-dd}. أغلقه أولاً قبل فتح يوم آخر.",
                redirectTo = "/ohda/finance"
            });
        }

        return await ReopenSessionInternalAsync(targetSession, localToday, branchId, userId, userName, dto.Notes);
    }

    [HttpPost("cash-drawer/open")]
    [Authorize(Roles = "Cashier,Manager,Admin,SuperAdmin")]
    public async Task<IActionResult> OpenCashDrawer([FromBody] OpenCashDrawerDto dto)
    {
        var branchId = GetCurrentBranchId();
        await EnsureDefaultAccountsAsync(branchId);
        var localToday = await _clock.GetLocalTodayAsync(branchId);
        var targetDate = (dto.BusinessDate ?? localToday).Date;

        if (targetDate > localToday)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن فتح درج النقدية لتاريخ مستقبلي."
            });
        }

        var isLockedMonth = await _context.MonthClosings.AnyAsync(c =>
            c.BranchId == branchId && !c.IsDeleted && c.IsLocked &&
            c.Month == targetDate.Month && c.Year == targetDate.Year);
        if (isLockedMonth)
        {
            return Conflict(new
            {
                code = "MONTH_ENDED",
                message = $"شهر {targetDate.Month}/{targetDate.Year} مقفل ومعتمد رسمياً. أعد فتحه من شاشة إقفال الشهر أولاً.",
                redirectTo = "/ohda/month-closing"
            });
        }

        var targetPeriodIsOpen = await _context.Periods.AnyAsync(period => period.BranchId == branchId
            && !period.IsDeleted && period.Status == AccountingPeriodStatus.Open
            && period.StartDate.Date <= targetDate && period.EndDate.Date >= targetDate);
        if (!targetPeriodIsOpen)
        {
            return Conflict(new
            {
                code = "MONTH_NOT_OPEN",
                message = "لا يمكن فتح هذا اليوم قبل فتح الشهر المحاسبي الذي يحتويه.",
                redirectTo = "/ohda/open-month"
            });
        }

        if (targetDate == localToday)
        {
            var monthGate = await _operations.CheckPostingGateAsync(branchId, requiresDrawer: false);
            if (monthGate?.Code is "MONTH_NOT_OPEN" or "MONTH_ENDED")
                return Conflict(new { code = monthGate.Code, message = monthGate.Message, redirectTo = monthGate.RedirectTo });
        }

        var branchSettings = await _context.Branches.AsNoTracking()
            .Where(branch => branch.Id == branchId)
            .Select(branch => new { branch.AllowOvernightShifts })
            .FirstOrDefaultAsync();
        var otherOpen = await _context.DailyClosings
            .FirstOrDefaultAsync(item => item.BranchId == branchId && !item.IsDeleted
                && item.Status == CashDrawerStatus.Open && item.ClosingDate.Date != targetDate);
        if (otherOpen != null && !(branchSettings?.AllowOvernightShifts ?? false))
        {
            return Conflict(new
            {
                code = "PREVIOUS_DRAWER_OPEN",
                message = $"يوجد درج نقدية مفتوح حالياً ليوم {otherOpen.ClosingDate:yyyy-MM-dd}. أغلقه أولاً قبل فتح يوم آخر.",
                redirectTo = "/ohda/finance"
            });
        }

        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        var existingSession = await _context.DailyClosings
            .Include(c => c.Account)
            .FirstOrDefaultAsync(c => c.BranchId == branchId && c.ClosingDate.Date == targetDate && !c.IsDeleted);

        if (existingSession != null)
        {
            if (existingSession.Status == CashDrawerStatus.Open)
            {
                existingSession.IsBackdatedWorkingDay = targetDate < localToday;
                await _context.SaveChangesAsync();
                _operations.Invalidate(branchId);
                return Ok(new SingleObjectResponseModel<object>
                {
                    ErrorCode = Contracts.enums.ErrorCatalog.noError,
                    IsDone = true,
                    ReturnMessage = $"درج النقدية ليوم {targetDate:yyyy-MM-dd} مفتوح بالفعل وجاهز للعمل.",
                    SingleObject = new
                    {
                        SessionId = existingSession.Id,
                        existingSession.AccountId,
                        ClosingDate = existingSession.ClosingDate.Date,
                        existingSession.IsBackdatedWorkingDay,
                        existingSession.OpeningBalance,
                        existingSession.OpeningCash,
                        existingSession.OpeningVisa,
                        existingSession.OpeningInstaPay,
                        existingSession.OpenedAt,
                        existingSession.OpenedByUserName
                    }
                });
            }

            if (dto.ReopenIfClosed)
            {
                if (string.IsNullOrWhiteSpace(dto.Notes))
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سبب إعادة فتح اليومية مطلوب." });
                if (!(User.IsInRole("Admin") || User.IsInRole("SuperAdmin")))
                    return Forbid();
                return await ReopenSessionInternalAsync(existingSession, localToday, branchId, userId, userName, dto.Notes);
            }
        }

        var previousClosed = await _context.DailyClosings.AsNoTracking()
            .Where(item => item.BranchId == branchId && !item.IsDeleted
                && item.Status == CashDrawerStatus.Closed && item.ClosingDate.Date < targetDate)
            .OrderByDescending(item => item.ClosingDate)
            .FirstOrDefaultAsync();
        var requestedOpeningCash = dto.OpeningCash != 0 || dto.OpeningVisa != 0 || dto.OpeningInstaPay != 0
            ? dto.OpeningCash : dto.OpeningBalance;
        if (targetDate == localToday && previousClosed != null && requestedOpeningCash != previousClosed.ActualCash
            && string.IsNullOrWhiteSpace(dto.OpeningDifferenceReason))
        {
            return BadRequest(new
            {
                code = "OPENING_DIFFERENCE_REASON_REQUIRED",
                message = $"رصيد إغلاق اليوم السابق {previousClosed.ActualCash:N2} ج.م. أدخل سبب اختلاف رصيد الافتتاح."
            });
        }

        var account = dto.AccountId.HasValue
            ? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.AccountId.Value && a.BranchId == branchId && !a.IsDeleted)
            : await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted)
              ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && !a.IsDeleted);

        if (account == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يوجد حساب مالي متاح لفتح درج النقدية."
            });
        }

        if (dto.OpeningCash < 0 || dto.OpeningBalance < 0 || dto.OpeningVisa < 0 || dto.OpeningInstaPay < 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن فتح درج النقدية برصيد افتتاح سالب. يجب أن يكون الرصيد صفراً أو أكبر."
            });
        }

        var openingCash = dto.OpeningCash != 0 || dto.OpeningVisa != 0 || dto.OpeningInstaPay != 0
            ? dto.OpeningCash : dto.OpeningBalance;
        var openingVisa = dto.OpeningVisa;
        var openingInstaPay = dto.OpeningInstaPay;
        var totalOpening = openingCash + openingVisa + openingInstaPay;
        if (totalOpening == 0 && dto.OpeningBalance > 0)
        {
            totalOpening = dto.OpeningBalance;
            openingCash = dto.OpeningBalance;
        }

        // Only adjust live account balances when opening Today (not when creating a backdated historical shift)
        async Task ReconcileOpeningBalanceAsync(FinancialAccount? acc, decimal targetOpening, string channelLabel, bool allowDecrease)
        {
            if (targetDate < localToday) return;
            if (!allowDecrease && acc != null && targetOpening <= acc.CurrentBalance)
                return;
            if (acc == null || targetOpening == acc.CurrentBalance) return;
            var before = acc.CurrentBalance;
            acc.CurrentBalance = targetOpening;
            acc.LastUpdate = _clock.UtcNow;
            await _context.FinancialTransactions.AddAsync(new FinancialTransaction
            {
                BranchId = branchId,
                AccountId = acc.Id,
                TransactionType = FinancialTransactionType.Adjustment,
                Amount = Math.Abs(targetOpening - before),
                BalanceBefore = before,
                BalanceAfter = acc.CurrentBalance,
                TransactionDate = _clock.UtcNow,
                Reference = $"تسوية رصيد افتتاح درج النقدية ({channelLabel})",
                Notes = string.IsNullOrWhiteSpace(dto.OpeningDifferenceReason)
                    ? (dto.Notes ?? "تسوية الرصيد الافتتاحي")
                    : dto.OpeningDifferenceReason,
                UserName = userName,
                InsertDate = _clock.UtcNow
            });
        }

        await ReconcileOpeningBalanceAsync(account, openingCash, "كاش الدرج", allowDecrease: true);
        var bankAcc = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.BankAccount && !a.IsDeleted);
        await ReconcileOpeningBalanceAsync(bankAcc, openingVisa, "الفيزا والبنك", allowDecrease: false);
        var instaAcc = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && (a.AccountType == FinancialAccountType.InstaPay || a.AccountType == FinancialAccountType.DigitalWallet) && !a.IsDeleted);
        await ReconcileOpeningBalanceAsync(instaAcc, openingInstaPay, "إنستاباي", allowDecrease: false);

        var localNow = await _clock.GetLocalNowAsync(branchId);
        var openedAtUtc = targetDate == localToday
            ? _clock.UtcNow
            : await _clock.ToUtcAsync(branchId, targetDate.Add(localNow.TimeOfDay));

        var session = new DailyClosing
        {
            BranchId = branchId,
            AccountId = account.Id,
            Status = CashDrawerStatus.Open,
            OpenedAt = openedAtUtc,
            ClosingDate = targetDate,
            IsBackdatedWorkingDay = targetDate < localToday,
            OpenedByUserId = userId,
            OpenedByUserName = userName,
            OpeningBalance = totalOpening,
            OpeningCash = openingCash,
            OpeningVisa = openingVisa,
            OpeningInstaPay = openingInstaPay,
            TotalCashIn = 0,
            TotalCashOut = 0,
            ExpectedCash = openingCash,
            ExpectedVisa = openingVisa,
            ExpectedInstaPay = openingInstaPay,
            ActualCash = 0,
            Difference = 0,
            Notes = dto.Notes,
            IsSettled = false,
            InsertDate = _clock.UtcNow
        };

        await _context.DailyClosings.AddAsync(session);
        _auditTrail.Record(
            branchId,
            "CashDrawer.Opened",
            dto.OpeningDifferenceReason ?? dto.Notes,
            previousClosed == null ? null : new { openingCash = previousClosed.ActualCash },
            new { openingCash, openingVisa, openingInstaPay, session.ClosingDate, session.IsBackdatedWorkingDay },
            null,
            userId?.ToString(),
            userName,
            HttpContext.Connection.RemoteIpAddress?.ToString());
        await _context.SaveChangesAsync();
        _operations.Invalidate(branchId);

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = Contracts.enums.ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = $"تم فتح درج النقدية ليوم {targetDate:yyyy-MM-dd} بنجاح (كاش: {openingCash:N2} ج.م، فيزا: {openingVisa:N2} ج.م، إنستاباي: {openingInstaPay:N2} ج.م، الإجمالي: {totalOpening:N2} ج.م)",
            SingleObject = new
            {
                SessionId = session.Id,
                session.AccountId,
                AccountName = account.Name,
                ClosingDate = session.ClosingDate.Date,
                session.IsBackdatedWorkingDay,
                session.OpeningBalance,
                session.OpeningCash,
                session.OpeningVisa,
                session.OpeningInstaPay,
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
                .FirstOrDefaultAsync(c => c.Id == dto.SessionId.Value
                    && c.BranchId == branchId
                    && c.Status == CashDrawerStatus.Open
                    && !c.IsDeleted);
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

        var localToday = await _clock.GetLocalTodayAsync(branchId);
        var (fromDate, toDate) = await ResolveSessionWindowUtcAsync(branchId, session, localToday);
        var (effectiveBusinessUtc, _, _, _) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId);

        var openingCash = session.OpeningCash != 0 || session.OpeningVisa != 0 || session.OpeningInstaPay != 0
            ? session.OpeningCash : session.OpeningBalance;
        var openingVisa = session.OpeningVisa;
        var openingInstaPay = session.OpeningInstaPay;

        var m = await CalculateChannelMovementsAsync(branchId, fromDate, toDate);

        var expectedCash = openingCash + m.CashIn - m.CashOut;
        var expectedVisa = openingVisa + m.VisaIn - m.VisaOut;
        var expectedInstaPay = openingInstaPay + m.InstaPayIn - m.InstaPayOut;

        var diffCash = dto.ActualCash - expectedCash;
        var diffVisa = dto.ActualVisa - expectedVisa;
        var diffInstaPay = dto.ActualInstaPay - expectedInstaPay;

        var totalOpening = openingCash + openingVisa + openingInstaPay;
        var totalDayIncome = m.CashIn + m.VisaIn + m.InstaPayIn;
        var totalDayOutflow = m.CashOut + m.VisaOut + m.InstaPayOut;
        var totalDayNet = totalDayIncome - totalDayOutflow;
        var totalExpectedAll = expectedCash + expectedVisa + expectedInstaPay;
        var totalActualAll = dto.ActualCash + dto.ActualVisa + dto.ActualInstaPay;
        var totalDiffAll = diffCash + diffVisa + diffInstaPay;

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId);
        var branchName = branch?.Name ?? "الفرع الرئيسي";

        var reportObject = new
        {
            ShiftId = session.Id,
            BranchId = branchId,
            BranchName = branchName,
            OpenedAt = session.OpenedAt,
            ClosedAt = toDate,
            OpenedByUserName = session.OpenedByUserName ?? userName,
            ClosedByUserName = userName,
            ClosingNotes = dto.Notes,
            Channels = new
            {
                Cash = new { Opening = openingCash, Inflow = m.CashIn, Outflow = m.CashOut, Expected = expectedCash, Actual = dto.ActualCash, Difference = diffCash },
                Visa = new { Opening = openingVisa, Inflow = m.VisaIn, Outflow = m.VisaOut, Expected = expectedVisa, Actual = dto.ActualVisa, Difference = diffVisa },
                InstaPay = new { Opening = openingInstaPay, Inflow = m.InstaPayIn, Outflow = m.InstaPayOut, Expected = expectedInstaPay, Actual = dto.ActualInstaPay, Difference = diffInstaPay }
            },
            Totals = new
            {
                TotalOpening = totalOpening,
                TotalIncome = totalDayIncome,
                TotalOutflow = totalDayOutflow,
                TotalNet = totalDayNet,
                TotalExpected = totalExpectedAll,
                TotalActual = totalActualAll,
                TotalDifference = totalDiffAll
            },
            Breakdown = m.Details
        };

        var reportJson = JsonSerializer.Serialize(reportObject);

        session.Status = CashDrawerStatus.Closed;
        session.OpeningBalance = totalOpening;
        session.OpeningCash = openingCash;
        session.OpeningVisa = openingVisa;
        session.OpeningInstaPay = openingInstaPay;

        session.TotalCashIn = m.CashIn;
        session.TotalCashOut = m.CashOut;
        session.ExpectedCash = expectedCash;
        session.ActualCash = dto.ActualCash;
        session.Difference = diffCash;

        session.TotalVisaIn = m.VisaIn;
        session.TotalVisaOut = m.VisaOut;
        session.ExpectedVisa = expectedVisa;
        session.ActualVisa = dto.ActualVisa;
        session.DifferenceVisa = diffVisa;

        session.TotalInstaPayIn = m.InstaPayIn;
        session.TotalInstaPayOut = m.InstaPayOut;
        session.ExpectedInstaPay = expectedInstaPay;
        session.ActualInstaPay = dto.ActualInstaPay;
        session.DifferenceInstaPay = diffInstaPay;

        session.TotalDayIncome = totalDayIncome;
        session.TotalDayOutflow = totalDayOutflow;
        session.TotalDayNet = totalDayNet;
        session.ReportJson = reportJson;

        session.ClosedAt = _clock.UtcNow;
        session.ClosedByUserId = userId;
        session.ClosedByUserName = userName;
        session.ClosingNotes = dto.Notes;
        session.IsSettled = true;
        session.IsBackdatedWorkingDay = false;
        session.LastUpdate = _clock.UtcNow;

        // A historical drawer is a reporting/reconciliation record. Never let
        // its counted balance overwrite live account balances from today.
        if (session.ClosingDate.Date >= localToday)
        {
        var cashAccount = session.Account ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == session.AccountId);
        if (cashAccount != null && diffCash != 0)
        {
            var adjTx = new FinancialTransaction
            {
                BranchId = branchId,
                AccountId = cashAccount.Id,
                TransactionType = FinancialTransactionType.Adjustment,
                Amount = Math.Abs(diffCash),
                BalanceBefore = cashAccount.CurrentBalance,
                BalanceAfter = dto.ActualCash,
                TransactionDate = effectiveBusinessUtc,
                Reference = $"تسوية درج النقدية - {(diffCash > 0 ? "فائض / زيادة" : "عجز نقدي")}",
                Notes = dto.Notes ?? $"تسوية تقفيل وردية يوم {session.ClosingDate:yyyy-MM-dd}",
                UserName = userName,
                InsertDate = effectiveBusinessUtc
            };
            cashAccount.CurrentBalance = dto.ActualCash;
            cashAccount.LastUpdate = _clock.UtcNow;
            await _context.FinancialTransactions.AddAsync(adjTx);
        }

        var bankAccount = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.BankAccount && !a.IsDeleted);
        if (bankAccount != null && diffVisa != 0)
        {
            var adjTx = new FinancialTransaction
            {
                BranchId = branchId,
                AccountId = bankAccount.Id,
                TransactionType = FinancialTransactionType.Adjustment,
                Amount = Math.Abs(diffVisa),
                BalanceBefore = bankAccount.CurrentBalance,
                BalanceAfter = dto.ActualVisa,
                TransactionDate = effectiveBusinessUtc,
                Reference = $"تسوية جهاز الفيزا / البنك - {(diffVisa > 0 ? "فائض" : "عجز")}",
                Notes = dto.Notes ?? $"تسوية فيزا تقفيل وردية يوم {session.ClosingDate:yyyy-MM-dd}",
                UserName = userName,
                InsertDate = effectiveBusinessUtc
            };
            bankAccount.CurrentBalance = dto.ActualVisa;
            bankAccount.LastUpdate = _clock.UtcNow;
            await _context.FinancialTransactions.AddAsync(adjTx);
        }

        var instaPayAccount = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && (a.AccountType == FinancialAccountType.InstaPay || a.AccountType == FinancialAccountType.DigitalWallet) && !a.IsDeleted);
        if (instaPayAccount != null && diffInstaPay != 0)
        {
            var adjTx = new FinancialTransaction
            {
                BranchId = branchId,
                AccountId = instaPayAccount.Id,
                TransactionType = FinancialTransactionType.Adjustment,
                Amount = Math.Abs(diffInstaPay),
                BalanceBefore = instaPayAccount.CurrentBalance,
                BalanceAfter = dto.ActualInstaPay,
                TransactionDate = effectiveBusinessUtc,
                Reference = $"تسوية محفظة إنستاباي - {(diffInstaPay > 0 ? "فائض" : "عجز")}",
                Notes = dto.Notes ?? $"تسوية إنستاباي تقفيل وردية يوم {session.ClosingDate:yyyy-MM-dd}",
                UserName = userName,
                InsertDate = effectiveBusinessUtc
            };
            instaPayAccount.CurrentBalance = dto.ActualInstaPay;
            instaPayAccount.LastUpdate = _clock.UtcNow;
            await _context.FinancialTransactions.AddAsync(adjTx);
        }

        }

        _auditTrail.Record(
            branchId,
            "CashDrawer.Closed",
            dto.Notes,
            new { status = CashDrawerStatus.Open.ToString(), session.ExpectedCash },
            new { status = CashDrawerStatus.Closed.ToString(), dto.ActualCash, session.Difference },
            null,
            userId?.ToString(),
            userName,
            HttpContext.Connection.RemoteIpAddress?.ToString());
        await _context.SaveChangesAsync();
        _operations.Invalidate(branchId);

        var message = totalDiffAll == 0
            ? "تم تقفيل درج النقدية والحسابات وإنهاء يوم العمل بنجاح! كافة الأرصدة مطابقة تماماً."
            : $"تم تقفيل درج النقدية وإنهاء يوم العمل بنجاح. يوجد فرق إجمالي {(totalDiffAll > 0 ? "فائض" : "عجز")} بمقدار {Math.Abs(totalDiffAll):N2} ج.م وتمت تسويته.";

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = Contracts.enums.ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = message,
            SingleObject = new
            {
                session.Id,
                OpeningCash = openingCash,
                OpeningVisa = openingVisa,
                OpeningInstaPay = openingInstaPay,
                TotalOpening = totalOpening,

                TotalCashIn = m.CashIn,
                TotalCashOut = m.CashOut,
                ExpectedCash = expectedCash,
                ActualCash = dto.ActualCash,
                DifferenceCash = diffCash,

                TotalVisaIn = m.VisaIn,
                TotalVisaOut = m.VisaOut,
                ExpectedVisa = expectedVisa,
                ActualVisa = dto.ActualVisa,
                DifferenceVisa = diffVisa,

                TotalInstaPayIn = m.InstaPayIn,
                TotalInstaPayOut = m.InstaPayOut,
                ExpectedInstaPay = expectedInstaPay,
                ActualInstaPay = dto.ActualInstaPay,
                DifferenceInstaPay = diffInstaPay,

                TotalDayIncome = totalDayIncome,
                TotalDayOutflow = totalDayOutflow,
                TotalDayNet = totalDayNet,
                TotalExpectedAll = totalExpectedAll,
                TotalActualAll = totalActualAll,
                TotalDifference = totalDiffAll,

                session.ClosedAt,
                session.ClosedByUserName,
                Report = reportObject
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
            .OrderByDescending(c => c.ClosingDate)
            .ThenByDescending(c => c.OpenedAt)
            .Take(60)
            .Select(c => new CashDrawerSessionDto
            {
                Id = c.Id,
                AccountId = c.AccountId,
                AccountName = c.Account != null ? c.Account.Name : "درج الكاش",
                ClosingDate = c.ClosingDate,
                IsBackdatedWorkingDay = c.IsBackdatedWorkingDay,
                Status = c.Status,
                OpenedAt = c.OpenedAt,
                OpenedByUserName = c.OpenedByUserName,
                OpeningBalance = c.OpeningBalance,
                TotalCashIn = c.TotalCashIn,
                TotalCashOut = c.TotalCashOut,
                ExpectedCash = c.ExpectedCash,
                ActualCash = c.ActualCash,
                Difference = c.Difference,

                OpeningCash = c.OpeningCash != 0 || c.OpeningVisa != 0 || c.OpeningInstaPay != 0 ? c.OpeningCash : c.OpeningBalance,
                OpeningVisa = c.OpeningVisa,
                OpeningInstaPay = c.OpeningInstaPay,

                TotalVisaIn = c.TotalVisaIn,
                TotalVisaOut = c.TotalVisaOut,
                ExpectedVisa = c.ExpectedVisa,
                ActualVisa = c.ActualVisa,
                DifferenceVisa = c.DifferenceVisa,

                TotalInstaPayIn = c.TotalInstaPayIn,
                TotalInstaPayOut = c.TotalInstaPayOut,
                ExpectedInstaPay = c.ExpectedInstaPay,
                ActualInstaPay = c.ActualInstaPay,
                DifferenceInstaPay = c.DifferenceInstaPay,

                TotalDayIncome = c.TotalDayIncome,
                TotalDayOutflow = c.TotalDayOutflow,
                TotalDayNet = c.TotalDayNet,
                TotalExpectedAll = c.ExpectedCash + c.ExpectedVisa + c.ExpectedInstaPay,
                ReportJson = c.ReportJson,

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

    [HttpGet("cash-drawer/report/{id}")]
    public async Task<IActionResult> GetCashDrawerReport(int id)
    {
        var branchId = GetCurrentBranchId();
        var session = await _context.DailyClosings
            .Include(c => c.Account)
            .FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);

        if (session == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "جلسة تقفيل الدرج غير موجودة."
            });
        }

        if (!string.IsNullOrEmpty(session.ReportJson))
        {
            try
            {
                var report = JsonSerializer.Deserialize<object>(session.ReportJson);
                return Ok(new SingleObjectResponseModel<object>
                {
                    IsDone = true,
                    ReturnMessage = "تم جلب تقرير التقفيل اليومي بنجاح",
                    SingleObject = report
                });
            }
            catch { }
        }

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId);
        var branchName = branch?.Name ?? "الفرع الرئيسي";
        var openingCash = session.OpeningCash != 0 || session.OpeningVisa != 0 || session.OpeningInstaPay != 0
            ? session.OpeningCash : session.OpeningBalance;

        var fallbackReport = new
        {
            ShiftId = session.Id,
            BranchId = branchId,
            BranchName = branchName,
            OpenedAt = session.OpenedAt,
            ClosedAt = session.ClosedAt ?? _clock.UtcNow,
            OpenedByUserName = session.OpenedByUserName ?? "المسؤول",
            ClosedByUserName = session.ClosedByUserName ?? "المسؤول",
            ClosingNotes = session.ClosingNotes,
            Channels = new
            {
                Cash = new { Opening = openingCash, Inflow = session.TotalCashIn, Outflow = session.TotalCashOut, Expected = session.ExpectedCash, Actual = session.ActualCash, Difference = session.Difference },
                Visa = new { Opening = session.OpeningVisa, Inflow = session.TotalVisaIn, Outflow = session.TotalVisaOut, Expected = session.ExpectedVisa, Actual = session.ActualVisa, Difference = session.DifferenceVisa },
                InstaPay = new { Opening = session.OpeningInstaPay, Inflow = session.TotalInstaPayIn, Outflow = session.TotalInstaPayOut, Expected = session.ExpectedInstaPay, Actual = session.ActualInstaPay, Difference = session.DifferenceInstaPay }
            },
            Totals = new
            {
                TotalOpening = session.OpeningBalance,
                TotalIncome = session.TotalDayIncome,
                TotalOutflow = session.TotalDayOutflow,
                TotalNet = session.TotalDayNet,
                TotalExpected = session.ExpectedCash + session.ExpectedVisa + session.ExpectedInstaPay,
                TotalActual = session.ActualCash + session.ActualVisa + session.ActualInstaPay,
                TotalDifference = session.Difference + session.DifferenceVisa + session.DifferenceInstaPay
            }
        };

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تقرير التقفيل اليومي بنجاح",
            SingleObject = fallbackReport
        });
    }

    [HttpGet("opening-balances/status")]
    public async Task<IActionResult> GetOpeningBalancesStatus()
    {
        var branchId = GetCurrentBranchId();
        var clients = await _context.Clients
            .Where(c => c.BranchId == branchId && !c.IsDeleted)
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.Phone, c.CurrentBalance, c.OpeningBalance, c.IsOpeningBalanceLocked })
            .ToListAsync();

        var suppliers = await _context.Suppliers
            .Where(s => s.BranchId == branchId && !s.IsDeleted)
            .OrderBy(s => s.CompanyName)
            .Select(s => new { s.Id, Name = s.CompanyName, s.Phone, s.CurrentBalance, s.OpeningBalance, s.IsOpeningBalanceLocked })
            .ToListAsync();

        var accounts = await _context.FinancialAccounts
            .Where(a => a.BranchId == branchId && !a.IsDeleted)
            .OrderBy(a => a.Name)
            .Select(a => new { a.Id, a.Name, a.AccountType, a.CurrentBalance, a.OpeningBalance, a.IsOpeningBalanceLocked })
            .ToListAsync();

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            SingleObject = new { Clients = clients, Suppliers = suppliers, Accounts = accounts }
        });
    }

    [HttpPost("opening-balance")]
    [PostingGate]
    [Authorize(Roles = "SuperAdmin,Admin,Manager")]
    public async Task<IActionResult> SetOneTimeOpeningBalance([FromBody] SetOpeningBalanceDto dto)
    {
        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "Admin";
        var type = (dto.EntityType ?? "").Trim().ToLowerInvariant();

        if (type == "client")
        {
            var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == dto.EntityId && c.BranchId == branchId && !c.IsDeleted);
            if (client == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });
            if (client.IsOpeningBalanceLocked)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تم تسجيل وقفل الرصيد الافتتاحي لهذا العميل مسبقاً ولا يمكن تعديله." });

            client.OpeningBalance = dto.Amount;
            client.CurrentBalance += dto.Amount;
            client.IsOpeningBalanceLocked = true;
        }
        else if (type == "supplier")
        {
            var supplier = await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == dto.EntityId && s.BranchId == branchId && !s.IsDeleted);
            if (supplier == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد غير موجود." });
            if (supplier.IsOpeningBalanceLocked)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تم تسجيل وقفل الرصيد الافتتاحي لهذا المورد مسبقاً ولا يمكن تعديله." });

            supplier.OpeningBalance = dto.Amount;
            supplier.CurrentBalance += dto.Amount;
            supplier.IsOpeningBalanceLocked = true;
        }
        else if (type == "account")
        {
            var account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.EntityId && a.BranchId == branchId && !a.IsDeleted);
            if (account == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحساب المالي غير موجود." });
            if (account.IsOpeningBalanceLocked)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تم تسجيل وقفل الرصيد الافتتاحي لهذا الحساب مسبقاً ولا يمكن تعديله." });

            decimal before = account.CurrentBalance;
            account.OpeningBalance = dto.Amount;
            account.CurrentBalance += dto.Amount;
            account.IsOpeningBalanceLocked = true;

            await _context.FinancialTransactions.AddAsync(new FinancialTransaction
            {
                BranchId = branchId,
                AccountId = account.Id,
                TransactionType = FinancialTransactionType.Adjustment,
                Amount = dto.Amount,
                BalanceBefore = before,
                BalanceAfter = account.CurrentBalance,
                TransactionDate = _clock.UtcNow,
                Reference = "OPENING-BALANCE",
                Notes = string.IsNullOrWhiteSpace(dto.Notes) ? "رصيد افتتاحي لمرة واحدة" : dto.Notes,
                UserName = userName,
                InsertDate = _clock.UtcNow
            });
        }
        else
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "نوع الكيان غير صالح (client/supplier/account)." });
        }

        await _context.PlatformAuditLogs.AddAsync(new PlatformAuditLog
        {
            Action = $"SetOpeningBalance:{type}:{dto.EntityId}",
            BranchId = branchId,
            Reason = userName,
            Details = $"OpeningBalance={dto.Amount:0.##}; Locked=true; Notes={dto.Notes}",
            Timestamp = _clock.UtcNow
        });

        await _context.SaveChangesAsync();
        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم تسجيل الرصيد الافتتاحي وقفله نهائياً بنجاح." });
    }

    private int GetCurrentBranchId()
    {
        if (HttpContext.Request.Query.TryGetValue("branchId", out var qVal) && int.TryParse(qVal, out var qId) && qId > 0)
            return qId;

        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            return _context.CurrentBranchId.Value;

        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }
}

public class AccountDepositDto
{
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}
