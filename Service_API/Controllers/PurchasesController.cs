using Contracts.DTOs.Purchase;
using Contracts.enums;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class PurchasesController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IWebHostEnvironment _env;

    public PurchasesController(RepositoryContext context, IWebHostEnvironment env)
    {
        _context = context;
        _env = env;
    }

    private int GetUserBranchId()
    {
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? supplierId = null, [FromQuery] string? search = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.Purchases
            .Include(p => p.Supplier)
            .Include(p => p.FinancialAccount)
            .Include(p => p.Items)
                .ThenInclude(i => i.Product)
            .Where(p => p.BranchId == branchId && !p.IsDeleted);

        if (supplierId.HasValue && supplierId.Value > 0)
        {
            query = query.Where(p => p.SupplierId == supplierId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(p => p.InvoiceNumber.ToLower().Contains(s) ||
                                     p.Supplier!.CompanyName.ToLower().Contains(s));
        }

        var purchases = await query
            .OrderByDescending(p => p.PurchaseDate)
            .Select(p => new PurchaseDto
            {
                Id = p.Id,
                InvoiceNumber = p.InvoiceNumber,
                PurchaseDate = p.PurchaseDate,
                SupplierId = p.SupplierId,
                SupplierName = p.Supplier != null ? p.Supplier.CompanyName : "—",
                SubTotal = p.SubTotal,
                Tax = p.Tax,
                TotalAmount = p.TotalAmount,
                PaidAmount = p.PaidAmount,
                RemainingBalance = p.RemainingBalance,
                PaymentType = p.PaymentType,
                FinancialAccountId = p.FinancialAccountId,
                FinancialAccountName = p.FinancialAccount != null ? p.FinancialAccount.Name : null,
                InvoiceImageUrl = p.InvoiceImageUrl,
                Notes = p.Notes,
                CreatedByUserName = p.CreatedByUserName,
                ItemsCount = p.Items.Count,
                Items = p.Items.Select(i => new PurchaseItemDto
                {
                    Id = i.Id,
                    PurchaseId = i.PurchaseId,
                    ProductId = i.ProductId,
                    ProductName = i.Product != null ? i.Product.Name : "—",
                    ProductSku = i.Product != null ? i.Product.SKU : "—",
                    Unit = i.Product != null ? i.Product.Unit : "قطعة",
                    Quantity = i.Quantity,
                    UnitCost = i.UnitCost,
                    TotalCost = i.TotalCost,
                    Notes = i.Notes
                }).ToList()
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<PurchaseDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Purchases loaded successfully",
            Objects = purchases,
            TotalCount = purchases.Count
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var branchId = GetUserBranchId();
        var p = await _context.Purchases
            .Include(x => x.Supplier)
            .Include(x => x.FinancialAccount)
            .Include(x => x.Items)
                .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branchId && !x.IsDeleted);

        if (p == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.ObjectNotFound,
                IsDone = false,
                ReturnMessage = "فاتورة الشراء غير موجودة"
            });
        }

        var dto = new PurchaseDto
        {
            Id = p.Id,
            InvoiceNumber = p.InvoiceNumber,
            PurchaseDate = p.PurchaseDate,
            SupplierId = p.SupplierId,
            SupplierName = p.Supplier?.CompanyName ?? "—",
            SubTotal = p.SubTotal,
            Tax = p.Tax,
            TotalAmount = p.TotalAmount,
            PaidAmount = p.PaidAmount,
            RemainingBalance = p.RemainingBalance,
            PaymentType = p.PaymentType,
            FinancialAccountId = p.FinancialAccountId,
            FinancialAccountName = p.FinancialAccount?.Name,
            InvoiceImageUrl = p.InvoiceImageUrl,
            Notes = p.Notes,
            CreatedByUserName = p.CreatedByUserName,
            ItemsCount = p.Items.Count,
            Items = p.Items.Select(i => new PurchaseItemDto
            {
                Id = i.Id,
                PurchaseId = i.PurchaseId,
                ProductId = i.ProductId,
                ProductName = i.Product?.Name ?? "—",
                ProductSku = i.Product?.SKU ?? "—",
                Unit = i.Product?.Unit ?? "قطعة",
                Quantity = i.Quantity,
                UnitCost = i.UnitCost,
                TotalCost = i.TotalCost,
                Notes = i.Notes
            }).ToList()
        };

        return Ok(new SingleObjectResponseModel<PurchaseDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Purchase retrieved successfully",
            SingleObject = dto
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] PurchaseCreateDto dto)
    {
        if (dto.SupplierId <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى اختيار المورد." });

        if (dto.Items == null || !dto.Items.Any())
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى إضافة صنف واحد على الأقل في فاتورة الشراء." });

        var branchId = GetUserBranchId();
        var currentUserName = User.Identity?.Name ?? "Admin";

        // Begin Single DB Transaction
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var supplier = await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == dto.SupplierId && s.BranchId == branchId && !s.IsDeleted);
            if (supplier == null)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد المحدد غير موجود." });

            var totalAmount = dto.Items.Sum(i => i.Quantity * i.UnitCost);
            var paidAmount = Math.Clamp(dto.PaidAmount, 0, totalAmount);

            if (dto.PaymentType == PurchasePaymentType.PaidNow)
            {
                paidAmount = totalAmount;
            }
            else if (dto.PaymentType == PurchasePaymentType.OnCredit)
            {
                paidAmount = 0;
            }

            var remainingBalance = totalAmount - paidAmount;

            var invoiceNumber = !string.IsNullOrWhiteSpace(dto.InvoiceNumber)
                ? dto.InvoiceNumber.Trim()
                : $"PUR-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";

            var purchase = new Purchase
            {
                BranchId = branchId,
                InvoiceNumber = invoiceNumber,
                PurchaseDate = dto.PurchaseDate.Kind == DateTimeKind.Utc ? dto.PurchaseDate : DateTime.SpecifyKind(dto.PurchaseDate, DateTimeKind.Utc),
                SupplierId = dto.SupplierId,
                SubTotal = totalAmount,
                Tax = 0,
                TotalAmount = totalAmount,
                PaidAmount = paidAmount,
                RemainingBalance = remainingBalance,
                PaymentType = dto.PaymentType,
                FinancialAccountId = paidAmount > 0 ? dto.FinancialAccountId : null,
                InvoiceImageUrl = dto.InvoiceImageUrl,
                Notes = dto.Notes,
                CreatedByUserName = currentUserName,
                InsertDate = DateTime.UtcNow
            };

            await _context.Purchases.AddAsync(purchase);
            await _context.SaveChangesAsync();

            // 1. Process Line Items: Stock increases immediately
            var productIds = dto.Items.Select(i => i.ProductId).Distinct().ToList();
            var products = await _context.Products.Where(p => productIds.Contains(p.Id) && p.BranchId == branchId).ToListAsync();

            foreach (var item in dto.Items)
            {
                var product = products.FirstOrDefault(p => p.Id == item.ProductId);
                if (product == null)
                    throw new Exception($"الصنف ذو المعرف #{item.ProductId} غير موجود.");

                var itemTotal = item.Quantity * item.UnitCost;
                var purchaseItem = new PurchaseItem
                {
                    BranchId = branchId,
                    PurchaseId = purchase.Id,
                    ProductId = item.ProductId,
                    Quantity = item.Quantity,
                    UnitCost = item.UnitCost,
                    TotalCost = itemTotal,
                    Notes = item.Notes,
                    InsertDate = DateTime.UtcNow
                };
                await _context.PurchaseItems.AddAsync(purchaseItem);

                // Stock update
                var qtyBefore = product.CurrentQuantity;
                product.CurrentQuantity += item.Quantity;
                product.CostPrice = item.UnitCost; // Update cost price to latest purchase cost

                // Record Stock Movement
                var stockMovement = new StockMovement
                {
                    BranchId = branchId,
                    ProductId = product.Id,
                    MovementType = StockMovementType.PurchaseIn,
                    Quantity = item.Quantity,
                    QuantityBefore = qtyBefore,
                    QuantityAfter = product.CurrentQuantity,
                    CostPrice = item.UnitCost,
                    UnitPrice = product.SellingPrice,
                    Reference = $"فاتورة شراء #{purchase.InvoiceNumber}",
                    Notes = $"توريد من المورد: {supplier.CompanyName}",
                    MovementDate = DateTime.UtcNow,
                    UserName = currentUserName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.StockMovements.AddAsync(stockMovement);
            }

            // 2. Financial linking:
            // If remaining > 0, increase supplier balance (we owe them)
            if (remainingBalance > 0)
            {
                supplier.CurrentBalance += remainingBalance;
            }

            // If paidAmount > 0, handle financial account deduction & transaction
            if (paidAmount > 0)
            {
                FinancialAccount? account = null;
                if (dto.FinancialAccountId.HasValue && dto.FinancialAccountId.Value > 0)
                {
                    account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.FinancialAccountId.Value && a.BranchId == branchId);
                }
                if (account == null)
                {
                    account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive);
                }

                if (account != null)
                {
                    var balanceBefore = account.CurrentBalance;
                    account.CurrentBalance -= paidAmount;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = branchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Expense,
                        Amount = paidAmount,
                        BalanceBefore = balanceBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = DateTime.UtcNow,
                        Reference = $"سداد فاتورة مشتريات #{purchase.InvoiceNumber}",
                        PurchaseId = purchase.Id,
                        Notes = $"شراء أصناف من المورد: {supplier.CompanyName}",
                        UserName = currentUserName,
                        InsertDate = DateTime.UtcNow
                    };
                    await _context.FinancialTransactions.AddAsync(finTx);
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new SingleObjectResponseModel<object>
            {
                ErrorCode = ErrorCatalog.noError,
                IsDone = true,
                ReturnMessage = "تم تسجيل فاتورة الشراء وزيادة أرصدة المخزون بنجاح.",
                SingleObject = new { purchase.Id, purchase.InvoiceNumber, TotalAmount = totalAmount, RemainingBalance = remainingBalance }
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.DataBaseFauiler,
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء حفظ فاتورة الشراء: {ex.Message}"
            });
        }
    }

    [HttpPost("upload-invoice")]
    public async Task<IActionResult> UploadInvoice([FromForm] IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى اختيار ملف صالح." });

        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp", ".pdf" };
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!allowedExtensions.Contains(ext))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "صيغة الملف غير مدعومة. المسموح: JPG, PNG, WEBP, PDF." });

        var uploadsFolder = Path.Combine(_env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), "uploads", "invoices");
        if (!Directory.Exists(uploadsFolder))
            Directory.CreateDirectory(uploadsFolder);

        var uniqueFileName = $"inv_{Guid.NewGuid():N}{ext}";
        var filePath = Path.Combine(uploadsFolder, uniqueFileName);

        using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        var relativeUrl = $"/uploads/invoices/{uniqueFileName}";
        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تم رفع صورة الفاتورة بنجاح.",
            SingleObject = new { FileUrl = relativeUrl }
        });
    }
}
