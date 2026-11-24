using Contracts.DTOs.Pos;
using Contracts.Interfaces.Services;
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
public class PosController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IInventoryAllocationService _allocationService;

    public PosController(RepositoryContext context, IInventoryAllocationService allocationService)
    {
        _context = context;
        _allocationService = allocationService;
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
            var start = DateTime.SpecifyKind(date.Value.Date, DateTimeKind.Utc);
            var end = start.AddDays(1);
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
            UnitName = it.UnitName
        }).ToList();

        // Step 1: Pre-allocate stock via Centralized Engine
        string datePrefix = DateTime.UtcNow.ToString("yyyyMMdd");
        int countToday = await _context.PosInvoices.CountAsync(i => i.BranchId == branchId && i.InvoiceDate >= DateTime.UtcNow.Date);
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

        var invoice = new PosInvoice
        {
            BranchId = branchId,
            InvoiceNumber = invoiceNumber,
            InvoiceDate = DateTime.UtcNow,
            ClientId = client?.Id,
            DailyClosingId = activeDrawer.Id,
            FinancialAccountId = account?.Id,
            TotalAmount = totalAmount,
            DiscountAmount = dto.DiscountAmount,
            TaxAmount = dto.TaxAmount,
            NetAmount = netAmount,
            PaidAmount = isCredit ? 0 : netAmount,
            PaymentMethod = dto.PaymentMethod,
            TotalCostOfGoodsSold = allocResult.TotalCostOfGoodsSold,
            Notes = dto.Notes,
            CreatedByUserName = userName,
            InsertDate = DateTime.UtcNow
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
                InsertDate = DateTime.UtcNow
            };
            await _context.PosInvoiceItems.AddAsync(lineItem);
        }

        // Financial & Cash Drawer updates
        if (!isCredit)
        {
            if (account != null)
            {
                account.CurrentBalance += netAmount;
                account.LastUpdate = DateTime.UtcNow;

                await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = account.Id,
                    TransactionType = FinancialTransactionType.Income,
                    Amount = netAmount,
                    BalanceAfter = account.CurrentBalance,
                    TransactionDate = DateTime.UtcNow,
                    Reference = invoiceNumber,
                    Notes = $"متحصلات مبيعات نقطة بيع (POS) - فاتورة {invoiceNumber}",
                    UserName = userName,
                    InsertDate = DateTime.UtcNow
                });
            }

            if (dto.PaymentMethod == PaymentMethod.Cash)
            {
                activeDrawer.TotalCashIn += netAmount;
                activeDrawer.ExpectedCash += netAmount;
                activeDrawer.LastUpdate = DateTime.UtcNow;
            }
        }
        else if (client != null)
        {
            // Add debt to client balance
            client.CurrentBalance += netAmount;
            client.LastUpdate = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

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

    [HttpPost("refund")]
    public async Task<IActionResult> RefundSale([FromBody] PosRefundDto dto)
    {
        if (dto == null || dto.Items == null || !dto.Items.Any())
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى تحديد الأصناف المراد إرجاعها." });
        }

        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "الكاشير";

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
                activeDrawer.LastUpdate = DateTime.UtcNow;
            }

            var account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);
            if (account != null)
            {
                account.CurrentBalance -= totalRefundAmount;
                account.LastUpdate = DateTime.UtcNow;

                await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = account.Id,
                    TransactionType = FinancialTransactionType.Expense,
                    Amount = totalRefundAmount,
                    BalanceAfter = account.CurrentBalance,
                    TransactionDate = DateTime.UtcNow,
                    Reference = $"REFUND-{invoice.InvoiceNumber}",
                    Notes = $"استرداد نقدي لمرتجع مبيعات - فاتورة {invoice.InvoiceNumber}",
                    UserName = userName,
                    InsertDate = DateTime.UtcNow
                });
            }
        }
        else if (dto.RefundMethod == RefundMethod.AccountBalance && invoice.ClientId.HasValue)
        {
            var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == invoice.ClientId.Value && !c.IsDeleted);
            if (client != null)
            {
                client.CurrentBalance -= totalRefundAmount;
                client.LastUpdate = DateTime.UtcNow;
            }
        }

        invoice.IsReturned = invoice.Items.All(it => it.ReturnedQuantity >= it.Quantity);
        invoice.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم إتمام استرجاع البضاعة واسترداد مبلغ {totalRefundAmount:N2} ج.م بنجاح."
        });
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
            IsReturned = i.IsReturned,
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
