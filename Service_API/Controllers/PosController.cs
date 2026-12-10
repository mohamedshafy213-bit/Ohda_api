using Contracts.DTOs.Pos;
using Contracts.Interfaces.Services;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.Services;
using Service_API.Filters;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class PosController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IInventoryAllocationService _allocationService;
    private readonly IBranchClock _clock;

    public PosController(RepositoryContext context, IInventoryAllocationService allocationService, IBranchClock? clock = null)
    {
        _context = context;
        _allocationService = allocationService;
        _clock = clock ?? new BranchClock(context);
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

    [HttpGet("products")]
    public async Task<IActionResult> GetPosCatalog([FromQuery] string? q = null)
    {
        var branchId = GetCurrentBranchId();
        var localToday = await _clock.GetLocalTodayAsync(branchId);

        var productsQuery = _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Packages.Where(pk => !pk.IsDeleted))
            .Include(p => p.Batches.Where(b => !b.IsDeleted && b.QuantityRemaining > 0))
            .Where(p => p.BranchId == branchId && !p.IsDeleted);

        var rawProducts = await productsQuery
            .OrderByDescending(p => p.CurrentQuantity > 0)
            .ThenBy(p => p.Name)
            .ToListAsync();

        var serialCounts = await _context.ProductItems
            .AsNoTracking()
            .Where(pi => pi.BranchId == branchId && !pi.IsDeleted && pi.Status == ProductItemStatus.InStock)
            .GroupBy(pi => pi.ProductId)
            .Select(g => new { ProductId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProductId, x => x.Count);

        var items = rawProducts.Select(p =>
        {
            var nonExpiredBatches = p.Batches
                .Where(b => !b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > localToday)
                .ToList();

            decimal sellableQty = nonExpiredBatches.Any()
                ? nonExpiredBatches.Sum(b => b.QuantityRemaining)
                : (p.Batches.Any() ? 0 : p.CurrentQuantity);

            if (p.TrackSerialNumbers)
            {
                int inStockSerials = serialCounts.TryGetValue(p.Id, out int sc) ? sc : 0;
                sellableQty = Math.Min(sellableQty, inStockSerials);
            }

            var earliestExpiry = nonExpiredBatches
                .Where(b => b.ExpiryDate.HasValue)
                .OrderBy(b => b.ExpiryDate)
                .Select(b => b.ExpiryDate)
                .FirstOrDefault();

            int? daysToExp = earliestExpiry.HasValue
                ? (int)(earliestExpiry.Value.Date - localToday).TotalDays
                : null;

            int inStockSer = serialCounts.TryGetValue(p.Id, out int c) ? c : 0;
            int missingSerials = p.TrackSerialNumbers ? Math.Max(0, (int)p.CurrentQuantity - inStockSer) : 0;

            return new PosProductCatalogItemDto
            {
                Id = p.Id,
                Name = p.Name,
                NormalizedName = Service_API.Helpers.ArabicNormalizer.Normalize(p.Name),
                SKU = p.SKU,
                Barcode = p.Barcode,
                CategoryId = p.CategoryId,
                CategoryName = p.Category?.Name ?? "بدون تصنيف",
                Unit = p.Unit ?? "قطعة",
                CurrentQuantity = p.CurrentQuantity,
                SellableQuantity = sellableQty,
                MinQuantity = p.MinQuantity,
                UnitPrice = p.UnitPrice ?? 0m,
                CostPrice = p.PurchasePrice ?? 0m,
                IsUnpriced = !p.UnitPrice.HasValue || p.UnitPrice.Value <= 0,
                TrackSerialNumbers = p.TrackSerialNumbers,
                HasExpiryDate = p.HasExpiryDate,
                EarliestExpiryDate = earliestExpiry,
                DaysToExpiry = daysToExp,
                DefaultShelfLocation = nonExpiredBatches.OrderBy(b => b.ReceivedDate).FirstOrDefault()?.ShelfLocation ?? p.DefaultShelfLocation,
                MissingSerialsCount = missingSerials,
                Packages = p.Packages.Select(pk => new PosPackageOptionDto
                {
                    Id = pk.Id,
                    Name = pk.Name,
                    Multiplier = pk.Multiplier,
                    Barcode = pk.Barcode,
                    SalePrice = pk.SalePrice
                }).ToList()
            };
        }).ToList();

        if (!string.IsNullOrWhiteSpace(q))
        {
            var normQ = Service_API.Helpers.ArabicNormalizer.Normalize(q);
            items = items.Where(x =>
                x.NormalizedName.Contains(normQ) ||
                x.SKU.ToLowerInvariant().Contains(normQ) ||
                x.Barcode.ToLowerInvariant().Contains(normQ) ||
                x.Packages.Any(pk => !string.IsNullOrWhiteSpace(pk.Barcode) && pk.Barcode.ToLowerInvariant().Contains(normQ))
            ).ToList();
        }

        return Ok(new ListOfObjectsResponseModel<PosProductCatalogItemDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب كتالوج نقطة البيع بنجاح",
            Objects = items,
            TotalCount = items.Count
        });
    }

    [HttpPatch("products/{id}/price")]
    [Authorize(Roles = "Admin,Manager,Supervisor,SuperAdmin")]
    public async Task<IActionResult> QuickUpdateProductPrice([FromRoute] int id, [FromBody] QuickPriceUpdateDto dto)
    {
        if (dto.SellingPrice <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سعر البيع يجب أن يكون أكبر من صفر." });

        var branchId = GetCurrentBranchId();
        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && p.BranchId == branchId && !p.IsDeleted);
        if (product == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الصنف غير موجود." });

        product.UnitPrice = dto.SellingPrice;
        product.LastUpdate = _clock.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم تسعير الصنف '{product.Name}' بسعر {dto.SellingPrice:0.##} ج.م بنجاح."
        });
    }

    [HttpGet("invoices")]
    public async Task<IActionResult> GetInvoices([FromQuery] string? search = null, [FromQuery] DateTime? date = null)
    {
        var branchId = GetCurrentBranchId();
        var query = _context.PosInvoices
            .Include(i => i.Client)
            .Include(i => i.FinancialAccount)
            .Include(i => i.Items)
                .ThenInclude(it => it.Product)
            .Where(i => i.BranchId == branchId && !i.IsDeleted);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(i =>
                i.InvoiceNumber.ToLower().Contains(s) ||
                (i.Client != null && i.Client.Name.ToLower().Contains(s)) ||
                (i.Client != null && i.Client.Phone != null && i.Client.Phone.Contains(s))
            );
        }

        if (date.HasValue)
        {
            var localStart = DateTime.SpecifyKind(date.Value.Date, DateTimeKind.Unspecified);
            var start = await _clock.ToUtcAsync(branchId, localStart);
            var end = await _clock.ToUtcAsync(branchId, localStart.AddDays(1));
            query = query.Where(i => i.InvoiceDate >= start && i.InvoiceDate < end);
        }

        var invoices = await query
            .OrderByDescending(i => i.InvoiceDate)
            .Take(100)
            .Select(i => MapToDto(i))
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<PosInvoiceDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب فواتير نقطة البيع بنجاح",
            Objects = invoices
        });
    }

    [HttpGet("invoices/{id}")]
    public async Task<IActionResult> GetInvoiceById([FromRoute] int id)
    {
        var branchId = GetCurrentBranchId();
        var invoice = await _context.PosInvoices
            .Include(i => i.Client)
            .Include(i => i.FinancialAccount)
            .Include(i => i.Items)
                .ThenInclude(it => it.Product)
            .FirstOrDefaultAsync(i => i.Id == id && i.BranchId == branchId && !i.IsDeleted);

        if (invoice == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "فاتورة نقطة البيع غير موجودة." });

        return Ok(new SingleObjectResponseModel<PosInvoiceDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تفاصيل الفاتورة بنجاح",
            SingleObject = MapToDto(invoice)
        });
    }

    [HttpPost("sale")]
    [PostingGate]
    public async Task<IActionResult> CreateSale([FromBody] PosSaleCreateDto dto)
    {
        if (dto == null || dto.Items == null || !dto.Items.Any())
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "يجب إضافة صنف واحد على الأقل في سلة البيع."
            });
        }

        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "الكاشير";

        try
        {
            // Requirement G.2: Cash Drawer must be open
            var activeDrawer = await _context.DailyClosings
                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

            if (activeDrawer == null)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "لا يمكن إتمام عملية البيع: درج النقدية مغلق. يرجى فتح درج النقدية وبدء وردية العمل أولاً من شاشة المالية."
                });
            }

        // Requirement G.5: Sells products only, never services
        foreach (var it in dto.Items)
        {
            if (it.Quantity <= 0)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "الكمية المباعة يجب أن تكون أكبر من صفر."
                });
            }

            var product = await _context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == it.ProductId && !p.IsDeleted);
            if (product == null)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = $"الصنف #{it.ProductId} غير موجود أو تم حذفه."
                });
            }
            if (!product.UnitPrice.HasValue || product.UnitPrice.Value <= 0)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = $"الصنف '{product.Name}' مسجل بدون سعر بيع. يرجى تسعيره أولاً من شاشة الأصناف أو نقطة البيع قبل بيعه."
                });
            }
        }

        // Credit payment requires a registered client
        bool isCredit = (int)dto.PaymentMethod == 5;
        Client? client = null;
        if (dto.ClientId.HasValue && dto.ClientId.Value > 0)
        {
            client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == dto.ClientId.Value && !c.IsDeleted);
        }

        if (isCredit && client == null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "البيع الآجل (على الحساب) يتطلب اختيار عميل مسجل في النظام."
            });
        }

        // Prepare Allocation Request
        var allocationRequests = dto.Items.Select(it => new Contracts.DTOs.Inventory.SalePostingItemRequest
        {
            ProductId = it.ProductId,
            Quantity = it.Quantity,
            PackageId = it.PackageId,
            PackageMultiplier = it.PackageMultiplier > 0 ? it.PackageMultiplier : 1m,
            UnitName = it.UnitName,
            SerialNumbers = it.SerialNumbers
        }).ToList();

        // Inventory allocation, invoice lines, payments and drawer balances are one posting.
        // Keep them in the same database transaction so a failure cannot leave stock or
        // financial balances changed without a complete invoice.
        await using var postingTransaction = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync()
            : null;

        // Step 1: Pre-allocate stock via Centralized Engine
        var localNow = await _clock.GetLocalNowAsync(branchId);
        var localDayStart = DateTime.SpecifyKind(localNow.Date, DateTimeKind.Unspecified);
        var dayStartUtc = await _clock.ToUtcAsync(branchId, localDayStart);
        var dayEndUtc = await _clock.ToUtcAsync(branchId, localDayStart.AddDays(1));
        string datePrefix = localNow.ToString("yyyyMMdd");
        int countToday = await _context.PosInvoices.CountAsync(i => i.BranchId == branchId && i.InvoiceDate >= dayStartUtc && i.InvoiceDate < dayEndUtc);
        string invoiceNumber = $"POS-{datePrefix}-{(countToday + 1):D4}";

        var allocResult = await _allocationService.AllocateAndDeductSaleAsync(
            branchId,
            allocationRequests,
            "POS",
            0, // Updated right after saving invoice
            $"فاتورة مبيعات {invoiceNumber}",
            client != null ? $"{client.Name} ({client.Phone})" : "عميل نقدي",
            userName
        );

        if (!allocResult.Success)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = allocResult.ErrorMessage ?? "فشل صرف البضاعة من المخزن."
            });
        }

        // Determine destination Financial Account
        FinancialAccount? account = null;
        if (!isCredit)
        {
            if (dto.FinancialAccountId.HasValue && dto.FinancialAccountId.Value > 0)
            {
                account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.FinancialAccountId.Value && a.BranchId == branchId && !a.IsDeleted);
            }
            if (account == null)
            {
                // Fallback to active drawer account or main cashbox
                account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == activeDrawer.AccountId && !a.IsDeleted)
                       ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);
            }
        }

        // Calculate Totals
        decimal totalAmount = dto.Items.Sum(it => it.Quantity * it.UnitPrice - it.Discount);
        decimal netAmount = Math.Max(0, totalAmount - dto.DiscountAmount + dto.TaxAmount);

        bool isSplit = dto.SplitCashAmount.HasValue && dto.SplitCashAmount.Value > 0 &&
                       dto.SplitBankAmount.HasValue && dto.SplitBankAmount.Value > 0;

        var (effectiveBusinessUtc, _, _, _) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId);

        var invoice = new PosInvoice
        {
            BranchId = branchId,
            InvoiceNumber = invoiceNumber,
            InvoiceDate = effectiveBusinessUtc,
            ClientId = client?.Id,
            DailyClosingId = activeDrawer.Id,
            FinancialAccountId = account?.Id,
            TotalAmount = totalAmount,
            DiscountAmount = dto.DiscountAmount,
            TaxAmount = dto.TaxAmount,
            NetAmount = netAmount,
            PaidAmount = isCredit ? 0 : netAmount,
            PaymentMethod = isSplit ? PaymentMethod.Other : dto.PaymentMethod,
            TotalCostOfGoodsSold = allocResult.TotalCostOfGoodsSold,
            Notes = isSplit 
                ? ((!string.IsNullOrWhiteSpace(dto.Notes) ? dto.Notes + " | " : "") + $"سداد مجزأ: {dto.SplitCashAmount.Value:0.00} كاش + {dto.SplitBankAmount.Value:0.00} فيزا/بنك")
                : dto.Notes,
            CreatedByUserName = userName,
            InsertDate = effectiveBusinessUtc
        };

        await _context.PosInvoices.AddAsync(invoice);
        await _context.SaveChangesAsync();

        // Create Invoice Line Items with batch allocations
        foreach (var it in dto.Items)
        {
            var matchingAlloc = allocResult.Allocations.FirstOrDefault(a => a.ProductId == it.ProductId);
            var itemProduct = await _context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == it.ProductId);

            var lineItem = new PosInvoiceItem
            {
                BranchId = branchId,
                PosInvoiceId = invoice.Id,
                ProductId = it.ProductId,
                PackageId = it.PackageId,
                UnitName = it.UnitName ?? itemProduct?.Unit ?? "قطعة",
                PackageMultiplier = it.PackageMultiplier > 0 ? it.PackageMultiplier : 1m,
                Quantity = it.Quantity,
                BaseQuantity = it.Quantity * (it.PackageMultiplier > 0 ? it.PackageMultiplier : 1m),
                UnitPrice = it.UnitPrice,
                CostPrice = matchingAlloc?.CostPerBaseUnit ?? itemProduct?.CostPrice ?? 0,
                Discount = it.Discount,
                TotalPrice = (it.Quantity * it.UnitPrice) - it.Discount,
                AllocatedBatchId = matchingAlloc?.BatchId,
                BatchCode = matchingAlloc?.BatchCode,
                ShelfLocation = matchingAlloc?.ShelfLocation ?? itemProduct?.DefaultShelfLocation,
                InsertDate = _clock.UtcNow
            };
            await _context.PosInvoiceItems.AddAsync(lineItem);
            await _context.SaveChangesAsync();

            if (it.SerialNumbers != null && it.SerialNumbers.Any())
            {
                var soldSerials = await _context.ProductItems
                    .Where(pi => pi.BranchId == branchId && pi.ProductId == it.ProductId && it.SerialNumbers.Contains(pi.SerialNumber))
                    .ToListAsync();
                foreach (var pi in soldSerials)
                {
                    pi.PosInvoiceItemId = lineItem.Id;
                    pi.ClientId = client?.Id;
                }
            }
        }

        // Financial & Cash Drawer updates
        if (isSplit)
        {
            var cashPortion = dto.SplitCashAmount!.Value;
            var bankPortion = dto.SplitBankAmount!.Value;

            // 1. Credit Cashbox
            var cashAcc = await _context.FinancialAccounts
                .FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive && !a.IsDeleted);
            if (cashAcc != null)
            {
                cashAcc.CurrentBalance += cashPortion;
                cashAcc.LastUpdate = _clock.UtcNow;
                await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = cashAcc.Id,
                    TransactionType = FinancialTransactionType.Income,
                    Amount = cashPortion,
                    BalanceAfter = cashAcc.CurrentBalance,
                    TransactionDate = effectiveBusinessUtc,
                    Reference = invoiceNumber,
                    Notes = $"متحصلات مبيعات POS (جزء نقدي/كاش) - فاتورة {invoiceNumber}",
                    UserName = userName,
                    InsertDate = effectiveBusinessUtc
                });
            }

            // 2. Credit Bank Account
            var bankAcc = await _context.FinancialAccounts
                .FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.BankAccount && a.IsActive && !a.IsDeleted);
            if (bankAcc != null)
            {
                bankAcc.CurrentBalance += bankPortion;
                bankAcc.LastUpdate = _clock.UtcNow;
                await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = bankAcc.Id,
                    TransactionType = FinancialTransactionType.Income,
                    Amount = bankPortion,
                    BalanceAfter = bankAcc.CurrentBalance,
                    TransactionDate = effectiveBusinessUtc,
                    Reference = invoiceNumber,
                    Notes = $"متحصلات مبيعات POS (جزء فيزا/بنك) - فاتورة {invoiceNumber}",
                    UserName = userName,
                    InsertDate = effectiveBusinessUtc
                });
            }

            // 3. Update Drawer channels
            activeDrawer.TotalCashIn += cashPortion;
            activeDrawer.ExpectedCash += cashPortion;
            activeDrawer.TotalVisaIn += bankPortion;
            activeDrawer.ExpectedVisa += bankPortion;
            activeDrawer.LastUpdate = _clock.UtcNow;
        }
        else if (!isCredit)
        {
            if (account != null)
            {
                account.CurrentBalance += netAmount;
                account.LastUpdate = _clock.UtcNow;

                await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = account.Id,
                    TransactionType = FinancialTransactionType.Income,
                    Amount = netAmount,
                    BalanceAfter = account.CurrentBalance,
                    TransactionDate = effectiveBusinessUtc,
                    Reference = invoiceNumber,
                    Notes = $"متحصلات مبيعات نقطة بيع (POS) - فاتورة {invoiceNumber}",
                    UserName = userName,
                    InsertDate = effectiveBusinessUtc
                });
            }

            if (dto.PaymentMethod == PaymentMethod.Cash)
            {
                activeDrawer.TotalCashIn += netAmount;
                activeDrawer.ExpectedCash += netAmount;
            }
            else if (dto.PaymentMethod == PaymentMethod.Card || dto.PaymentMethod == PaymentMethod.BankTransfer)
            {
                activeDrawer.TotalVisaIn += netAmount;
                activeDrawer.ExpectedVisa += netAmount;
            }
            else if (dto.PaymentMethod == PaymentMethod.InstaPay)
            {
                activeDrawer.TotalInstaPayIn += netAmount;
                activeDrawer.ExpectedInstaPay += netAmount;
            }
            activeDrawer.LastUpdate = _clock.UtcNow;
        }
        else if (client != null)
        {
            // Add debt to client balance
            client.CurrentBalance += netAmount;
            client.LastUpdate = _clock.UtcNow;
        }

        await _context.SaveChangesAsync();
        if (postingTransaction != null)
            await postingTransaction.CommitAsync();

        var loadedInvoice = await _context.PosInvoices
            .Include(i => i.Client)
            .Include(i => i.FinancialAccount)
            .Include(i => i.Items)
                .ThenInclude(it => it.Product)
            .FirstOrDefaultAsync(i => i.Id == invoice.Id);

        return Ok(new SingleObjectResponseModel<PosInvoiceDto>
        {
            IsDone = true,
            ReturnMessage = $"تم حفظ فاتورة البيع #{invoiceNumber} وصرف الأصناف بنجاح.",
            SingleObject = MapToDto(loadedInvoice!)
        });
    }
    catch (DbUpdateException dbEx)
    {
        var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
        return BadRequest(new SingleObjectResponseModel
        {
            IsDone = false,
            ReturnMessage = $"تعذر إتمام عملية البيع بقاعدة البيانات: {innerMsg}"
        });
    }
    catch (Exception ex)
    {
        return BadRequest(new SingleObjectResponseModel
        {
            IsDone = false,
            ReturnMessage = $"حدث خطأ أثناء حفظ فاتورة البيع: {ex.Message}"
        });
    }
}

    [HttpPost("refund")]
    [PostingGate]
    public async Task<IActionResult> RefundSale([FromBody] PosRefundDto dto)
    {
        if (dto == null || dto.Items == null || !dto.Items.Any())
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى تحديد الأصناف المراد إرجاعها." });
        }

        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "الكاشير";

        try
        {
            var invoice = await _context.PosInvoices
            .Include(i => i.Client)
            .Include(i => i.Items)
            .FirstOrDefaultAsync(i => i.Id == dto.PosInvoiceId && i.BranchId == branchId && !i.IsDeleted);

        if (invoice == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "فاتورة البيع غير موجودة." });

        decimal totalRefundAmount = 0m;

        foreach (var refundItem in dto.Items)
        {
            var line = invoice.Items.FirstOrDefault(it => it.Id == refundItem.PosInvoiceItemId && !it.IsDeleted);
            if (line == null)
            {
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"بند الفاتورة #{refundItem.PosInvoiceItemId} غير موجود." });
            }

            decimal remainingAllowed = line.Quantity - line.ReturnedQuantity;
            if (refundItem.QuantityToRefund <= 0 || refundItem.QuantityToRefund > remainingAllowed)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = $"الكمية المرتجعة غير صحيحة. المتاح للإرجاع من هذا البند: {remainingAllowed}."
                });
            }

            decimal lineBaseQty = refundItem.QuantityToRefund * (line.PackageMultiplier > 0 ? line.PackageMultiplier : 1m);
            decimal itemRefundVal = refundItem.QuantityToRefund * line.UnitPrice;
            totalRefundAmount += itemRefundVal;

            line.ReturnedQuantity += refundItem.QuantityToRefund;

            // Restore to original batch via centralized service
            await _allocationService.RestoreCustomerReturnAsync(
                branchId,
                line.ProductId,
                lineBaseQty,
                line.AllocatedBatchId,
                invoice.Id,
                $"مرتجع فاتورة {invoice.InvoiceNumber}",
                userName
            );
        }

        // Refund financial effect
        if (dto.RefundMethod == RefundMethod.CashRefund)
        {
            var activeDrawer = await _context.DailyClosings
                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

            if (activeDrawer != null)
            {
                activeDrawer.TotalCashOut += totalRefundAmount;
                activeDrawer.ExpectedCash = Math.Max(0, activeDrawer.ExpectedCash - totalRefundAmount);
                activeDrawer.LastUpdate = _clock.UtcNow;
            }

            var account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);
            if (account != null)
            {
                account.CurrentBalance -= totalRefundAmount;
                account.LastUpdate = _clock.UtcNow;

                await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = account.Id,
                    TransactionType = FinancialTransactionType.Expense,
                    Amount = totalRefundAmount,
                    BalanceAfter = account.CurrentBalance,
                    TransactionDate = _clock.UtcNow,
                    Reference = $"REFUND-{invoice.InvoiceNumber}",
                    Notes = $"استرداد نقدي لمرتجع مبيعات - فاتورة {invoice.InvoiceNumber}",
                    UserName = userName,
                    InsertDate = _clock.UtcNow
                });
            }
        }
        else if (dto.RefundMethod == RefundMethod.AccountBalance && invoice.ClientId.HasValue)
        {
            var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == invoice.ClientId.Value && !c.IsDeleted);
            if (client != null)
            {
                client.CurrentBalance -= totalRefundAmount;
                client.LastUpdate = _clock.UtcNow;
            }
        }

        invoice.IsReturned = invoice.Items.All(it => it.ReturnedQuantity >= it.Quantity);
        invoice.LastUpdate = _clock.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم إتمام استرجاع البضاعة واسترداد مبلغ {totalRefundAmount:N2} ج.م بنجاح."
        });
    }
    catch (DbUpdateException dbEx)
    {
        var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
        return BadRequest(new SingleObjectResponseModel
        {
            IsDone = false,
            ReturnMessage = $"تعذر إتمام عملية الاسترجاع بقاعدة البيانات: {innerMsg}"
        });
    }
    catch (Exception ex)
    {
        return BadRequest(new SingleObjectResponseModel
        {
            IsDone = false,
            ReturnMessage = $"حدث خطأ أثناء استرجاع البضاعة: {ex.Message}"
        });
    }
}

    private static PosInvoiceDto MapToDto(PosInvoice i)
    {
        return new PosInvoiceDto
        {
            Id = i.Id,
            InvoiceNumber = i.InvoiceNumber,
            InvoiceDate = i.InvoiceDate,
            ClientId = i.ClientId,
            ClientName = i.Client?.Name,
            ClientPhone = i.Client?.Phone,
            DailyClosingId = i.DailyClosingId,
            FinancialAccountId = i.FinancialAccountId,
            FinancialAccountName = i.FinancialAccount?.Name,
            TotalAmount = i.TotalAmount,
            DiscountAmount = i.DiscountAmount,
            TaxAmount = i.TaxAmount,
            NetAmount = i.NetAmount,
            PaidAmount = i.PaidAmount,
            PaymentMethod = i.PaymentMethod,
            TotalCostOfGoodsSold = i.TotalCostOfGoodsSold,
            ReturnedAmount = i.ReturnedAmount,
            IsReturned = i.IsReturned,
            DocumentToken = i.DocumentToken,
            Notes = i.Notes,
            CreatedByUserName = i.CreatedByUserName,
            Items = i.Items.Where(it => !it.IsDeleted).Select(it => new PosInvoiceItemDto
            {
                Id = it.Id,
                ProductId = it.ProductId,
                ProductName = it.Product?.Name ?? $"صنف #{it.ProductId}",
                ProductCode = it.Product?.SKU,
                Barcode = it.Product?.Barcode,
                PackageId = it.PackageId,
                UnitName = it.UnitName,
                PackageMultiplier = it.PackageMultiplier,
                Quantity = it.Quantity,
                BaseQuantity = it.BaseQuantity,
                UnitPrice = it.UnitPrice,
                CostPrice = it.CostPrice,
                Discount = it.Discount,
                TotalPrice = it.TotalPrice,
                AllocatedBatchId = it.AllocatedBatchId,
                BatchCode = it.BatchCode,
                ShelfLocation = it.ShelfLocation,
                ReturnedQuantity = it.ReturnedQuantity
            }).ToList()
        };
    }
}
