using Contracts.DTOs.Expense;
using Contracts.Interfaces.Services;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.Filters;
using Service_API.Services;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ExpenseController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IWebHostEnvironment _env;
    private readonly IBranchClock _clock;

    public ExpenseController(RepositoryContext context, IWebHostEnvironment env, IBranchClock? clock = null)
    {
        _context = context;
        _env = env;
        _clock = clock ?? new BranchClock(context);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] ExpenseType? type = null,
        [FromQuery] int? month = null,
        [FromQuery] int? year = null)
    {
        var query = _context.Expenses
            .Include(e => e.Supplier)
            .Include(e => e.Product)
            .Where(e => !e.IsDeleted);

        if (type.HasValue)
        {
            query = query.Where(e => e.ExpenseType == type.Value);
        }

        if (month.HasValue && year.HasValue)
        {
            query = query.Where(e => e.ExpenseDate.Month == month.Value && e.ExpenseDate.Year == year.Value);
        }
        else if (year.HasValue)
        {
            query = query.Where(e => e.ExpenseDate.Year == year.Value);
        }

        var entities = await query
            .OrderByDescending(e => e.ExpenseDate)
            .ToListAsync();

        var list = entities
            .Select(MapToDto)
            .ToList();

        return Ok(new ListOfObjectsResponseModel<ExpenseDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب المصروفات بنجاح",
            Objects = list
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById([FromRoute] int id)
    {
        var expense = await _context.Expenses
            .Include(e => e.Supplier)
            .Include(e => e.Product)
            .FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);

        if (expense == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المصروف غير موجود." });

        return Ok(new SingleObjectResponseModel<ExpenseDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات المصروف بنجاح",
            SingleObject = MapToDto(expense)
        });
    }

    [HttpPost]
    [PostingGate]
    public async Task<IActionResult> Create([FromBody] ExpenseCreateDto dto)
    {
        if (dto.Amount <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "قيمة المصروف يجب أن تكون أكبر من صفر." });

        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        string? supplierName = dto.SupplierName;
        if (dto.SupplierId.HasValue && string.IsNullOrWhiteSpace(supplierName))
        {
            var s = await _context.Suppliers.FirstOrDefaultAsync(x => x.Id == dto.SupplierId.Value);
            supplierName = s?.CompanyName;
        }

        var branchId = GetCurrentBranchId();
        var (effectiveBusinessUtc, _, _, activeDrawer) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId);
        var expDate = dto.ExpenseDate ?? effectiveBusinessUtc;

        var isMonthLocked = await _context.MonthClosings.AnyAsync(c => c.BranchId == branchId && !c.IsDeleted && c.IsLocked && c.Month == expDate.Month && c.Year == expDate.Year);
        if (isMonthLocked)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"لا يمكن تسجيل مصروف في شهر {expDate.Month}/{expDate.Year} لأنه مغلق ومعتمد." });

        var expense = new Expense
        {
            BranchId = branchId,
            ExpenseType = dto.ExpenseType,
            Amount = dto.Amount,
            ExpenseDate = expDate.Kind == DateTimeKind.Utc ? expDate : DateTime.SpecifyKind(expDate, DateTimeKind.Utc),
            PaymentMethod = dto.PaymentMethod,
            SupplierId = dto.SupplierId,
            SupplierName = supplierName,
            InvoiceNumber = dto.InvoiceNumber,
            Notes = dto.Notes,
            ReceiptAttachmentPath = dto.ReceiptAttachmentPath,
            IsRecurring = dto.IsRecurring,
            UserId = userId,
            UserName = userName,
            InsertDate = effectiveBusinessUtc
        };

        await _context.Expenses.AddAsync(expense);

        // Deduct from FinancialAccount & record FinancialTransaction
        if (dto.Amount > 0)
        {
            var expenseSplits = (dto.Splits != null && dto.Splits.Any(s => s.Amount > 0))
                ? dto.Splits.Where(s => s.Amount > 0).ToList()
                : new List<Contracts.DTOs.Finance.PaymentSplitDto>
                {
                    new Contracts.DTOs.Finance.PaymentSplitDto
                    {
                        Method = dto.PaymentMethod,
                        Amount = dto.Amount
                    }
                };

            foreach (var split in expenseSplits)
            {
                var targetAccountType = (split.Method == PaymentMethod.BankTransfer || split.Method == PaymentMethod.Card)
                    ? FinancialAccountType.BankAccount
                    : (split.Method == PaymentMethod.InstaPay)
                        ? FinancialAccountType.InstaPay
                        : FinancialAccountType.CashBox;

                var account = await PaymentAccountResolver.ResolveAsync(_context, branchId, split.Method);

                if (account != null)
                {
                    if (account.AccountType == FinancialAccountType.CashBox && account.CurrentBalance < split.Amount)
                    {
                        return BadRequest(new SingleObjectResponseModel
                        {
                            IsDone = false,
                            ReturnMessage = $"رصيد درج الكاش والخزينة غير كافٍ لصرف هذا المصروف. الرصيد الحالي: {account.CurrentBalance:N2} ج.م والمطلوب صرفه: {split.Amount:N2} ج.م"
                        });
                    }

                    var balBefore = account.CurrentBalance;
                    account.CurrentBalance -= split.Amount;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = branchId,
                        AccountId = account.Id,
                        Expense = expense,
                        TransactionType = FinancialTransactionType.Expense,
                        Amount = split.Amount,
                        BalanceBefore = balBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = expense.ExpenseDate,
                        Reference = $"تسجيل مصروف: {dto.InvoiceNumber ?? dto.Notes ?? dto.ExpenseType.ToString()}",
                        Notes = $"طريقة الدفع: {split.Method}",
                        UserName = userName,
                        InsertDate = effectiveBusinessUtc
                    };
                    await _context.FinancialTransactions.AddAsync(finTx);
                }

                // Update active cash drawer if payment was Cash
                if ((split.Method == PaymentMethod.Cash || targetAccountType == FinancialAccountType.CashBox) && activeDrawer != null)
                {
                    activeDrawer.TotalCashOut += split.Amount;
                    activeDrawer.ExpectedCash -= split.Amount;
                    activeDrawer.LastUpdate = DateTime.UtcNow;
                }
            }
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<ExpenseDto>
        {
            IsDone = true,
            ReturnMessage = "تم تسجيل المصروف بنجاح.",
            SingleObject = MapToDto(expense)
        });
    }

    [HttpPost("purchase")]
    public Task<IActionResult> RecordSupplierPurchase([FromBody] SupplierPurchaseCreateDto dto)
    {
        return Task.FromResult<IActionResult>(BadRequest(new SingleObjectResponseModel
        {
            IsDone = false,
            ReturnMessage = "تم إيقاف التوريد المختصر من المصروفات. يرجى تسجيل المشتريات حصراً من شاشة (المشتريات وتوريد البضاعة) لضمان إنشاء الدفعات وتحديث المخزون بشكل سليم."
        }));
    }

    [HttpPost("upload-receipt")]
    public async Task<IActionResult> UploadReceipt(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى اختيار ملف صالح." });

        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp", ".pdf" };
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!allowedExtensions.Contains(ext))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "صيغة الملف غير مدعومة. المسموح: JPG, PNG, WEBP, PDF." });

        var uploadsFolder = Path.Combine(_env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), "uploads", "expenses");
        if (!Directory.Exists(uploadsFolder))
            Directory.CreateDirectory(uploadsFolder);

        var uniqueFileName = $"exp_{Guid.NewGuid():N}{ext}";
        var filePath = Path.Combine(uploadsFolder, uniqueFileName);

        using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        var relativeUrl = $"/uploads/expenses/{uniqueFileName}";
        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم رفع صورة الفاتورة بنجاح.",
            SingleObject = new { FileUrl = relativeUrl }
        });
    }

    // ==================== FIXED EXPENSES CRUD & MONTHLY RECORDING ====================

    [HttpGet("fixed-templates")]
    public async Task<IActionResult> GetFixedTemplates()
    {
        var branchId = GetCurrentBranchId();
        var list = await _context.FixedExpenseTemplates
            .Where(t => t.BranchId == branchId && !t.IsDeleted)
            .OrderBy(t => t.Name)
            .Select(t => new FixedExpenseTemplateDto
            {
                Id = t.Id,
                Name = t.Name,
                ExpenseType = t.ExpenseType,
                DefaultAmount = t.DefaultAmount,
                DefaultPaymentMethod = t.DefaultPaymentMethod,
                PayeeName = t.PayeeName,
                Notes = t.Notes,
                IsActive = t.IsActive
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<FixedExpenseTemplateDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بنود المصروفات الثابتة بنجاح",
            Objects = list
        });
    }

    [HttpPost("fixed-templates")]
    public async Task<IActionResult> CreateFixedTemplate([FromBody] FixedExpenseTemplateCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم المصروف الثابت مطلوب." });

        var branchId = GetCurrentBranchId();
        var template = new FixedExpenseTemplate
        {
            BranchId = branchId,
            Name = dto.Name.Trim(),
            ExpenseType = dto.ExpenseType,
            DefaultAmount = Math.Max(0, dto.DefaultAmount),
            DefaultPaymentMethod = dto.DefaultPaymentMethod,
            PayeeName = dto.PayeeName?.Trim(),
            Notes = dto.Notes?.Trim(),
            IsActive = dto.IsActive,
            InsertDate = DateTime.UtcNow
        };

        await _context.FixedExpenseTemplates.AddAsync(template);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<FixedExpenseTemplateDto>
        {
            IsDone = true,
            ReturnMessage = $"تم إضافة بند المصروف الثابت '{template.Name}' بنجاح.",
            SingleObject = new FixedExpenseTemplateDto
            {
                Id = template.Id,
                Name = template.Name,
                ExpenseType = template.ExpenseType,
                DefaultAmount = template.DefaultAmount,
                DefaultPaymentMethod = template.DefaultPaymentMethod,
                PayeeName = template.PayeeName,
                Notes = template.Notes,
                IsActive = template.IsActive
            }
        });
    }

    [HttpPut("fixed-templates/{id}")]
    public async Task<IActionResult> UpdateFixedTemplate([FromRoute] int id, [FromBody] FixedExpenseTemplateCreateDto dto)
    {
        var branchId = GetCurrentBranchId();
        var template = await _context.FixedExpenseTemplates.FirstOrDefaultAsync(t => t.Id == id && t.BranchId == branchId && !t.IsDeleted);
        if (template == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بند المصروف الثابت غير موجود." });

        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم المصروف الثابت مطلوب." });

        template.Name = dto.Name.Trim();
        template.ExpenseType = dto.ExpenseType;
        template.DefaultAmount = Math.Max(0, dto.DefaultAmount);
        template.DefaultPaymentMethod = dto.DefaultPaymentMethod;
        template.PayeeName = dto.PayeeName?.Trim();
        template.Notes = dto.Notes?.Trim();
        template.IsActive = dto.IsActive;
        template.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<FixedExpenseTemplateDto>
        {
            IsDone = true,
            ReturnMessage = "تم تحديث بند المصروف الثابت بنجاح.",
            SingleObject = new FixedExpenseTemplateDto
            {
                Id = template.Id,
                Name = template.Name,
                ExpenseType = template.ExpenseType,
                DefaultAmount = template.DefaultAmount,
                DefaultPaymentMethod = template.DefaultPaymentMethod,
                PayeeName = template.PayeeName,
                Notes = template.Notes,
                IsActive = template.IsActive
            }
        });
    }

    [HttpDelete("fixed-templates/{id}")]
    public async Task<IActionResult> DeleteFixedTemplate([FromRoute] int id)
    {
        var branchId = GetCurrentBranchId();
        var template = await _context.FixedExpenseTemplates.FirstOrDefaultAsync(t => t.Id == id && t.BranchId == branchId && !t.IsDeleted);
        if (template == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بند المصروف الثابت غير موجود." });

        template.IsDeleted = true;
        template.DeleteDate = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم حذف بند المصروف الثابت بنجاح." });
    }

    [HttpGet("fixed-monthly-status")]
    public async Task<IActionResult> GetFixedMonthlyStatus([FromQuery] int? month = null, [FromQuery] int? year = null)
    {
        var branchId = GetCurrentBranchId();
        var now = DateTime.UtcNow;
        int m = month ?? now.Month;
        int y = year ?? now.Year;

        var templates = await _context.FixedExpenseTemplates
            .Where(t => t.BranchId == branchId && !t.IsDeleted && t.IsActive)
            .OrderBy(t => t.Id)
            .ToListAsync();

        var monthExpenses = await _context.Expenses
            .Where(e => e.BranchId == branchId && !e.IsDeleted && e.FixedExpenseTemplateId.HasValue &&
                        ((e.BillingMonth == m && e.BillingYear == y) || (!e.BillingMonth.HasValue && e.ExpenseDate.Month == m && e.ExpenseDate.Year == y)))
            .ToListAsync();

        var result = templates.Select(t =>
        {
            var recorded = monthExpenses.FirstOrDefault(e => e.FixedExpenseTemplateId == t.Id);
            return new FixedExpenseMonthlyStatusDto
            {
                TemplateId = t.Id,
                Name = t.Name,
                ExpenseType = t.ExpenseType,
                ExpenseTypeText = t.ExpenseType switch
                {
                    ExpenseType.Water => "مياه",
                    ExpenseType.Electricity => "كهرباء",
                    ExpenseType.Rent => "إيجار",
                    ExpenseType.Internet => "إنترنت وهاتف",
                    ExpenseType.Maintenance => "صيانة دورية",
                    _ => "مصروف ثابت"
                },
                DefaultAmount = t.DefaultAmount,
                PayeeName = t.PayeeName,
                Month = m,
                Year = y,
                IsRecorded = recorded != null,
                ExpenseId = recorded?.Id,
                ActualAmount = recorded?.Amount ?? t.DefaultAmount,
                PaymentMethod = recorded?.PaymentMethod ?? t.DefaultPaymentMethod,
                ExpenseDate = recorded?.ExpenseDate,
                InvoiceNumber = recorded?.InvoiceNumber,
                ReceiptAttachmentPath = recorded?.ReceiptAttachmentPath,
                Notes = recorded?.Notes ?? t.Notes
            };
        }).ToList();

        return Ok(new ListOfObjectsResponseModel<FixedExpenseMonthlyStatusDto>
        {
            IsDone = true,
            ReturnMessage = $"حالة المصروفات الثابتة لشهر {m}/{y}",
            Objects = result
        });
    }

    [HttpPost("fixed-record-monthly")]
    public async Task<IActionResult> RecordMonthlyFixedExpense([FromBody] RecordMonthlyFixedExpenseDto dto)
    {
        if (dto.TemplateId <= 0 || dto.Month < 1 || dto.Month > 12 || dto.Year < 2000)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بيانات البند أو الشهر غير صالحة." });

        if (dto.Amount <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المبلغ الفعلي يجب أن يكون أكبر من صفر." });

        var branchId = GetCurrentBranchId();
        var isMonthLocked = await _context.MonthClosings.AnyAsync(c => c.BranchId == branchId && !c.IsDeleted && c.IsLocked && c.Month == dto.Month && c.Year == dto.Year);
        if (isMonthLocked)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"شهر {dto.Month}/{dto.Year} مغلق ومعتمد ولا يمكن تعديل مصروفاته." });

        var template = await _context.FixedExpenseTemplates.FirstOrDefaultAsync(t => t.Id == dto.TemplateId && t.BranchId == branchId && !t.IsDeleted);
        if (template == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بند المصروف الثابت غير موجود." });

        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        var existing = await _context.Expenses.FirstOrDefaultAsync(e =>
            e.BranchId == branchId && !e.IsDeleted &&
            e.FixedExpenseTemplateId == template.Id &&
            ((e.BillingMonth == dto.Month && e.BillingYear == dto.Year) ||
             (!e.BillingMonth.HasValue && e.ExpenseDate.Month == dto.Month && e.ExpenseDate.Year == dto.Year)));

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var targetAccountType = (dto.PaymentMethod == PaymentMethod.BankTransfer || dto.PaymentMethod == PaymentMethod.Card)
                ? FinancialAccountType.BankAccount
                : (dto.PaymentMethod == PaymentMethod.InstaPay)
                    ? FinancialAccountType.InstaPay
                    : FinancialAccountType.CashBox;

            var account = await PaymentAccountResolver.ResolveAsync(_context, branchId, dto.PaymentMethod);

            if (existing == null)
            {
                var expDate = dto.ExpenseDate ?? new DateTime(dto.Year, dto.Month, Math.Min(DateTime.UtcNow.Day, DateTime.DaysInMonth(dto.Year, dto.Month)), 12, 0, 0, DateTimeKind.Utc);
                existing = new Expense
                {
                    BranchId = branchId,
                    ExpenseType = template.ExpenseType,
                    Amount = dto.Amount,
                    ExpenseDate = expDate.Kind == DateTimeKind.Utc ? expDate : DateTime.SpecifyKind(expDate, DateTimeKind.Utc),
                    PaymentMethod = dto.PaymentMethod,
                    SupplierName = template.PayeeName,
                    InvoiceNumber = dto.InvoiceNumber ?? $"FIX-{dto.Year}{dto.Month:D2}-{template.Id}",
                    Notes = string.IsNullOrWhiteSpace(dto.Notes) ? $"{template.Name} (شهر {dto.Month}/{dto.Year})" : dto.Notes,
                    ReceiptAttachmentPath = dto.ReceiptAttachmentPath,
                    IsRecurring = true,
                    FixedExpenseTemplateId = template.Id,
                    BillingMonth = dto.Month,
                    BillingYear = dto.Year,
                    UserId = userId,
                    UserName = userName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.Expenses.AddAsync(existing);
                await _context.SaveChangesAsync();

                if (account != null)
                {
                    var balBefore = account.CurrentBalance;
                    account.CurrentBalance -= dto.Amount;
                    await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                    {
                        BranchId = branchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Expense,
                        Amount = dto.Amount,
                        BalanceBefore = balBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = DateTime.UtcNow,
                        Reference = $"مصروف ثابت: {template.Name} ({dto.Month}/{dto.Year})",
                        ExpenseId = existing.Id,
                        Notes = existing.Notes,
                        UserName = userName,
                        InsertDate = DateTime.UtcNow
                    });
                }

                if (dto.PaymentMethod == PaymentMethod.Cash || targetAccountType == FinancialAccountType.CashBox)
                {
                    var activeDrawer = await _context.DailyClosings.FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
                    if (activeDrawer != null)
                    {
                        activeDrawer.TotalCashOut += dto.Amount;
                        activeDrawer.ExpectedCash -= dto.Amount;
                        activeDrawer.LastUpdate = DateTime.UtcNow;
                    }
                }
            }
            else
            {
                // Adjust financial difference between old amount and new amount
                decimal diff = dto.Amount - existing.Amount;
                existing.Amount = dto.Amount;
                existing.PaymentMethod = dto.PaymentMethod;
                if (dto.ExpenseDate.HasValue) existing.ExpenseDate = dto.ExpenseDate.Value.Kind == DateTimeKind.Utc ? dto.ExpenseDate.Value : DateTime.SpecifyKind(dto.ExpenseDate.Value, DateTimeKind.Utc);
                if (!string.IsNullOrWhiteSpace(dto.InvoiceNumber)) existing.InvoiceNumber = dto.InvoiceNumber;
                if (!string.IsNullOrWhiteSpace(dto.Notes)) existing.Notes = dto.Notes;
                if (!string.IsNullOrWhiteSpace(dto.ReceiptAttachmentPath)) existing.ReceiptAttachmentPath = dto.ReceiptAttachmentPath;
                existing.BillingMonth = dto.Month;
                existing.BillingYear = dto.Year;
                existing.LastUpdate = DateTime.UtcNow;

                if (Math.Abs(diff) > 0.001m)
                {
                    if (account != null)
                    {
                        var balBefore = account.CurrentBalance;
                        account.CurrentBalance -= diff;
                        await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                        {
                            BranchId = branchId,
                            AccountId = account.Id,
                            TransactionType = diff > 0 ? FinancialTransactionType.Expense : FinancialTransactionType.Income,
                            Amount = Math.Abs(diff),
                            BalanceBefore = balBefore,
                            BalanceAfter = account.CurrentBalance,
                            TransactionDate = DateTime.UtcNow,
                            Reference = $"تعديل قيمة مصروف ثابت: {template.Name} ({dto.Month}/{dto.Year})",
                            ExpenseId = existing.Id,
                            Notes = $"فرق تعديل المبلغ الشهري ({(diff > 0 ? "+" : "")}{diff:0.00} ج.م)",
                            UserName = userName,
                            InsertDate = DateTime.UtcNow
                        });
                    }

                    if (dto.PaymentMethod == PaymentMethod.Cash || targetAccountType == FinancialAccountType.CashBox)
                    {
                        var activeDrawer = await _context.DailyClosings.FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
                        if (activeDrawer != null)
                        {
                            activeDrawer.TotalCashOut += diff;
                            activeDrawer.ExpectedCash -= diff;
                            activeDrawer.LastUpdate = DateTime.UtcNow;
                        }
                    }
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new SingleObjectResponseModel<ExpenseDto>
            {
                IsDone = true,
                ReturnMessage = $"تم حفظ وسداد '{template.Name}' لشهر {dto.Month}/{dto.Year} بمبلغ {dto.Amount:0.##} ج.م بنجاح.",
                SingleObject = MapToDto(existing)
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"فشل تسجيل المصروف الثابت: {ex.Message}" });
        }
    }

    [HttpGet("summary")]
    public async Task<IActionResult> GetMonthlySummary([FromQuery] int? month = null, [FromQuery] int? year = null)
    {
        int targetMonth = month ?? DateTime.UtcNow.Month;
        int targetYear = year ?? DateTime.UtcNow.Year;

        var expenses = await _context.Expenses
            .Where(e => !e.IsDeleted && e.ExpenseDate.Month == targetMonth && e.ExpenseDate.Year == targetYear)
            .ToListAsync();

        var summary = new MonthlyExpenseSummaryDto
        {
            TotalExpenses = expenses.Sum(e => e.Amount),
            WaterTotal = expenses.Where(e => e.ExpenseType == ExpenseType.Water).Sum(e => e.Amount),
            ElectricityTotal = expenses.Where(e => e.ExpenseType == ExpenseType.Electricity).Sum(e => e.Amount),
            RentTotal = expenses.Where(e => e.ExpenseType == ExpenseType.Rent).Sum(e => e.Amount),
            InternetTotal = expenses.Where(e => e.ExpenseType == ExpenseType.Internet).Sum(e => e.Amount),
            PurchasesTotal = expenses.Where(e => e.ExpenseType == ExpenseType.SupplierPurchase).Sum(e => e.Amount),
            SalariesTotal = expenses.Where(e => e.ExpenseType == ExpenseType.Salaries).Sum(e => e.Amount),
            MaintenanceTotal = expenses.Where(e => e.ExpenseType == ExpenseType.Maintenance).Sum(e => e.Amount),
            OtherTotal = expenses.Where(e => e.ExpenseType == ExpenseType.Other).Sum(e => e.Amount)
        };

        return Ok(new SingleObjectResponseModel<MonthlyExpenseSummaryDto>
        {
            IsDone = true,
            ReturnMessage = $"ملخص المصروفات لشهر {targetMonth}/{targetYear}",
            SingleObject = summary
        });
    }

    [HttpPut("{id}")]
    [PostingGate]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] ExpenseUpdateDto dto)
    {
        var expense = await _context.Expenses.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (expense == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المصروف غير موجود." });

        // Money rule: a paid expense already moved money out of an account. Changing its amount,
        // payment method or date here would leave the ledger (cash drawer) unchanged and make the
        // expense report disagree with the money. Delete it (money is returned) and record it again.
        var moneyChanged = dto.Amount != expense.Amount
            || dto.PaymentMethod != expense.PaymentMethod
            || (dto.ExpenseDate.HasValue && dto.ExpenseDate.Value != expense.ExpenseDate);
        if (moneyChanged)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن تعديل المبلغ أو طريقة الدفع أو التاريخ لمصروف تم صرفه، لأن ذلك لا ينعكس على الخزينة. احذف المصروف (سيُرد المبلغ للحساب) ثم سجّله من جديد."
            });
        }

        expense.ExpenseType = dto.ExpenseType;
        expense.Amount = dto.Amount;
        if (dto.ExpenseDate.HasValue) expense.ExpenseDate = dto.ExpenseDate.Value;
        expense.PaymentMethod = dto.PaymentMethod;
        expense.SupplierId = dto.SupplierId;
        expense.SupplierName = dto.SupplierName;
        expense.InvoiceNumber = dto.InvoiceNumber;
        expense.Notes = dto.Notes;
        expense.ReceiptAttachmentPath = dto.ReceiptAttachmentPath;
        expense.IsRecurring = dto.IsRecurring;
        expense.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<ExpenseDto>
        {
            IsDone = true,
            ReturnMessage = "تم تحديث المصروف بنجاح",
            SingleObject = MapToDto(expense)
        });
    }

    [HttpDelete("{id}")]
    [PostingGate]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var expense = await _context.Expenses.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (expense == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المصروف غير موجود." });

        // Expenses created by other workflows must be undone there, so both sides stay in step.
        if (expense.ExpenseType == ExpenseType.SupplierPurchase)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "هذا المصروف ناتج عن فاتورة شراء. ألغِ الفاتورة من شاشة المشتريات ليُرد المبلغ ويُعكس المخزون معاً." });
        if (expense.Notes != null && expense.Notes.StartsWith("EMPLOYEE_LOAN_ADVANCE | "))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "هذا المصروف ناتج عن سلفة موظف ولا يُحذف من هنا. تتم تسويته بسداد السلفة." });
        if (await _context.Payrolls.AnyAsync(p => p.ExpenseId == expense.Id && !p.IsDeleted))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "هذا المصروف مرتبط بصرف راتب. عدّل الراتب من شاشة الرواتب." });

        var branchId = expense.BranchId;
        var (businessUtc, _, _, _) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId);
        var isMonthLocked = await _context.MonthClosings.AnyAsync(c => c.BranchId == branchId && !c.IsDeleted && c.IsLocked && c.Month == businessUtc.Month && c.Year == businessUtc.Year);
        if (isMonthLocked)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الشهر الحالي مغلق ومعتمد، لا يمكن عكس حركات مالية فيه." });

        await using var transaction = await _context.Database.BeginTransactionAsync();
        // Money rule: return the paid amount to the same account(s) with a visible reversal entry
        // dated today, instead of hiding the expense while the money stays deducted.
        var postings = await _context.FinancialTransactions.Include(t => t.Account)
            .Where(t => t.ExpenseId == expense.Id && !t.IsDeleted && t.TransactionType == FinancialTransactionType.Expense)
            .ToListAsync();
        foreach (var posting in postings)
        {
            await LedgerReversal.ReverseAsync(_context, posting, businessUtc, $"حذف المصروف رقم {expense.Id}", User.Identity?.Name, _clock.UtcNow);
        }

        expense.IsDeleted = true;
        expense.DeleteDate = DateTime.UtcNow;
        expense.DeleteUserCode = User.Identity?.Name;

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف المصروف ورد المبلغ إلى الحساب المالي."
        });
    }

    private int GetCurrentBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            return _context.CurrentBranchId.Value;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }

    private static ExpenseDto MapToDto(Expense e)
    {
        return new ExpenseDto
        {
            Id = e.Id,
            ExpenseType = e.ExpenseType,
            Amount = e.Amount,
            ExpenseDate = e.ExpenseDate,
            PaymentMethod = e.PaymentMethod,
            SupplierId = e.SupplierId,
            SupplierName = e.SupplierName,
            InvoiceNumber = e.InvoiceNumber,
            Notes = e.Notes,
            ReceiptAttachmentPath = e.ReceiptAttachmentPath,
            IsRecurring = e.IsRecurring,
            FixedExpenseTemplateId = e.FixedExpenseTemplateId,
            BillingMonth = e.BillingMonth,
            BillingYear = e.BillingYear,
            ProductId = e.ProductId,
            ProductName = e.Product?.Name,
            PurchasedQuantity = e.PurchasedQuantity,
            UnitCost = e.UnitCost,
            InsertDate = e.InsertDate,
            UserName = e.UserName
        };
    }
}
