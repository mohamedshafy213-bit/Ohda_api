using Contracts.DTOs.Expense;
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
public class ExpenseController : ControllerBase
{
    private readonly RepositoryContext _context;

    public ExpenseController(RepositoryContext context)
    {
        _context = context;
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

        var expense = new Expense
        {
            BranchId = branchId,
            ExpenseType = dto.ExpenseType,
            Amount = dto.Amount,
            ExpenseDate = dto.ExpenseDate ?? DateTime.UtcNow,
            PaymentMethod = dto.PaymentMethod,
            SupplierId = dto.SupplierId,
            SupplierName = supplierName,
            InvoiceNumber = dto.InvoiceNumber,
            Notes = dto.Notes,
            ReceiptAttachmentPath = dto.ReceiptAttachmentPath,
            IsRecurring = dto.IsRecurring,
            UserId = userId,
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };

        await _context.Expenses.AddAsync(expense);

        // Deduct from FinancialAccount & record FinancialTransaction
        if (dto.Amount > 0)
        {
            var targetAccountType = (dto.PaymentMethod == PaymentMethod.BankTransfer || dto.PaymentMethod == PaymentMethod.Card)
                ? FinancialAccountType.BankAccount
                : (dto.PaymentMethod == PaymentMethod.InstaPay)
                    ? FinancialAccountType.InstaPay
                    : FinancialAccountType.CashBox;

            var account = await _context.FinancialAccounts
                .FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetAccountType && !a.IsDeleted)
                ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);

            if (account != null)
            {
                var balBefore = account.CurrentBalance;
                account.CurrentBalance -= dto.Amount;

                var finTx = new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = account.Id,
                    TransactionType = FinancialTransactionType.Expense,
                    Amount = dto.Amount,
                    BalanceBefore = balBefore,
                    BalanceAfter = account.CurrentBalance,
                    TransactionDate = DateTime.UtcNow,
                    Reference = $"تسجيل مصروف: {dto.InvoiceNumber ?? dto.Notes ?? dto.ExpenseType.ToString()}",
                    Notes = $"طريقة الدفع: {dto.PaymentMethod}",
                    UserName = userName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.FinancialTransactions.AddAsync(finTx);
            }

