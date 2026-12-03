using Contracts.DTOs.Purchase;
using Contracts.Interfaces.Services;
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
using Microsoft.Extensions.Caching.Memory;
using Service_API.Filters;
using Service_API.Services;
using System.Text.Json;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class PurchasesController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IWebHostEnvironment _env;
    private readonly IRepositoryWrapper _repositoryWrapper;
    private readonly IBranchClock _clock;
    private readonly IBranchOperationsService _operations;

    public PurchasesController(
        RepositoryContext context,
        IWebHostEnvironment env,
        IRepositoryWrapper repositoryWrapper,
        IBranchClock clock,
        IBranchOperationsService operations)
    {
        _context = context;
        _env = env;
        _repositoryWrapper = repositoryWrapper;
        _clock = clock;
        _operations = operations;
    }

    public PurchasesController(RepositoryContext context, IWebHostEnvironment env, IRepositoryWrapper repositoryWrapper)
        : this(
            context,
            env,
            repositoryWrapper,
            new BranchClock(context),
            new BranchOperationsService(context, new BranchClock(context), new MemoryCache(new MemoryCacheOptions())))
    {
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

    [HttpGet("check-duplicate")]
    public async Task<IActionResult> CheckDuplicateInvoice([FromQuery] int supplierId, [FromQuery] string supplierInvoiceNumber)
    {
        if (supplierId <= 0 || string.IsNullOrWhiteSpace(supplierInvoiceNumber))
            return Ok(new SingleObjectResponseModel<object> { IsDone = true, SingleObject = new { IsDuplicate = false } });

        var branchId = GetUserBranchId();
        var norm = supplierInvoiceNumber.Trim().ToLower();
        var existing = await _context.Purchases
            .AsNoTracking()
            .Where(p => p.BranchId == branchId && p.SupplierId == supplierId && !p.IsDeleted &&
                        ((p.SupplierInvoiceNumber != null && p.SupplierInvoiceNumber.ToLower() == norm) ||
                         p.InvoiceNumber.ToLower() == norm))
            .Select(p => new { p.Id, p.InvoiceNumber, p.PurchaseDate, p.TotalAmount })
            .FirstOrDefaultAsync();

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            SingleObject = new
            {
                IsDuplicate = existing != null,
                ExistingInvoiceNumber = existing?.InvoiceNumber,
                ExistingDate = existing?.PurchaseDate
            }
        });
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? supplierId = null, [FromQuery] string? search = null, [FromQuery] bool? draftsOnly = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.Purchases
            .Include(p => p.Supplier)
            .Include(p => p.FinancialAccount)
            .Include(p => p.Items)
                .ThenInclude(i => i.Product)
            .Include(p => p.Items)
                .ThenInclude(i => i.Batch)
            .Where(p => p.BranchId == branchId && !p.IsDeleted);

        if (supplierId.HasValue && supplierId.Value > 0)
            query = query.Where(p => p.SupplierId == supplierId.Value);

        if (draftsOnly.HasValue)
            query = query.Where(p => p.IsDraft == draftsOnly.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(p => p.InvoiceNumber.ToLower().Contains(s) ||
                                     (p.SupplierInvoiceNumber != null && p.SupplierInvoiceNumber.ToLower().Contains(s)) ||
                                     p.Supplier!.CompanyName.ToLower().Contains(s));
        }

        var rawPurchases = await query
            .OrderByDescending(p => p.PurchaseDate)
            .ThenByDescending(p => p.Id)
            .ToListAsync();

        var purchases = rawPurchases.Select(p => MapToDto(p)).ToList();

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
            .Include(x => x.Items)
                .ThenInclude(i => i.Batch)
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

        return Ok(new SingleObjectResponseModel<PurchaseDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Purchase retrieved successfully",
            SingleObject = MapToDto(p)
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

        var supplier = await _context.Suppliers.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == dto.SupplierId && (s.BranchId == branchId || s.BranchId == 0 || s.BranchId == 1) && !s.IsDeleted);
        if (supplier == null)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد المحدد غير موجود." });

        decimal subTotal = dto.Items.Sum(i => i.Quantity * i.UnitCost);
        decimal discount = Math.Max(0, dto.DiscountAmount);
        decimal totalAmount = Math.Max(0, subTotal - discount);
        decimal paidAmount = Math.Clamp(dto.PaidAmount, 0, totalAmount);

        if (dto.PaymentType == PurchasePaymentType.PaidNow)
            paidAmount = totalAmount;
        else if (dto.PaymentType == PurchasePaymentType.OnCredit)
            paidAmount = 0;

        decimal remainingBalance = totalAmount - paidAmount;
        if (!dto.IsDraft)
        {
            var gate = await _operations.CheckPostingGateAsync(branchId, requiresDrawer: paidAmount > 0, cancellationToken: HttpContext.RequestAborted);
            if (gate != null) return Conflict(new { code = gate.Code, message = gate.Message, redirectTo = gate.RedirectTo });
        }

        var invoiceNumber = !string.IsNullOrWhiteSpace(dto.InvoiceNumber)
            ? dto.InvoiceNumber.Trim()
            : $"PUR-{_clock.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";

        var purchaseDate = dto.PurchaseDate.Kind == DateTimeKind.Utc
            ? dto.PurchaseDate
            : await _clock.ToUtcAsync(branchId, dto.PurchaseDate);
        var receivedDate = (dto.ReceivedDate ?? dto.PurchaseDate);
        receivedDate = receivedDate.Kind == DateTimeKind.Utc
            ? receivedDate
            : await _clock.ToUtcAsync(branchId, receivedDate);
        var dueDate = dto.DueDate.HasValue
            ? dto.DueDate.Value.Kind == DateTimeKind.Utc
                ? dto.DueDate.Value
                : await _clock.ToUtcAsync(branchId, dto.DueDate.Value)
            : (DateTime?)null;

        // If Save As Draft: save without touching inventory, batches, or financials
        if (dto.IsDraft)
        {
            var draft = new Purchase
            {
                BranchId = branchId,
                InvoiceNumber = invoiceNumber,
                SupplierInvoiceNumber = dto.SupplierInvoiceNumber?.Trim(),
                PurchaseDate = purchaseDate,
                ReceivedDate = receivedDate,
                DueDate = dueDate,
                SupplierId = dto.SupplierId,
                SubTotal = subTotal,
                DiscountAmount = discount,
                Tax = 0,
                TotalAmount = totalAmount,
                PaidAmount = paidAmount,
                RemainingBalance = remainingBalance,
                PaymentType = dto.PaymentType,
                FinancialAccountId = dto.FinancialAccountId,
                InvoiceImageUrl = dto.InvoiceImageUrl,
                Notes = dto.Notes,
                IsDraft = true,
                DraftPayloadJson = JsonSerializer.Serialize(dto),
                CreatedByUserName = currentUserName,
                InsertDate = _clock.UtcNow
            };

            await _context.Purchases.AddAsync(draft);
            await _context.SaveChangesAsync();

            return Ok(new SingleObjectResponseModel<object>
            {
                IsDone = true,
                ReturnMessage = $"تم حفظ فاتورة الشراء #{invoiceNumber} كمسودة بنجاح (لم يتم ترحيلها للمخزون بعد).",
                SingleObject = new { draft.Id, draft.InvoiceNumber, IsDraft = true, TotalAmount = totalAmount }
            });
        }

        // Full atomic posting
        return await ExecutePostPurchaseAsync(null, dto, branchId, supplier, invoiceNumber, purchaseDate, receivedDate, dueDate, subTotal, discount, totalAmount, paidAmount, remainingBalance, currentUserName);
    }

    [HttpPost("{id}/post")]
    public async Task<IActionResult> PostDraft([FromRoute] int id, [FromBody] PurchaseCreateDto? overrideDto = null)
    {
        var branchId = GetUserBranchId();
        var currentUserName = User.Identity?.Name ?? "Admin";

        var draft = await _context.Purchases.FirstOrDefaultAsync(p => p.Id == id && p.BranchId == branchId && !p.IsDeleted);
        if (draft == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "فاتورة الشراء غير موجودة." });

        if (!draft.IsDraft)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "هذه الفاتورة مرحّلة ومعتمدة بالفعل ولا يمكن تعديلها." });

        var dto = overrideDto;
        if (dto == null && !string.IsNullOrWhiteSpace(draft.DraftPayloadJson))
            dto = JsonSerializer.Deserialize<PurchaseCreateDto>(draft.DraftPayloadJson);

        if (dto == null || dto.Items == null || !dto.Items.Any())
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بيانات المسودة غير مكتملة." });

        var supplier = await _context.Suppliers.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == dto.SupplierId && !s.IsDeleted);
        if (supplier == null)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد غير موجود." });

        decimal subTotal = dto.Items.Sum(i => i.Quantity * i.UnitCost);
        decimal discount = Math.Max(0, dto.DiscountAmount);
        decimal totalAmount = Math.Max(0, subTotal - discount);
        decimal paidAmount = dto.PaymentType == PurchasePaymentType.PaidNow ? totalAmount : (dto.PaymentType == PurchasePaymentType.OnCredit ? 0 : Math.Clamp(dto.PaidAmount, 0, totalAmount));
        decimal remainingBalance = totalAmount - paidAmount;
        var gate = await _operations.CheckPostingGateAsync(branchId, requiresDrawer: paidAmount > 0, cancellationToken: HttpContext.RequestAborted);
        if (gate != null) return Conflict(new { code = gate.Code, message = gate.Message, redirectTo = gate.RedirectTo });

        var purchaseDate = dto.PurchaseDate.Kind == DateTimeKind.Utc
            ? dto.PurchaseDate
            : await _clock.ToUtcAsync(branchId, dto.PurchaseDate);
        var receivedDate = dto.ReceivedDate ?? dto.PurchaseDate;
        receivedDate = receivedDate.Kind == DateTimeKind.Utc
            ? receivedDate
            : await _clock.ToUtcAsync(branchId, receivedDate);
        var dueDate = dto.DueDate.HasValue
            ? dto.DueDate.Value.Kind == DateTimeKind.Utc
                ? dto.DueDate.Value
                : await _clock.ToUtcAsync(branchId, dto.DueDate.Value)
            : (DateTime?)null;

        return await ExecutePostPurchaseAsync(draft, dto, branchId, supplier, draft.InvoiceNumber, purchaseDate, receivedDate, dueDate, subTotal, discount, totalAmount, paidAmount, remainingBalance, currentUserName);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteDraft([FromRoute] int id)
    {
        var branchId = GetUserBranchId();
        var purchase = await _context.Purchases.FirstOrDefaultAsync(p => p.Id == id && p.BranchId == branchId && !p.IsDeleted);
        if (purchase == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الفاتورة غير موجودة." });

        if (!purchase.IsDraft)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الفواتير المرحلة والمعتمدة غير قابلة للحذف أو التعديل. يمكنك عمل مرتجع للمورد بدلاً من ذلك." });

        purchase.IsDeleted = true;
        purchase.DeleteDate = _clock.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم حذف المسودة بنجاح." });
    }

    private async Task<IActionResult> ExecutePostPurchaseAsync(
        Purchase? existingDraft,
        PurchaseCreateDto dto,
        int branchId,
        Supplier supplier,
        string invoiceNumber,
        DateTime purchaseDate,
        DateTime receivedDate,
        DateTime? dueDate,
        decimal subTotal,
        decimal discount,
        decimal totalAmount,
        decimal paidAmount,
        decimal remainingBalance,
        string currentUserName)
    {
        bool canCompleteSerialsLater = User.IsInRole("SuperAdmin") || User.IsInRole("Admin") || User.IsInRole("Manager") || User.IsInRole("Storekeeper");

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            Purchase purchase;
            if (existingDraft != null)
            {
                purchase = existingDraft;
                purchase.SupplierInvoiceNumber = dto.SupplierInvoiceNumber?.Trim();
                purchase.PurchaseDate = purchaseDate;
                purchase.ReceivedDate = receivedDate;
                purchase.DueDate = dueDate;
                purchase.SupplierId = dto.SupplierId;
                purchase.SubTotal = subTotal;
                purchase.DiscountAmount = discount;
                purchase.TotalAmount = totalAmount;
                purchase.PaidAmount = paidAmount;
                purchase.RemainingBalance = remainingBalance;
                purchase.PaymentType = dto.PaymentType;
                purchase.FinancialAccountId = paidAmount > 0 ? dto.FinancialAccountId : null;
                purchase.InvoiceImageUrl = dto.InvoiceImageUrl;
                purchase.Notes = dto.Notes;
                purchase.IsDraft = false;
                purchase.PostedDate = _clock.UtcNow;
                purchase.DraftPayloadJson = null;
                purchase.LastUpdate = _clock.UtcNow;
            }
            else
            {
                purchase = new Purchase
                {
                    BranchId = branchId,
                    InvoiceNumber = invoiceNumber,
                    SupplierInvoiceNumber = dto.SupplierInvoiceNumber?.Trim(),
                    PurchaseDate = purchaseDate,
                    ReceivedDate = receivedDate,
                    DueDate = dueDate,
                    SupplierId = dto.SupplierId,
                    SubTotal = subTotal,
                    DiscountAmount = discount,
                    Tax = 0,
                    TotalAmount = totalAmount,
                    PaidAmount = paidAmount,
                    RemainingBalance = remainingBalance,
                    PaymentType = dto.PaymentType,
                    FinancialAccountId = paidAmount > 0 ? dto.FinancialAccountId : null,
                    InvoiceImageUrl = dto.InvoiceImageUrl,
                    Notes = dto.Notes,
                    IsDraft = false,
                    PostedDate = _clock.UtcNow,
                    CreatedByUserName = currentUserName,
                    InsertDate = _clock.UtcNow
                };
                await _context.Purchases.AddAsync(purchase);
            }
            await _context.SaveChangesAsync();

            var createdBatchesInfo = new List<object>();

            foreach (var item in dto.Items)
            {
                Product? product = null;

                if (item.ProductId.HasValue && item.ProductId.Value > 0)
                {
                    product = await _context.Products.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(p => p.Id == item.ProductId.Value && (p.BranchId == branchId || p.BranchId == 0 || p.BranchId == 1) && !p.IsDeleted);
                }
                else if (!string.IsNullOrWhiteSpace(item.NewProductName))
                {
                    if (!item.NewProductCategoryId.HasValue || item.NewProductCategoryId.Value <= 0)
                        throw new Exception($"يرجى اختيار تصنيف للصنف الجديد '{item.NewProductName}'.");

                    int branchProductCount = await _context.Products.IgnoreQueryFilters().CountAsync(p => p.BranchId == branchId);
                    var sku = $"P-{(branchProductCount + 1):D6}";
                    var barcode = !string.IsNullOrWhiteSpace(item.NewProductBarcode) ? item.NewProductBarcode.Trim() : sku;

                    product = new Product
                    {
                        Name = item.NewProductName.Trim(),
                        CategoryId = item.NewProductCategoryId.Value,
                        SupplierId = dto.SupplierId,
                        Unit = !string.IsNullOrWhiteSpace(item.NewProductBaseUnit) ? item.NewProductBaseUnit.Trim() : "قطعة",
                        SKU = sku,
                        Barcode = barcode,
                        UnitPrice = (item.NewSellingPrice.HasValue && item.NewSellingPrice.Value > 0) ? item.NewSellingPrice.Value : null,
                        PurchasePrice = item.UnitCost / (item.PackageMultiplier > 0 ? item.PackageMultiplier : 1),
                        CurrentQuantity = 0,
                        TrackSerialNumbers = item.NewProductTrackSerials,
                        HasExpiryDate = item.NewProductHasExpiry,
                        BranchId = branchId,
                        InsertDate = _clock.UtcNow,
                        DefaultShelfLocation = item.ShelfLocation?.Trim()
                    };

                    await _context.Products.AddAsync(product);
                    await _context.SaveChangesAsync();

                    await _context.Inventories.AddAsync(new Inventory
                    {
                        ProductId = product.Id,
                        BranchId = branchId,
                        Quantity = 0,
                        MinStock = 5,
                        MaxStock = 500,
                        InsertDate = _clock.UtcNow
                    });
                    await _context.SaveChangesAsync();

                    if (item.PackageMultiplier > 1 && !string.IsNullOrWhiteSpace(item.PurchaseUnitName))
                    {
                        await _context.ProductPackages.AddAsync(new ProductPackage
                        {
                            ProductId = product.Id,
                            BranchId = branchId,
                            Name = item.PurchaseUnitName.Trim(),
                            Multiplier = item.PackageMultiplier,
                            InsertDate = _clock.UtcNow
                        });
                        await _context.SaveChangesAsync();
                    }
                }

                if (product == null)
                    throw new Exception("بيانات الصنف غير صالحة أو غير محددة.");

                if (product.HasExpiryDate && !item.ExpiryDate.HasValue)
                    throw new Exception($"الصنف '{product.Name}' يتطلب إدخال تاريخ انتهاء الصلاحية.");

                decimal multiplier = item.PackageMultiplier > 0 ? item.PackageMultiplier : 1;
                decimal baseQuantity = item.Quantity * multiplier;
                decimal itemTotal = item.Quantity * item.UnitCost;
                decimal costPerBaseUnit = baseQuantity > 0 ? (itemTotal / baseQuantity) : item.UnitCost;

                // Serial numbers validation & preparation
                List<string> cleanedSerials = (item.SerialNumbers ?? new List<string>())
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim())
                    .ToList();

                if (product.TrackSerialNumbers)
                {
                    if (baseQuantity % 1 != 0)
                        throw new Exception($"الصنف '{product.Name}' يتطلب أرقاماً تسلسلية ولا يقبل كميات كسرية ({baseQuantity}).");

                    int expectedCount = (int)baseQuantity;
                    var distinctSerials = cleanedSerials.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (distinctSerials.Count != cleanedSerials.Count)
                        throw new Exception($"توجد أرقام تسلسلية مكررة ضمن بند الصنف '{product.Name}'.");

                    if (distinctSerials.Count != expectedCount)
                    {
                        if (!item.CompleteSerialsLater || !canCompleteSerialsLater)
                            throw new Exception($"الصنف '{product.Name}' يتطلب إدخال {expectedCount} رقم تسلسلي (تم إدخال {distinctSerials.Count} فقط).");
                        if (distinctSerials.Count > expectedCount)
                            throw new Exception($"عدد السيريالات المدخلة ({distinctSerials.Count}) يتجاوز الكمية المشتراة ({expectedCount}).");
                    }

                    if (distinctSerials.Any())
                    {
                        var dupInDb = await _context.ProductItems.IgnoreQueryFilters()
                            .Where(pi => pi.BranchId == branchId && !pi.IsDeleted && distinctSerials.Contains(pi.SerialNumber))
                            .Select(pi => pi.SerialNumber)
                            .ToListAsync();
                        if (dupInDb.Any())
                            throw new Exception($"السيريالات التالية مسجلة بالفعل في المخزن: {string.Join(", ", dupInDb.Take(5))}");
                    }
                    cleanedSerials = distinctSerials;
                }

                // Batch Code: {SKU}-{yyyyMMdd}-{seq}
                var dateStr = receivedDate.ToString("yyyyMMdd");
                var seq = await _context.ProductBatches.CountAsync(b => b.ProductId == product.Id && b.ReceivedDate.Date == receivedDate.Date) + 1;
                string batchCode = $"{product.SKU}-{dateStr}-{seq:D2}";
                string shelf = !string.IsNullOrWhiteSpace(item.ShelfLocation) ? item.ShelfLocation.Trim() : (product.DefaultShelfLocation ?? "الرف الرئيسي");

                var batch = new ProductBatch
                {
                    BranchId = branchId,
                    ProductId = product.Id,
                    BatchCode = batchCode,
                    ReceivedDate = receivedDate,
                    ExpiryDate = item.ExpiryDate.HasValue ? DateTime.SpecifyKind(item.ExpiryDate.Value, DateTimeKind.Utc) : null,
                    CostPerBaseUnit = costPerBaseUnit,
                    QuantityReceived = baseQuantity,
                    QuantityRemaining = baseQuantity,
                    ShelfLocation = shelf,
                    Notes = $"فاتورة شراء #{purchase.InvoiceNumber}",
                    InsertDate = _clock.UtcNow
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
                    InsertDate = _clock.UtcNow
                };
                await _context.PurchaseItems.AddAsync(purchaseItem);
                await _context.SaveChangesAsync();

                // Persist serial units linked to this Batch and PurchaseItem
                if (product.TrackSerialNumbers && cleanedSerials.Any())
                {
                    foreach (var sn in cleanedSerials)
                    {
                        await _context.ProductItems.AddAsync(new ProductItem
                        {
                            BranchId = branchId,
                            ProductId = product.Id,
                            BatchId = batch.Id,
                            PurchaseItemId = purchaseItem.Id,
                            SerialNumber = sn,
                            QRCode = sn,
                            Status = ProductItemStatus.InStock,
                            Notes = $"توريد فاتورة شراء #{purchase.InvoiceNumber}",
                            InsertDate = _clock.UtcNow,
                            InsertUserCode = currentUserName
                        });
                    }
                }

                // Update product quantity and pricing
                var qtyBefore = product.CurrentQuantity;
                product.CurrentQuantity += baseQuantity;
                product.CostPrice = costPerBaseUnit;
                if (!string.IsNullOrWhiteSpace(shelf))
                    product.DefaultShelfLocation = shelf;

                if (item.UpdateSellingPrice && item.NewSellingPrice.HasValue && item.NewSellingPrice.Value > 0)
                    product.SellingPrice = item.NewSellingPrice.Value;

                var inventory = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branchId && !i.IsDeleted);
                if (inventory != null)
                {
                    inventory.Quantity = product.CurrentQuantity;
                    inventory.LastUpdate = _clock.UtcNow;
                }

                await _context.StockMovements.AddAsync(new StockMovement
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
                    MovementDate = _clock.UtcNow,
                    UserName = currentUserName,
                    InsertDate = _clock.UtcNow
                });

                createdBatchesInfo.Add(new { ProductId = product.Id, ProductName = product.Name, BatchId = batch.Id, BatchCode = batch.BatchCode, Quantity = baseQuantity });
            }

            if (remainingBalance > 0)
                supplier.CurrentBalance += remainingBalance;

            if (paidAmount > 0)
            {
                var purchaseSplits = (dto.Splits != null && dto.Splits.Any(s => s.Amount > 0))
                    ? dto.Splits.Where(s => s.Amount > 0).ToList()
                    : new List<Contracts.DTOs.Finance.PaymentSplitDto>
                    {
                        new Contracts.DTOs.Finance.PaymentSplitDto
                        {
                            Method = PaymentMethod.Cash,
                            Amount = paidAmount,
                            FinancialAccountId = dto.FinancialAccountId
                        }
                    };

                var activeDrawer = await _context.DailyClosings
                    .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

                foreach (var split in purchaseSplits)
                {
                    FinancialAccount? account = null;
                    if (split.FinancialAccountId.HasValue && split.FinancialAccountId.Value > 0)
                        account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == split.FinancialAccountId.Value && a.BranchId == branchId);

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
                        var balanceBefore = account.CurrentBalance;
                        account.CurrentBalance -= split.Amount;

                        await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                        {
                            BranchId = branchId,
                            AccountId = account.Id,
                            TransactionType = FinancialTransactionType.Expense,
                            Amount = split.Amount,
                            BalanceBefore = balanceBefore,
                            BalanceAfter = account.CurrentBalance,
                            TransactionDate = _clock.UtcNow,
                            Reference = $"سداد فاتورة مشتريات #{purchase.InvoiceNumber}",
                            PurchaseId = purchase.Id,
                            Notes = $"شراء أصناف من المورد: {supplier.CompanyName} (طريقة السداد: {split.Method})",
                            UserName = currentUserName,
                            InsertDate = _clock.UtcNow
                        });
                    }

                    await _context.Expenses.AddAsync(new Expense
                    {
                        BranchId = branchId,
                        ExpenseType = ExpenseType.SupplierPurchase,
                        Amount = split.Amount,
                        ExpenseDate = purchase.PurchaseDate,
                        PaymentMethod = split.Method,
                        SupplierId = supplier.Id,
                        SupplierName = supplier.CompanyName,
                        InvoiceNumber = purchase.InvoiceNumber,
                        Notes = $"فاتورة شراء بضاعة ومخزون #{purchase.InvoiceNumber} - المورد: {supplier.CompanyName} ({split.Method})",
                        UserName = currentUserName,
                        InsertDate = _clock.UtcNow
                    });

                    if (split.Method == PaymentMethod.Cash && activeDrawer != null)
                    {
                        activeDrawer.TotalCashOut += split.Amount;
                        activeDrawer.ExpectedCash -= split.Amount;
                        activeDrawer.LastUpdate = _clock.UtcNow;
                    }
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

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
                ReturnMessage = "تم اعتماد فاتورة الشراء وتوريد البضاعة للمخزون وتحديث الخزينة بنجاح.",
                SingleObject = new
                {
                    purchase.Id,
                    purchase.InvoiceNumber,
                    TotalAmount = totalAmount,
                    RemainingBalance = remainingBalance,
                    IsDraft = false,
                    Batches = createdBatchesInfo
                }
            });
        }
        catch (DbUpdateException dbEx)
        {
            await transaction.RollbackAsync();
            var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.DataBaseFauiler,
                IsDone = false,
                ReturnMessage = $"حدث خطأ في قاعدة البيانات أثناء حفظ فاتورة الشراء: {innerMsg}"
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
            await file.CopyToAsync(stream);

        var relativeUrl = $"/uploads/invoices/{uniqueFileName}";
        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تم رفع صورة الفاتورة بنجاح.",
            SingleObject = new { FileUrl = relativeUrl }
        });
    }

    private static PurchaseDto MapToDto(Purchase p)
    {
        var dto = new PurchaseDto
        {
            Id = p.Id,
            InvoiceNumber = p.InvoiceNumber,
            SupplierInvoiceNumber = p.SupplierInvoiceNumber,
            PurchaseDate = p.PurchaseDate,
            ReceivedDate = p.ReceivedDate,
            DueDate = p.DueDate,
            IsDraft = p.IsDraft,
            PostedDate = p.PostedDate,
            SupplierId = p.SupplierId,
            SupplierName = p.Supplier?.CompanyName ?? "—",
            SubTotal = p.SubTotal,
            DiscountAmount = p.DiscountAmount,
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
                BaseQuantity = i.BaseQuantity,
                UnitCost = i.UnitCost,
                CostPerBaseUnit = i.CostPerBaseUnit,
                PurchaseUnit = i.PurchaseUnit,
                TotalCost = i.TotalCost,
                BatchId = i.BatchId,
                BatchCode = i.Batch?.BatchCode,
                Notes = i.Notes
            }).ToList()
        };

        if (p.IsDraft && !dto.Items.Any() && !string.IsNullOrWhiteSpace(p.DraftPayloadJson))
        {
            try
            {
                var draftPayload = JsonSerializer.Deserialize<PurchaseCreateDto>(p.DraftPayloadJson);
                if (draftPayload?.Items != null)
                {
                    dto.ItemsCount = draftPayload.Items.Count;
                    dto.Items = draftPayload.Items.Select(di => new PurchaseItemDto
                    {
                        ProductId = di.ProductId ?? 0,
                        ProductName = di.NewProductName ?? $"صنف #{di.ProductId}",
                        Unit = di.NewProductBaseUnit ?? "قطعة",
                        Quantity = di.Quantity,
                        BaseQuantity = di.Quantity * (di.PackageMultiplier > 0 ? di.PackageMultiplier : 1),
                        UnitCost = di.UnitCost,
                        PurchaseUnit = di.PurchaseUnitName,
                        TotalCost = di.Quantity * di.UnitCost
                    }).ToList();
                }
            }
            catch { }
        }

        return dto;
    }
}
