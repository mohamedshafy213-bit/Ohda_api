using Contracts.DTOs.Purchase;
using Contracts.enums;
using Contracts.interfaces.Repository;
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
    private readonly IRepositoryWrapper _repositoryWrapper;

    public PurchasesController(RepositoryContext context, IWebHostEnvironment env, IRepositoryWrapper repositoryWrapper)
    {
        _context = context;
        _env = env;
        _repositoryWrapper = repositoryWrapper;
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
            var supplier = await _context.Suppliers.IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.Id == dto.SupplierId && (s.BranchId == branchId || s.BranchId == 0 || s.BranchId == 1) && !s.IsDeleted);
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

            // 1. Process Line Items: Support inline new product, packaging conversion, and batch creation
            foreach (var item in dto.Items)
            {
                Product? product = null;

                // Case A: Existing product
                if (item.ProductId.HasValue && item.ProductId.Value > 0)
                {
                    product = await _context.Products.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(p => p.Id == item.ProductId.Value && (p.BranchId == branchId || p.BranchId == 0 || p.BranchId == 1) && !p.IsDeleted);
                }
                // Case B: Inline new product
                else if (!string.IsNullOrWhiteSpace(item.NewProductName))
                {
                    if (!item.NewProductCategoryId.HasValue || item.NewProductCategoryId.Value <= 0)
                        throw new Exception($"يرجى اختيار تصنيف للصنف الجديد '{item.NewProductName}'.");

                    var d = DateTime.UtcNow;
                    var sku = $"PRD-{d:yyMM}-{Random.Shared.Next(1000, 9999)}";
                    var barcode = !string.IsNullOrWhiteSpace(item.NewProductBarcode)
                        ? item.NewProductBarcode.Trim()
                        : $"BC{d:yyMMddHHmmss}{Random.Shared.Next(10, 99)}";

                    product = new Product
                    {
                        Name = item.NewProductName.Trim(),
                        CategoryId = item.NewProductCategoryId.Value,
                        SupplierId = dto.SupplierId,
                        Unit = !string.IsNullOrWhiteSpace(item.NewProductBaseUnit) ? item.NewProductBaseUnit.Trim() : "قطعة",
                        SKU = sku,
                        Barcode = barcode,
                        UnitPrice = item.NewSellingPrice ?? (item.UnitCost * 1.3m),
                        PurchasePrice = item.UnitCost,
                        CurrentQuantity = 0,
                        BranchId = branchId,
                        InsertDate = DateTime.UtcNow,
                        DefaultShelfLocation = item.ShelfLocation?.Trim()
                    };

                    await _context.Products.AddAsync(product);
                    await _context.SaveChangesAsync();

                    // Inventory zero definition
                    await _context.Inventories.AddAsync(new Inventory
                    {
                        ProductId = product.Id,
                        BranchId = branchId,
                        Quantity = 0,
                        MinStock = 5,
                        MaxStock = 500,
                        InsertDate = DateTime.UtcNow
                    });
                    await _context.SaveChangesAsync();

                    // If packaging provided for new product
                    if (item.PackageMultiplier > 1 && !string.IsNullOrWhiteSpace(item.PurchaseUnitName))
                    {
                        await _context.ProductPackages.AddAsync(new ProductPackage
                        {
                            ProductId = product.Id,
                            BranchId = branchId,
                            Name = item.PurchaseUnitName.Trim(),
                            Multiplier = item.PackageMultiplier,
                            InsertDate = DateTime.UtcNow
                        });
                        await _context.SaveChangesAsync();
                    }
                }

                if (product == null)
                    throw new Exception("بيانات الصنف غير صالحة أو غير محددة.");

                // Unit and packaging conversion
                decimal multiplier = item.PackageMultiplier > 0 ? item.PackageMultiplier : 1;
                decimal baseQuantity = item.Quantity * multiplier;
                decimal itemTotal = item.Quantity * item.UnitCost;
                decimal costPerBaseUnit = baseQuantity > 0 ? (itemTotal / baseQuantity) : item.UnitCost;

                // Generate Batch Code: {SKU}-{yyyyMMdd}-{seq}
                var dateStr = DateTime.UtcNow.ToString("yyyyMMdd");
                var seq = await _context.ProductBatches.CountAsync(b => b.ProductId == product.Id && b.InsertDate.HasValue && b.InsertDate.Value.Date == DateTime.UtcNow.Date) + 1;
                string batchCode = $"{product.SKU}-{dateStr}-{seq:D2}";
                string shelf = !string.IsNullOrWhiteSpace(item.ShelfLocation) ? item.ShelfLocation.Trim() : (product.DefaultShelfLocation ?? "الرف الرئيسي");

                var batch = new ProductBatch
                {
                    BranchId = branchId,
                    ProductId = product.Id,
                    BatchCode = batchCode,
                    ReceivedDate = purchase.PurchaseDate,
                    ExpiryDate = item.ExpiryDate,
                    CostPerBaseUnit = costPerBaseUnit,
                    QuantityReceived = baseQuantity,
                    QuantityRemaining = baseQuantity,
                    ShelfLocation = shelf,
                    Notes = $"فاتورة شراء #{purchase.InvoiceNumber}",
                    InsertDate = DateTime.UtcNow
                };
                await _context.ProductBatches.AddAsync(batch);
                await _context.SaveChangesAsync();

                var purchaseItem = new PurchaseItem
                {
                    BranchId = branchId,
                    PurchaseId = purchase.Id,
                    ProductId = product.Id,
                    BatchId = batch.Id,
                    Quantity = item.Quantity,
                    BaseQuantity = baseQuantity,
                    UnitCost = item.UnitCost,
                    CostPerBaseUnit = costPerBaseUnit,
                    PurchaseUnit = item.PurchaseUnitName ?? product.Unit,
                    TotalCost = itemTotal,
                    Notes = item.Notes,
                    InsertDate = DateTime.UtcNow
                };
                await _context.PurchaseItems.AddAsync(purchaseItem);

                // Stock update on product entity
                var qtyBefore = product.CurrentQuantity;
                product.CurrentQuantity += baseQuantity;
                product.CostPrice = costPerBaseUnit;
                if (!string.IsNullOrWhiteSpace(shelf))
                {
                    product.DefaultShelfLocation = shelf;
                }
                if (item.UpdateSellingPrice && item.NewSellingPrice.HasValue && item.NewSellingPrice.Value > 0)
                {
                    product.SellingPrice = item.NewSellingPrice.Value;
                }

                // Update inventory table
                var inventory = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branchId && !i.IsDeleted);
                if (inventory != null)
                {
                    inventory.Quantity = (int)product.CurrentQuantity;
                    inventory.LastUpdate = DateTime.UtcNow;
                }

                // Record Stock Movement with batch reference
                var stockMovement = new StockMovement
                {
                    BranchId = branchId,
                    ProductId = product.Id,
                    BatchId = batch.Id,
                    DocumentId = purchase.Id,
                    DocumentType = "Purchase",
                    MovementType = StockMovementType.PurchaseIn,
                    Quantity = baseQuantity,
                    QuantityBefore = qtyBefore,
                    QuantityAfter = product.CurrentQuantity,
                    CostPrice = costPerBaseUnit,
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

            // If paidAmount > 0, handle financial account deduction & transaction & expense record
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

                // 2.b Record this as an operational expense so it reflects in Expenses, Cash Drawer, and Dashboard
                var payMethod = (account != null && account.AccountType == FinancialAccountType.BankAccount)
                    ? PaymentMethod.BankTransfer
                    : (account != null && account.AccountType == FinancialAccountType.InstaPay)
                        ? PaymentMethod.InstaPay
                        : PaymentMethod.Cash;

                var expense = new Expense
                {
                    BranchId = branchId,
                    ExpenseType = ExpenseType.SupplierPurchase,
                    Amount = paidAmount,
                    ExpenseDate = purchase.PurchaseDate,
                    PaymentMethod = payMethod,
                    SupplierId = dto.SupplierId,
                    SupplierName = supplier.CompanyName,
                    InvoiceNumber = purchase.InvoiceNumber,
                    Notes = $"سداد فاتورة مشتريات #{purchase.InvoiceNumber} - المورد: {supplier.CompanyName}",
                    UserName = currentUserName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.Expenses.AddAsync(expense);

                // 2.c Update Active Cash Drawer if payment was Cash
                if (payMethod == PaymentMethod.Cash)
                {
                    var activeDrawer = await _context.DailyClosings
                        .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
                    if (activeDrawer != null)
                    {
                        activeDrawer.TotalCashOut += paidAmount;
                        activeDrawer.ExpectedCash -= paidAmount;
                        activeDrawer.LastUpdate = DateTime.UtcNow;
                    }
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            // Invalidate Product & Inventory cache so new products immediately appear in POS and catalog
            try
            {
                _repositoryWrapper.Products.InvalidateCache();
                _repositoryWrapper.Inventories.InvalidateCache();
            }
            catch { }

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
    public async Task<IActionResult> UploadInvoice(IFormFile file)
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