            // Update active cash drawer if payment was Cash
            if (dto.PaymentMethod == PaymentMethod.Cash || targetAccountType == FinancialAccountType.CashBox)
            {
                var activeDrawer = await _context.DailyClosings
                    .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
                if (activeDrawer != null)
                {
                    activeDrawer.TotalCashOut += dto.Amount;
                    activeDrawer.ExpectedCash -= dto.Amount;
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
    public async Task<IActionResult> RecordSupplierPurchase([FromBody] SupplierPurchaseCreateDto dto)
    {
        if (dto.ProductId <= 0 || dto.Quantity <= 0 || dto.UnitCost <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بيانات فاتورة الشراء غير مكتملة." });

        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == dto.ProductId && !p.IsDeleted);
        if (product == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المنتج غير موجود." });

        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        decimal totalAmount = dto.Quantity * dto.UnitCost;
        decimal qtyBefore = product.CurrentQuantity;
        decimal qtyAfter = qtyBefore + dto.Quantity;

        // 1. Update Product stock & Cost Price
        product.CurrentQuantity = qtyAfter;
        product.PurchasePrice = dto.UnitCost;
        product.LastUpdate = DateTime.UtcNow;

        var inventory = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == product.Id && !i.IsDeleted);
        if (inventory != null)
        {
            inventory.Quantity = (int)qtyAfter;
            inventory.LastUpdate = DateTime.UtcNow;
        }

        // 2. Add Stock Movement (PurchaseIn)
        var movement = new StockMovement
        {
            ProductId = product.Id,
            BranchId = product.BranchId,
            MovementType = StockMovementType.PurchaseIn,
            Quantity = dto.Quantity,
            QuantityBefore = qtyBefore,
            QuantityAfter = qtyAfter,
            CostPrice = dto.UnitCost,
            UnitPrice = product.UnitPrice,
            Reference = string.IsNullOrWhiteSpace(dto.InvoiceNumber) ? "فاتورة توريد بضاعة" : $"فاتورة توريد رقم {dto.InvoiceNumber}",
            Notes = dto.Notes ?? $"توريد مخزن للصنف {product.Name}",
            MovementDate = dto.PurchaseDate ?? DateTime.UtcNow,
            UserId = userId,
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };
        await _context.StockMovements.AddAsync(movement);

        // 3. Find Supplier name if provided
        string? supplierName = null;
        if (dto.SupplierId.HasValue)
        {
            var s = await _context.Suppliers.FirstOrDefaultAsync(x => x.Id == dto.SupplierId.Value);
            supplierName = s?.CompanyName;
        }

        // 4. Record Expense automatically
        var expense = new Expense
        {
            ExpenseType = ExpenseType.SupplierPurchase,
            Amount = totalAmount,
            ExpenseDate = dto.PurchaseDate ?? DateTime.UtcNow,
            PaymentMethod = dto.PaymentMethod,
            SupplierId = dto.SupplierId,
            SupplierName = supplierName,
            InvoiceNumber = dto.InvoiceNumber,
            Notes = dto.Notes ?? $"شراء {dto.Quantity} {product.Unit} من {product.Name}",
            ProductId = product.Id,
            PurchasedQuantity = dto.Quantity,
            UnitCost = dto.UnitCost,
            UserId = userId,
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };
        await _context.Expenses.AddAsync(expense);

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<ExpenseDto>
        {
            IsDone = true,
            ReturnMessage = $"تم تسجيل شراء البضاعة بقيمة {totalAmount} ج.م، وزيادة رصيد {product.Name} إلى {qtyAfter} {product.Unit}",
            SingleObject = MapToDto(expense)
        });
    }

    [HttpPost("generate-recurring")]
    public async Task<IActionResult> GenerateMonthlyRecurringExpenses()
    {
        var userName = User.Identity?.Name ?? "Admin";
        var now = DateTime.UtcNow;
        int currentMonth = now.Month;
        int currentYear = now.Year;

        // Check if recurring bills were already recorded this month
        var existingRecurring = await _context.Expenses
            .Where(e => !e.IsDeleted && e.IsRecurring && e.ExpenseDate.Month == currentMonth && e.ExpenseDate.Year == currentYear)
            .Select(e => e.ExpenseType)
            .ToListAsync();

        var templates = new List<(ExpenseType Type, string Name, decimal DefaultAmount)>
        {
            (ExpenseType.Rent, "إيجار مقر الورشة الشهري", 12000m),
            (ExpenseType.Electricity, "فاتورة كهرباء الورشة", 2500m),
            (ExpenseType.Water, "فاتورة مياه الورشة والمغسلة", 800m),
            (ExpenseType.Internet, "اشتراك الإنترنت والهاتف", 400m)
        };

        var createdList = new List<Expense>();
        foreach (var t in templates)
        {
            if (!existingRecurring.Contains(t.Type))
            {
                var exp = new Expense
                {
                    ExpenseType = t.Type,
                    Amount = t.DefaultAmount,
                    ExpenseDate = now,
                    PaymentMethod = PaymentMethod.Cash,
                    InvoiceNumber = $"REC-{now:yyMM}-{t.Type}",
                    Notes = t.Name,
                    IsRecurring = true,
                    UserName = userName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.Expenses.AddAsync(exp);
                createdList.Add(exp);
            }
        }

        if (!createdList.Any())
        {
            return Ok(new SingleObjectResponseModel
            {
                IsDone = true,
                ReturnMessage = "تم توليد مصاريف الشهر الدورية مسبقاً لهذا الشهر."
            });
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = $"تم توليد {createdList.Count} بنود مصاريف دورية لشهر {currentMonth}/{currentYear} بنجاح.",
            SingleObject = createdList.Select(e => new { e.Id, e.ExpenseType, e.Amount, e.Notes })
        });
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
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] ExpenseUpdateDto dto)
    {
        var expense = await _context.Expenses.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (expense == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المصروف غير موجود." });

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
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var expense = await _context.Expenses.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (expense == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المصروف غير موجود." });

        expense.IsDeleted = true;
        expense.DeleteDate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف المصروف بنجاح."
        });
    }

    private int GetCurrentBranchId()
    {
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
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
            ProductId = e.ProductId,
            ProductName = e.Product?.Name,
            PurchasedQuantity = e.PurchasedQuantity,
            UnitCost = e.UnitCost,
            InsertDate = e.InsertDate,
            UserName = e.UserName
        };
    }
}
