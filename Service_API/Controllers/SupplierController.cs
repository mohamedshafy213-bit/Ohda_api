using Contracts.DTOs.Supplier;
using Contracts.enums;
using Contracts.interfaces.Repository;
using Contracts.Interfaces.Services;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.BaseControllers;
using Service_API.Filters;
using Service_API.Services;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class SupplierController : BaseController<Supplier, SupplierDto, SupplierCreateDto, SupplierUpdateDto>
{
    private readonly RepositoryContext _context;
    private readonly IBranchClock _clock;

    public SupplierController(IRepositoryWrapper repositoryWrapper, RepositoryContext context, IBranchClock? clock = null)
    {
        _repository = repositoryWrapper.Suppliers;
        _context = context;
        _clock = clock ?? new BranchClock(context);
    }

    private int GetUserBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            return _context.CurrentBranchId.Value;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }

    [HttpGet]
    public override async Task<IActionResult> GetAll([FromQuery] int? pageNumber = null, [FromQuery] int? pageSize = null)
    {
        var branchId = GetUserBranchId();
        var suppliers = await _context.Suppliers
            .Where(s => s.BranchId == branchId && !s.IsDeleted)
            .OrderBy(s => s.CompanyName)
            .Select(s => new SupplierDto
            {
                Id = s.Id,
                CompanyName = s.CompanyName,
                ContactName = s.ContactName,
                Phone = s.Phone,
                Email = s.Email,
                TaxNumber = s.TaxNumber,
                Address = s.Address,
                Notes = s.Notes,
                CurrentBalance = s.CurrentBalance
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<SupplierDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Suppliers loaded successfully",
            Objects = suppliers,
            TotalCount = suppliers.Count
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var branchId = GetUserBranchId();
        var s = await _context.Suppliers
            .FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branchId && !x.IsDeleted);

        if (s == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد غير موجود." });

        var dto = new SupplierDto
        {
            Id = s.Id,
            CompanyName = s.CompanyName,
            ContactName = s.ContactName,
            Phone = s.Phone,
            Email = s.Email,
            TaxNumber = s.TaxNumber,
            Address = s.Address,
            Notes = s.Notes,
            CurrentBalance = s.CurrentBalance
        };

        return Ok(new SingleObjectResponseModel<SupplierDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Supplier retrieved successfully",
            SingleObject = dto
        });
    }

    [HttpPost]
    public override async Task<IActionResult> Create([FromBody] SupplierCreateDto createDto)
    {
        if (!string.IsNullOrWhiteSpace(createDto.Phone))
        {
            var p = createDto.Phone.Trim();
            var checkDigits = p.StartsWith("+") ? p[1..] : p;
            if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
        }
        return await base.Create(createDto);
    }

    [HttpPut("{id}")]
    public override async Task<IActionResult> Update([FromRoute] string id, [FromBody] SupplierUpdateDto updateDto)
    {
        if (!string.IsNullOrWhiteSpace(updateDto.Phone))
        {
            var p = updateDto.Phone.Trim();
            var checkDigits = p.StartsWith("+") ? p[1..] : p;
            if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
        }
        return await base.Update(id, updateDto);
    }

    [HttpGet("{id}/statement")]
    public async Task<IActionResult> GetStatement(int id)
    {
        var branchId = GetUserBranchId();
        var supplier = await _context.Suppliers
            .FirstOrDefaultAsync(s => s.Id == id && s.BranchId == branchId && !s.IsDeleted);

        if (supplier == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد غير موجود." });

        var statement = new List<SupplierStatementItemDto>();

        // 1. Purchases
        var purchases = await _context.Purchases
            .Where(p => p.SupplierId == id && p.BranchId == branchId && !p.IsDeleted)
            .OrderBy(p => p.PurchaseDate)
            .ToListAsync();

        foreach (var p in purchases)
        {
            statement.Add(new SupplierStatementItemDto
            {
                Date = p.PurchaseDate,
                Type = "فاتورة مشتريات وتوريد",
                Reference = $"فاتورة شراء #{p.InvoiceNumber}",
                Debit = p.PaidAmount,      // المدفوع عند الشراء
                Credit = p.TotalAmount,    // إجمالي قيمة الفاتورة (مستحق للمورد)
                Notes = p.Notes
            });
        }

        // 2. Direct Supplier Payments
        var payments = await _context.SupplierPayments
            .Where(p => p.SupplierId == id && p.BranchId == branchId && !p.IsDeleted)
            .OrderBy(p => p.PaymentDate)
            .ToListAsync();

        foreach (var p in payments)
        {
            statement.Add(new SupplierStatementItemDto
            {
                Date = p.PaymentDate,
                Type = "سداد دفعة للمورد",
                Reference = p.Reference ?? $"سند صرف #{p.Id}",
                Debit = p.Amount,   // خفض في المديونية
                Credit = 0,
                Notes = p.Notes
            });
        }

        // 3. Supplier Returns (merchandise returned to supplier)
        var returns = await _context.ProductReturns
            .Where(r => r.SupplierId == id && r.ReturnType == ProductReturnType.SupplierReturn && r.BranchId == branchId && !r.IsDeleted)
            .OrderBy(r => r.ReturnDate)
            .ToListAsync();

        foreach (var r in returns)
        {
            statement.Add(new SupplierStatementItemDto
            {
                Date = r.ReturnDate,
                Type = "مرتجع بضاعة لمورد",
                Reference = $"إشعار مرتجع #{r.ReturnNumber}",
                Debit = r.TotalAmount, // خفض في المديونية
                Credit = 0,
                Notes = r.Reason
            });
        }

        // Order chronologically and calculate running balance
        var ordered = statement.OrderBy(s => s.Date).ToList();
        decimal runningBalance = 0;
        foreach (var s in ordered)
        {
            // Credit increases what we owe the supplier, Debit decreases it
            runningBalance += (s.Credit - s.Debit);
            s.BalanceAfter = runningBalance;
        }

        return Ok(new ListOfObjectsResponseModel<SupplierStatementItemDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Statement loaded successfully",
            Objects = ordered,
            TotalCount = ordered.Count
        });
    }

    [HttpPost("record-payment")]
    [PostingGate]
    public async Task<IActionResult> RecordPayment([FromBody] SupplierPaymentCreateDto dto)
    {
        if (dto.SupplierId <= 0 || dto.Amount <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى تحديد المورد وقيمة السداد الصالحة." });

        var branchId = GetUserBranchId();
        var currentUserName = User.Identity?.Name ?? "Admin";

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var supplier = await _context.Suppliers
                .FirstOrDefaultAsync(s => s.Id == dto.SupplierId && s.BranchId == branchId && !s.IsDeleted);

            if (supplier == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد غير موجود." });

            // 1. Decrease what we owe the supplier
            supplier.CurrentBalance -= dto.Amount;

            // 2. Create SupplierPayment and deduct money from Accounts (supporting Splits)
            var supplierSplits = (dto.Splits != null && dto.Splits.Any(s => s.Amount > 0))
                ? dto.Splits.Where(s => s.Amount > 0).ToList()
                : new List<Contracts.DTOs.Finance.PaymentSplitDto>
                {
                    new Contracts.DTOs.Finance.PaymentSplitDto
                    {
                        Method = dto.PaymentMethod,
                        Amount = dto.Amount,
                        FinancialAccountId = dto.FinancialAccountId
                    }
                };

            var activeDrawer = await _context.DailyClosings
                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
            var (effectiveBusinessUtc, _, _, _) =
                await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId);

            foreach (var split in supplierSplits)
            {
                var payment = new SupplierPayment
                {
                    BranchId = branchId,
                    SupplierId = supplier.Id,
                    Amount = split.Amount,
                    PaymentMethod = split.Method,
                    FinancialAccountId = split.FinancialAccountId,
                    Reference = dto.Reference ?? split.Reference ?? $"سند صرف دفعة مورد",
                    Notes = dto.Notes,
                    CreatedByUserName = currentUserName,
                    PaymentDate = effectiveBusinessUtc,
                    InsertDate = DateTime.UtcNow
                };
                await _context.SupplierPayments.AddAsync(payment);

                FinancialAccount? account = null;
                if (split.FinancialAccountId.HasValue && split.FinancialAccountId.Value > 0)
                {
                    account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == split.FinancialAccountId.Value && a.BranchId == branchId);
                }
                if (account == null)
                {
                    var targetAccountType = (split.Method == PaymentMethod.BankTransfer || split.Method == PaymentMethod.Card)
                        ? FinancialAccountType.BankAccount
                        : (split.Method == PaymentMethod.InstaPay
                            ? FinancialAccountType.InstaPay
                            : FinancialAccountType.CashBox);

                    account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetAccountType && a.IsActive && !a.IsDeleted)
                        ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive);
                }

                if (account != null)
                {
                    if (account.AccountType == FinancialAccountType.CashBox && account.CurrentBalance < split.Amount)
                    {
                        return BadRequest(new SingleObjectResponseModel
                        {
                            IsDone = false,
                            ReturnMessage = $"رصيد درج الكاش والخزينة غير كافٍ لسداد هذا المبلغ للمورد. الرصيد المتاح: {account.CurrentBalance:N2} ج.م والمطلوب: {split.Amount:N2} ج.م"
                        });
                    }

                    var balanceBefore = account.CurrentBalance;
                    account.CurrentBalance -= split.Amount;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = branchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Expense,
                        Amount = split.Amount,
                        BalanceBefore = balanceBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = effectiveBusinessUtc,
                        Reference = $"سداد للمورد: {supplier.CompanyName}",
                        Notes = dto.Notes ?? $"سند صرف دفعة لحساب المورد ({split.Method})",
                        UserName = currentUserName,
                        InsertDate = DateTime.UtcNow
                    };
                    await _context.FinancialTransactions.AddAsync(finTx);
                }

                if (split.Method == PaymentMethod.Cash && activeDrawer != null)
                {
                    activeDrawer.TotalCashOut += split.Amount;
                    activeDrawer.ExpectedCash -= split.Amount;
                    activeDrawer.LastUpdate = DateTime.UtcNow;
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new SingleObjectResponseModel<object>
            {
                ErrorCode = ErrorCatalog.noError,
                IsDone = true,
                ReturnMessage = $"تم تسجيل سداد {dto.Amount:N2} ج.م للمورد بنجاح. رصيد المورد المتبقي: {supplier.CurrentBalance:N2} ج.م",
                SingleObject = new { supplier.Id, supplier.CurrentBalance }
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.DataBaseFauiler,
                IsDone = false,
                ReturnMessage = $"فشل تسجيل السداد: {ex.Message}"
            });
        }
    }

    [HttpDelete("{id}")]
    public override async Task<IActionResult> Delete([FromRoute] string id)
    {
        if (!int.TryParse(id, out var supplierId))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "معرف المورد غير صالح." });

        var existingSupplier = await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId);
        if (existingSupplier == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد غير موجود." });

        var linkedProductsCount = await _context.Products.CountAsync(p => p.SupplierId == supplierId && !p.IsDeleted);
        var linkedPurchasesCount = await _context.Purchases.CountAsync(p => p.SupplierId == supplierId && !p.IsDeleted);

        if (linkedProductsCount > 0 || linkedPurchasesCount > 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"لا يمكن حذف هذا المورد لوجود ({linkedProductsCount}) أصناف و ({linkedPurchasesCount}) فواتير شراء مرتبطة به. يرجى تسوية الحسابات أولاً."
            });
        }

        return await base.Delete(id);
    }
}
