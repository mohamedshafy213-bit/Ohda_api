using Contracts.DTOs.Return;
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
using System.Text.Json;
using Service_API.Filters;
using Service_API.Services;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ReturnsController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IInventoryAllocationService _allocationService;
    private readonly ISystemClock _clock;
    private readonly IRepositoryWrapper _repositoryWrapper;
    private readonly IBranchClock _branchClock;

    public ReturnsController(
        RepositoryContext context,
        IInventoryAllocationService allocationService,
        ISystemClock clock,
        IRepositoryWrapper repositoryWrapper,
        IBranchClock? branchClock = null)
    {
        _context = context;
        _allocationService = allocationService;
        _clock = clock;
        _repositoryWrapper = repositoryWrapper;
        _branchClock = branchClock ?? clock as IBranchClock ?? new BranchClock(context);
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
    public async Task<IActionResult> GetAll([FromQuery] ProductReturnType? returnType = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.ProductReturns
            .AsNoTracking()
            .Include(r => r.Supplier)
            .Include(r => r.Client)
            .Include(r => r.OriginalPurchase)
            .Include(r => r.OriginalJobCard)
            .Include(r => r.OriginalPosInvoice)
            .Include(r => r.FinancialAccount)
            .Include(r => r.Items)
                .ThenInclude(i => i.Product)
            .Where(r => r.BranchId == branchId && !r.IsDeleted);

        if (returnType.HasValue)
            query = query.Where(r => r.ReturnType == returnType.Value);

        var raw = await query.OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.Id).ToListAsync();
        var returns = raw.Select(MapToDto).ToList();

        return Ok(new ListOfObjectsResponseModel<ProductReturnDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Returns loaded successfully",
            Objects = returns,
            TotalCount = returns.Count
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var branchId = GetUserBranchId();
        var r = await _context.ProductReturns
            .AsNoTracking()
            .Include(x => x.Supplier)
            .Include(x => x.Client)
            .Include(x => x.OriginalPurchase)
            .Include(x => x.OriginalJobCard)
            .Include(x => x.OriginalPosInvoice)
            .Include(x => x.FinancialAccount)
            .Include(x => x.Items).ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branchId && !x.IsDeleted);

        if (r == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سند المرتجع غير موجود." });

        return Ok(new SingleObjectResponseModel<ProductReturnDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Return retrieved successfully",
            SingleObject = MapToDto(r)
        });
    }

    /// <summary>
    /// Universal invoice lookup for customer returns: matches opaque QR Token (branch-isolated),
    /// invoice number, sold product serial, product barcode/SKU, or customer name/phone/plate.
    /// </summary>
    [HttpGet("find-invoices")]
    public async Task<IActionResult> FindInvoicesForReturn([FromQuery] string? q = null, [FromQuery] int? clientId = null)
    {
        var branchId = GetUserBranchId();
        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId);
        int windowDays = branch?.ReturnWindowDays ?? 14;
        var utcNow = _clock.UtcNow;

        var term = q?.Trim() ?? string.Empty;
        var normTerm = Service_API.Helpers.ArabicNormalizer.Normalize(term);

        // 1. Direct opaque QR Token lookup (strict branch isolation!)
        var jobsQuery = _context.JobCards
            .AsNoTracking()
            .Include(j => j.Products).ThenInclude(p => p.Product)
            .Include(j => j.Services)
            .Where(j => j.BranchId == branchId && !j.IsDeleted && j.Status != JobCardStatus.Cancelled);

        var posQuery = _context.PosInvoices
            .AsNoTracking()
            .Include(p => p.Client)
            .Include(p => p.Items).ThenInclude(i => i.Product)
            .Where(p => p.BranchId == branchId && !p.IsDeleted);

        if (clientId.HasValue && clientId.Value > 0)
        {
            jobsQuery = jobsQuery.Where(j => j.ClientId == clientId.Value);
            posQuery = posQuery.Where(p => p.ClientId == clientId.Value);
        }

        if (!string.IsNullOrWhiteSpace(term))
        {
            // Check exact QR token match first
            var qrJob = await jobsQuery.FirstOrDefaultAsync(j => j.DocumentToken == term);
            var qrPos = await posQuery.FirstOrDefaultAsync(p => p.DocumentToken == term);
            if (qrJob != null || qrPos != null)
            {
                var exactResults = new List<ReturnableInvoiceSearchResultDto>();
                if (qrJob != null) exactResults.Add(await BuildJobCardReturnableAsync(qrJob, windowDays, utcNow));
                if (qrPos != null) exactResults.Add(await BuildPosReturnableAsync(qrPos, windowDays, utcNow));
                return Ok(new ListOfObjectsResponseModel<ReturnableInvoiceSearchResultDto> { IsDone = true, Objects = exactResults });
            }

            // Check exact sold serial number match
            var serialItem = await _context.ProductItems
                .AsNoTracking()
                .FirstOrDefaultAsync(pi => pi.BranchId == branchId && !pi.IsDeleted && pi.SerialNumber.ToLower() == term.ToLower() &&
                                           (pi.JobCardProductId.HasValue || pi.PosInvoiceItemId.HasValue));
            if (serialItem != null)
            {
                var serResults = new List<ReturnableInvoiceSearchResultDto>();
                if (serialItem.JobCardProductId.HasValue)
                {
                    var jp = await _context.JobCardProducts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == serialItem.JobCardProductId.Value);
                    if (jp != null)
                    {
                        var job = await jobsQuery.FirstOrDefaultAsync(j => j.Id == jp.JobCardId);
                        if (job != null) serResults.Add(await BuildJobCardReturnableAsync(job, windowDays, utcNow));
                    }
                }
                if (serialItem.PosInvoiceItemId.HasValue)
                {
                    var pit = await _context.PosInvoiceItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == serialItem.PosInvoiceItemId.Value);
                    if (pit != null)
                    {
                        var pos = await posQuery.FirstOrDefaultAsync(p => p.Id == pit.PosInvoiceId);
                        if (pos != null) serResults.Add(await BuildPosReturnableAsync(pos, windowDays, utcNow));
                    }
                }
                if (serResults.Any())
                    return Ok(new ListOfObjectsResponseModel<ReturnableInvoiceSearchResultDto> { IsDone = true, Objects = serResults });
            }

            // General search: invoice number, customer name, phone, car plate, or product barcode/SKU
            var matchedBarcodeProductIds = await _context.Products
                .AsNoTracking()
                .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                            (p.Barcode.ToLower() == term.ToLower() || p.SKU.ToLower() == term.ToLower()))
                .Select(p => p.Id)
                .ToListAsync();

            var jobsList = await jobsQuery.OrderByDescending(j => j.InsertDate).Take(100).ToListAsync();
            var posList = await posQuery.OrderByDescending(p => p.InvoiceDate).Take(100).ToListAsync();

            var matchedJobs = jobsList.Where(j =>
                j.JobNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                Service_API.Helpers.ArabicNormalizer.Normalize(j.CustomerName).Contains(normTerm) ||
                (j.CustomerPhone != null && j.CustomerPhone.Contains(term)) ||
                Service_API.Helpers.ArabicNormalizer.Normalize(j.CarPlate).Contains(normTerm) ||
                (matchedBarcodeProductIds.Any() && j.Products.Any(jp => jp.ProductId.HasValue && matchedBarcodeProductIds.Contains(jp.ProductId.Value)))
            ).Take(15).ToList();

            var matchedPos = posList.Where(p =>
                p.InvoiceNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (p.Client != null && Service_API.Helpers.ArabicNormalizer.Normalize(p.Client.Name).Contains(normTerm)) ||
                (p.Client?.Phone != null && p.Client.Phone.Contains(term)) ||
                (matchedBarcodeProductIds.Any() && p.Items.Any(it => matchedBarcodeProductIds.Contains(it.ProductId)))
            ).Take(15).ToList();

            var list = new List<ReturnableInvoiceSearchResultDto>();
            foreach (var j in matchedJobs) list.Add(await BuildJobCardReturnableAsync(j, windowDays, utcNow));
            foreach (var p in matchedPos) list.Add(await BuildPosReturnableAsync(p, windowDays, utcNow));

            return Ok(new ListOfObjectsResponseModel<ReturnableInvoiceSearchResultDto>
            {
                IsDone = true,
                Objects = list.OrderByDescending(x => x.InvoiceDate).ToList()
            });
        }
        else
        {
            var recentJobs = await jobsQuery.OrderByDescending(j => j.InsertDate).Take(10).ToListAsync();
            var recentPos = await posQuery.OrderByDescending(p => p.InvoiceDate).Take(10).ToListAsync();
            var list = new List<ReturnableInvoiceSearchResultDto>();
            foreach (var j in recentJobs) list.Add(await BuildJobCardReturnableAsync(j, windowDays, utcNow));
            foreach (var p in recentPos) list.Add(await BuildPosReturnableAsync(p, windowDays, utcNow));
            return Ok(new ListOfObjectsResponseModel<ReturnableInvoiceSearchResultDto>
            {
                IsDone = true,
                Objects = list.OrderByDescending(x => x.InvoiceDate).ToList()
            });
        }
    }

    [HttpGet("find-purchases")]
    public async Task<IActionResult> FindPurchasesForSupplierReturn([FromQuery] int? supplierId = null, [FromQuery] string? q = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.Purchases
            .AsNoTracking()
            .Include(p => p.Supplier)
            .Include(p => p.Items).ThenInclude(i => i.Product)
            .Include(p => p.Items).ThenInclude(i => i.Batch)
            .Where(p => p.BranchId == branchId && !p.IsDeleted && !p.IsDraft);

        if (supplierId.HasValue && supplierId.Value > 0)
            query = query.Where(p => p.SupplierId == supplierId.Value);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var s = q.Trim().ToLower();
            query = query.Where(p => p.InvoiceNumber.ToLower().Contains(s) ||
                                     (p.SupplierInvoiceNumber != null && p.SupplierInvoiceNumber.ToLower().Contains(s)) ||
                                     p.Supplier!.CompanyName.ToLower().Contains(s));
        }

        var list = await query.OrderByDescending(p => p.PurchaseDate).Take(25).ToListAsync();
        var batchIds = list.SelectMany(p => p.Items).Where(i => i.BatchId.HasValue).Select(i => i.BatchId!.Value).Distinct().ToList();
        var inStockSerialsByBatch = await _context.ProductItems
            .AsNoTracking()
            .Where(pi => pi.BranchId == branchId && !pi.IsDeleted && pi.Status == ProductItemStatus.InStock && pi.BatchId.HasValue && batchIds.Contains(pi.BatchId.Value))
            .GroupBy(pi => pi.BatchId!.Value)
            .ToDictionaryAsync(g => g.Key, g => g.Select(x => x.SerialNumber).ToList());

        var result = list.Select(p => new
        {
            PurchaseId = p.Id,
            p.InvoiceNumber,
            p.SupplierInvoiceNumber,
            p.PurchaseDate,
            p.SupplierId,
            SupplierName = p.Supplier?.CompanyName ?? "—",
            p.TotalAmount,
            Items = p.Items.Where(i => !i.IsDeleted && i.Batch != null && i.Batch.QuantityRemaining > 0).Select(i => new
            {
                PurchaseItemId = i.Id,
                i.ProductId,
                ProductName = i.Product?.Name ?? "—",
                Unit = i.Product?.Unit ?? "قطعة",
                BatchId = i.BatchId!.Value,
                BatchCode = i.Batch!.BatchCode,
                BatchRemaining = i.Batch.QuantityRemaining,
                CostPerBaseUnit = i.Batch.CostPerBaseUnit,
                TrackSerialNumbers = i.Product?.TrackSerialNumbers ?? false,
                AvailableSerials = inStockSerialsByBatch.TryGetValue(i.BatchId.Value, out var sers) ? sers : new List<string>()
            }).ToList()
        }).Where(x => x.Items.Any()).ToList();

        return Ok(new ListOfObjectsResponseModel<object>
        {
            IsDone = true,
            Objects = result.Cast<object>().ToList()
        });
    }

    [HttpPost]
    [PostingGate]
    public async Task<IActionResult> Create([FromBody] ProductReturnCreateDto dto)
    {
        if (dto.Items == null || !dto.Items.Any())
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى اختيار بند واحد على الأقل للمرتجع." });

        var branchId = GetUserBranchId();
        var currentUserName = User.Identity?.Name ?? "Admin";
        bool isManagerOrAdmin = User.IsInRole("SuperAdmin") || User.IsInRole("Admin") || User.IsInRole("Manager");
        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId);
        var utcNow = _clock.UtcNow;

        // Always enforce open-period posting date (never backdate into a closed month)
        var (postingDate, _, _, _) =
            await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _branchClock, branchId);
        var returnNumber = $"RET-{postingDate:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            if (dto.ReturnType == ProductReturnType.SupplierReturn)
            {
                if (!dto.OriginalPurchaseId.HasValue || dto.OriginalPurchaseId.Value <= 0)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مرتجع المورد يجب أن يكون مربوطاً بفاتورة الشراء الأصلية ودفعاتها." });

                var originalPurchase = await _context.Purchases
                    .Include(p => p.Supplier)
                    .Include(p => p.Items).ThenInclude(i => i.Batch)
                    .FirstOrDefaultAsync(p => p.Id == dto.OriginalPurchaseId.Value && p.BranchId == branchId && !p.IsDeleted);

                if (originalPurchase == null || originalPurchase.IsDraft)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "فاتورة الشراء الأصلية غير موجودة أو لم تُعتمد بعد." });

                var supplier = originalPurchase.Supplier!;
                decimal totalAmount = 0m;
                decimal totalCostValue = 0m;

                var productReturn = new ProductReturn
                {
                    BranchId = branchId,
                    ReturnType = ProductReturnType.SupplierReturn,
                    ReturnNumber = returnNumber,
                    ReturnDate = postingDate,
                    SupplierId = supplier.Id,
                    OriginalPurchaseId = originalPurchase.Id,
                    RefundMethod = dto.RefundMethod,
                    PaymentChannel = dto.PaymentChannel,
                    FinancialAccountId = dto.RefundMethod == RefundMethod.CashRefund ? dto.FinancialAccountId : null,
                    Reason = dto.Reason,
                    Notes = dto.Notes,
                    CreatedByUserName = currentUserName,
                    InsertDate = utcNow
                };
                await _context.ProductReturns.AddAsync(productReturn);
                await _context.SaveChangesAsync();

                foreach (var item in dto.Items)
                {
                    if (!item.ProductId.HasValue || !item.BatchId.HasValue || item.Quantity <= 0)
                        throw new Exception("يرجى تحديد الصنف والدفعة والكمية للمرتجع للمورد.");

                    var batch = await _context.ProductBatches.Include(b => b.Product)
                        .FirstOrDefaultAsync(b => b.Id == item.BatchId.Value && b.ProductId == item.ProductId.Value && b.BranchId == branchId && !b.IsDeleted);
                    if (batch == null || batch.Product == null)
                        throw new Exception("الدفعة المحددة غير موجودة.");

                    if (item.Quantity > batch.QuantityRemaining)
                        throw new Exception($"الكمية المرتجعة ({item.Quantity}) لصنف '{batch.Product.Name}' تتجاوز المتبقي في الدفعة ({batch.QuantityRemaining}).");

                    if (batch.Product.TrackSerialNumbers)
                    {
                        var sns = (item.SerialNumbers ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct().ToList();
                        if (sns.Count != (int)item.Quantity)
                            throw new Exception($"الصنف '{batch.Product.Name}' يتطلب تحديد {item.Quantity} رقم تسلسلي لإرجاعه للمورد.");

                        var itemsToReturn = await _context.ProductItems
                            .Where(pi => pi.BranchId == branchId && pi.ProductId == batch.ProductId && !pi.IsDeleted &&
                                         pi.Status == ProductItemStatus.InStock && sns.Contains(pi.SerialNumber))
                            .ToListAsync();
                        if (itemsToReturn.Count != sns.Count)
                            throw new Exception($"بعض السيريالات المختارة غير متوفرة في المخزن.");

                        foreach (var pi in itemsToReturn)
                        {
                            pi.Status = ProductItemStatus.ReturnedToSupplier;
                            pi.Notes = $"مرتجع مورد #{returnNumber}";
                            pi.LastUpdate = utcNow;
                        }
                    }

                    decimal unitPrice = item.UnitPrice > 0 ? item.UnitPrice : batch.CostPerBaseUnit;
                    decimal lineTotal = item.Quantity * unitPrice;
                    totalAmount += lineTotal;
                    totalCostValue += item.Quantity * batch.CostPerBaseUnit;

                    await _context.ProductReturnItems.AddAsync(new ProductReturnItem
                    {
                        BranchId = branchId,
                        ProductReturnId = productReturn.Id,
                        LineType = ReturnLineType.Product,
                        ProductId = batch.ProductId,
                        BatchId = batch.Id,
                        Description = batch.Product.Name,
                        Quantity = item.Quantity,
                        UnitPrice = unitPrice,
                        CostPrice = batch.CostPerBaseUnit,
                        TotalPrice = lineTotal,
                        SerialNumbersJson = item.SerialNumbers != null && item.SerialNumbers.Any() ? JsonSerializer.Serialize(item.SerialNumbers) : null,
                        Reason = item.Reason ?? dto.Reason,
                        Notes = item.Notes,
                        InsertDate = utcNow
                    });

                    await _allocationService.DeductSupplierReturnAsync(
                        branchId,
                        batch.ProductId,
                        item.Quantity,
                        batch.Id,
                        productReturn.Id,
                        returnNumber,
                        currentUserName
                    );
                }

                productReturn.TotalAmount = totalAmount;
                productReturn.TotalCostValue = totalCostValue;
                productReturn.CashOrBalanceRefunded = totalAmount;

                if (dto.RefundMethod == RefundMethod.AccountBalance)
                {
                    supplier.CurrentBalance -= totalAmount;
                }
                else
                {
                    var account = await ResolveFinancialAccountAsync(branchId, dto.FinancialAccountId, dto.PaymentChannel);
                    if (account != null)
                    {
                        var balBefore = account.CurrentBalance;
                        account.CurrentBalance += totalAmount;
                        await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                        {
                            BranchId = branchId,
                            AccountId = account.Id,
                            TransactionType = FinancialTransactionType.Income,
                            Amount = totalAmount,
                            BalanceBefore = balBefore,
                            BalanceAfter = account.CurrentBalance,
                            TransactionDate = postingDate,
                            Reference = $"استرداد لمرتجع مورد #{returnNumber}",
                            ProductReturnId = productReturn.Id,
                            Notes = $"مرتجع للمورد: {supplier.CompanyName}",
                            UserName = currentUserName,
                            InsertDate = utcNow
                        });
                    }
                    if (dto.PaymentChannel == PaymentMethod.Cash)
                    {
                        var drawer = await _context.DailyClosings.FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
                        if (drawer != null)
                        {
                            drawer.TotalCashIn += totalAmount;
                            drawer.ExpectedCash += totalAmount;
                        }
                    }
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                _repositoryWrapper.Products.InvalidateCache();
                _repositoryWrapper.Inventories.InvalidateCache();

                return Ok(new SingleObjectResponseModel<ProductReturnDto>
                {
                    IsDone = true,
                    ReturnMessage = $"تم تسجيل مرتجع المورد #{returnNumber} بقيمة {totalAmount:N2} ج.م بنجاح.",
                    SingleObject = MapToDto(productReturn)
                });
            }
            else
            {
                // ==================== B) CLIENT RETURN (LINKED TO JOB CARD OR POS INVOICE) ====================
                if ((!dto.OriginalJobCardId.HasValue || dto.OriginalJobCardId.Value <= 0) &&
                    (!dto.OriginalPosInvoiceId.HasValue || dto.OriginalPosInvoiceId.Value <= 0))
                {
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يُمنع عمل مرتجع حر: يجب ربط مرتجع العميل بفاتورة أصلية (أمر شغل أو فاتورة كاشير POS)." });
                }

                JobCard? jobCard = null;
                PosInvoice? posInvoice = null;
                Client? client = null;
                DateTime originalInvoiceDate;
                decimal invoiceRemainingUnpaid = 0m;

                if (dto.OriginalJobCardId.HasValue && dto.OriginalJobCardId.Value > 0)
                {
                    jobCard = await _context.JobCards
                        .Include(j => j.Client)
                        .Include(j => j.Products).ThenInclude(p => p.Product)
                        .Include(j => j.Services)
                        .FirstOrDefaultAsync(j => j.Id == dto.OriginalJobCardId.Value && j.BranchId == branchId && !j.IsDeleted);

                    if (jobCard == null)
                        return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل الأصلي غير موجود." });

                    client = jobCard.Client;
                    originalInvoiceDate = jobCard.InsertDate ?? utcNow;
                    invoiceRemainingUnpaid = Math.Max(0, jobCard.RemainingBalance);
                }
                else
                {
                    posInvoice = await _context.PosInvoices
                        .Include(p => p.Client)
                        .Include(p => p.Items).ThenInclude(i => i.Product)
                        .FirstOrDefaultAsync(p => p.Id == dto.OriginalPosInvoiceId!.Value && p.BranchId == branchId && !p.IsDeleted);

                    if (posInvoice == null)
                        return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "فاتورة الكاشير الأصلية غير موجودة." });

                    client = posInvoice.Client;
                    originalInvoiceDate = posInvoice.InvoiceDate;
                    invoiceRemainingUnpaid = Math.Max(0, posInvoice.NetAmount - posInvoice.PaidAmount - posInvoice.ReturnedAmount);
                }

                int windowDays = branch?.ReturnWindowDays ?? 14;
                decimal approvalThreshold = branch?.ReturnApprovalThreshold ?? 1000m;
                bool outsideWindow = (postingDate.Date - originalInvoiceDate.Date).TotalDays > windowDays;

                var productReturn = new ProductReturn
                {
                    BranchId = branchId,
                    ReturnType = ProductReturnType.ClientReturn,
                    ReturnNumber = returnNumber,
                    ReturnDate = postingDate,
                    ClientId = client?.Id ?? dto.ClientId,
                    OriginalJobCardId = jobCard?.Id,
                    OriginalPosInvoiceId = posInvoice?.Id,
                    RefundMethod = dto.RefundMethod,
                    PaymentChannel = dto.PaymentChannel,
                    FinancialAccountId = dto.RefundMethod == RefundMethod.CashRefund ? dto.FinancialAccountId : null,
                    Reason = dto.Reason,
                    Notes = dto.Notes,
                    CreatedByUserName = currentUserName,
                    InsertDate = utcNow
                };
                await _context.ProductReturns.AddAsync(productReturn);
                await _context.SaveChangesAsync();

                decimal totalReturnAmount = 0m;
                decimal totalRestockCostValue = 0m;

                foreach (var item in dto.Items)
                {
                    if (item.LineType == ReturnLineType.Service)
                    {
                        if (!item.JobCardServiceId.HasValue || jobCard == null)
                            throw new Exception("بيانات بند الخدمة غير صالحة.");

                        var svc = jobCard.Services.FirstOrDefault(s => s.Id == item.JobCardServiceId.Value && !s.IsDeleted);
                        if (svc == null) throw new Exception("بند الخدمة غير موجود بالفاتورة.");

                        decimal maxReturnableSvc = svc.Price - svc.ReturnedAmount;
                        decimal returnAmt = item.ReturnAmountOverride ?? (item.Quantity * item.UnitPrice);
                        if (returnAmt <= 0 || returnAmt > maxReturnableSvc)
                            throw new Exception($"المبلغ المرتجع للخدمة '{svc.ServiceName}' ({returnAmt:N2}) يتجاوز المتاح للإرجاع ({maxReturnableSvc:N2}).");

                        // Proportional mechanic commission reversal if applicable
                        if (svc.CommissionAmount > 0 && svc.Price > 0)
                        {
                            decimal ratio = returnAmt / svc.Price;
                            svc.CommissionAmount = Math.Max(0, svc.CommissionAmount - Math.Round(svc.CommissionAmount * ratio, 2));
                        }

                        svc.ReturnedAmount += returnAmt;
                        totalReturnAmount += returnAmt;

                        await _context.ProductReturnItems.AddAsync(new ProductReturnItem
                        {
                            BranchId = branchId,
                            ProductReturnId = productReturn.Id,
                            LineType = ReturnLineType.Service,
                            JobCardServiceId = svc.Id,
                            Description = svc.ServiceName,
                            RestockToInventory = false,
                            Quantity = 1,
                            UnitPrice = returnAmt,
                            CostPrice = 0,
                            TotalPrice = returnAmt,
                            Reason = item.Reason ?? dto.Reason,
                            Notes = item.Notes,
                            InsertDate = utcNow
                        });
                    }
                    else
                    {
                        // Product Line Return
                        int productId = 0;
                        decimal soldQty = 0;
                        decimal alreadyRetQty = 0;
                        decimal soldUnitPrice = 0;
                        decimal soldCostPrice = 0;
                        int? origBatchId = item.BatchId;
                        string desc = item.Description ?? "صنف";

                        JobCardProduct? jProd = null;
                        PosInvoiceItem? pItem = null;

                        if (jobCard != null)
                        {
                            jProd = item.JobCardProductId.HasValue
                                ? jobCard.Products.FirstOrDefault(p => p.Id == item.JobCardProductId.Value && !p.IsDeleted)
                                : jobCard.Products.FirstOrDefault(p => p.ProductId == item.ProductId && !p.IsDeleted);
                            if (jProd == null) throw new Exception("الصنف المحدد غير موجود في أمر الشغل.");
                            productId = jProd.ProductId ?? item.ProductId ?? 0;
                            soldQty = jProd.Quantity;
                            alreadyRetQty = jProd.ReturnedQuantity;
                            soldUnitPrice = jProd.UnitPrice;
                            soldCostPrice = jProd.CostPrice;
                            desc = jProd.ProductName;
                        }
                        else if (posInvoice != null)
                        {
                            pItem = item.PosInvoiceItemId.HasValue
                                ? posInvoice.Items.FirstOrDefault(p => p.Id == item.PosInvoiceItemId.Value && !p.IsDeleted)
                                : posInvoice.Items.FirstOrDefault(p => p.ProductId == item.ProductId && !p.IsDeleted);
                            if (pItem == null) throw new Exception("الصنف المحدد غير موجود في فاتورة الكاشير.");
                            productId = pItem.ProductId;
                            soldQty = pItem.Quantity;
                            alreadyRetQty = pItem.ReturnedQuantity;
                            soldUnitPrice = pItem.UnitPrice;
                            soldCostPrice = pItem.CostPrice;
                            origBatchId ??= pItem.AllocatedBatchId;
                            desc = pItem.Product?.Name ?? desc;
                        }

                        decimal maxRetQty = soldQty - alreadyRetQty;
                        if (item.Quantity <= 0 || item.Quantity > maxRetQty)
                            throw new Exception($"الكمية المرتجعة لصنف '{desc}' ({item.Quantity}) تتجاوز المتبقي القابل للإرجاع ({maxRetQty}).");

                        decimal lineTotal = item.ReturnAmountOverride ?? (item.Quantity * soldUnitPrice);
                        if (lineTotal > (maxRetQty * soldUnitPrice))
                            throw new Exception($"القيمة المرتجعة للصنف '{desc}' تتجاوز المتاح.");

                        if (jProd != null)
                        {
                            jProd.ReturnedQuantity += item.Quantity;
                            jProd.ReturnedAmount += lineTotal;
                        }
                        if (pItem != null)
                        {
                            pItem.ReturnedQuantity += item.Quantity;
                        }

                        totalReturnAmount += lineTotal;

                        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == productId);
                        if (product != null && product.TrackSerialNumbers && item.SerialNumbers != null && item.SerialNumbers.Any())
                        {
                            var sns = item.SerialNumbers.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct().ToList();
                            var matchedItems = await _context.ProductItems
                                .Where(pi => pi.BranchId == branchId && pi.ProductId == productId && !pi.IsDeleted && sns.Contains(pi.SerialNumber))
                                .ToListAsync();
                            foreach (var pi in matchedItems)
                            {
                                pi.Status = item.RestockToInventory ? ProductItemStatus.InStock : ProductItemStatus.Damaged;
                                pi.Notes = $"مرتجع عميل #{returnNumber}";
                                pi.LastUpdate = utcNow;
                            }
                        }

                        // Stock & COGS rule: only RestockToInventory=true creates CustomerReturnIn and reverses COGS
                        if (item.RestockToInventory)
                        {
                            decimal baseQtyToRestore = pItem != null ? item.Quantity * (pItem.PackageMultiplier > 0 ? pItem.PackageMultiplier : 1m) : item.Quantity;
                            await _allocationService.RestoreCustomerReturnAsync(
                                branchId,
                                productId,
                                baseQtyToRestore,
                                origBatchId,
                                productReturn.Id,
                                returnNumber,
                                currentUserName
                            );
                            totalRestockCostValue += item.Quantity * soldCostPrice;
                        }

                        await _context.ProductReturnItems.AddAsync(new ProductReturnItem
                        {
                            BranchId = branchId,
                            ProductReturnId = productReturn.Id,
                            LineType = ReturnLineType.Product,
                            ProductId = productId,
                            JobCardProductId = jProd?.Id,
                            PosInvoiceItemId = pItem?.Id,
                            BatchId = origBatchId,
                            Description = desc,
                            RestockToInventory = item.RestockToInventory,
                            SerialNumbersJson = item.SerialNumbers != null && item.SerialNumbers.Any() ? JsonSerializer.Serialize(item.SerialNumbers) : null,
                            Quantity = item.Quantity,
                            UnitPrice = soldUnitPrice,
                            CostPrice = item.RestockToInventory ? soldCostPrice : 0m,
                            TotalPrice = lineTotal,
                            Reason = item.Reason ?? dto.Reason,
                            Notes = item.Notes,
                            InsertDate = utcNow
                        });
                    }
                }

                // Controls check
                bool needsApproval = outsideWindow || totalReturnAmount > approvalThreshold;
                if (needsApproval && !isManagerOrAdmin)
                    throw new Exception($"هذا المرتجع يتجاوز مدة السماح ({windowDays} يوم) أو سقف الاسترداد ({approvalThreshold:N0} ج.م) ويتطلب اعتماد مدير الفرع.");

                productReturn.TotalAmount = totalReturnAmount;
                productReturn.TotalCostValue = totalRestockCostValue;
                productReturn.RequiresManagerApproval = needsApproval;
                productReturn.IsApproved = true;
                productReturn.ApprovedByUserName = needsApproval ? currentUserName : null;

                // CRITICAL REFUND ALLOCATION RULE:
                // 1. First reduce any unpaid balance on that invoice
                decimal unpaidApplied = Math.Min(invoiceRemainingUnpaid, totalReturnAmount);
                decimal netRefundDue = Math.Max(0, totalReturnAmount - unpaidApplied);

                productReturn.UnpaidBalanceApplied = unpaidApplied;
                productReturn.CashOrBalanceRefunded = netRefundDue;

                if (client != null && unpaidApplied > 0)
                {
                    client.CurrentBalance -= unpaidApplied;
                }

                if (jobCard != null)
                {
                    jobCard.ReturnedAmount += totalReturnAmount;
                    jobCard.RemainingBalance = Math.Max(0, jobCard.RemainingBalance - unpaidApplied);
                    jobCard.LastUpdate = utcNow;
                }
                if (posInvoice != null)
                {
                    posInvoice.ReturnedAmount += totalReturnAmount;
                    posInvoice.IsReturned = posInvoice.Items.All(it => it.ReturnedQuantity >= it.Quantity);
                    posInvoice.LastUpdate = utcNow;
                }

                // 2. Refund ONLY remaining netRefundDue via Cash, InstaPay/Bank, or Customer Credit Balance
                if (netRefundDue > 0)
                {
                    if (dto.RefundMethod == RefundMethod.AccountBalance)
                    {
                        if (client == null)
                            throw new Exception("الاسترداد كرصيد دائن يتطلب وجود عميل مسجل بالفاتورة.");
                        client.CurrentBalance -= netRefundDue;
                    }
                    else
                    {
                        if (dto.PaymentChannel == PaymentMethod.Cash)
                        {
                            var activeDrawer = await _context.DailyClosings
                                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
                            if (activeDrawer == null)
                                throw new Exception("لا يمكن صرف مرتجع نقدي: درج النقدية مغلق. يرجى فتح الوردية أولاً.");
                            if (activeDrawer.ExpectedCash < netRefundDue)
                                throw new Exception($"رصيد درج النقدية الحالي ({activeDrawer.ExpectedCash:N2} ج.م) لا يكفي لصرف مبلغ المرتجع ({netRefundDue:N2} ج.م).");

                            activeDrawer.TotalCashOut += netRefundDue;
                            activeDrawer.ExpectedCash -= netRefundDue;
                            activeDrawer.LastUpdate = utcNow;
                        }

                        var account = await ResolveFinancialAccountAsync(branchId, dto.FinancialAccountId, dto.PaymentChannel);
                        if (account != null)
                        {
                            var balBefore = account.CurrentBalance;
                            account.CurrentBalance -= netRefundDue;
                            await _context.FinancialTransactions.AddAsync(new FinancialTransaction
                            {
                                BranchId = branchId,
                                AccountId = account.Id,
                                TransactionType = FinancialTransactionType.Expense,
                                Amount = netRefundDue,
                                BalanceBefore = balBefore,
                                BalanceAfter = account.CurrentBalance,
                                TransactionDate = postingDate,
                                Reference = $"إشعار دائن ومرتجع مبيعات #{returnNumber}",
                                ProductReturnId = productReturn.Id,
                                Notes = $"استرداد صافي للعميل: {client?.Name ?? "عميل نقدي"} (تسوية متبقي: {unpaidApplied:N2})",
                                UserName = currentUserName,
                                InsertDate = utcNow
                            });
                        }
                    }
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                _repositoryWrapper.Products.InvalidateCache();
                _repositoryWrapper.Inventories.InvalidateCache();

                return Ok(new SingleObjectResponseModel<ProductReturnDto>
                {
                    ErrorCode = ErrorCatalog.noError,
                    IsDone = true,
                    ReturnMessage = $"تم تسجيل إشعار الدائن #{returnNumber} بقيمة {totalReturnAmount:N2} ج.م (خصم متبقي: {unpaidApplied:N2}، صافي مسترد: {netRefundDue:N2}).",
                    SingleObject = MapToDto(productReturn)
                });
            }
        }
        catch (DbUpdateException dbEx)
        {
            await transaction.RollbackAsync();
            var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.DataBaseFauiler,
                IsDone = false,
                ReturnMessage = $"تعذر حفظ المرتجع في قاعدة البيانات: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.DataBaseFauiler,
                IsDone = false,
                ReturnMessage = $"فشل تسجيل المرتجع: {ex.Message}"
            });
        }
    }

    private async Task<FinancialAccount?> ResolveFinancialAccountAsync(int branchId, int? accountId, PaymentMethod channel)
    {
        if (accountId.HasValue && accountId.Value > 0)
            return await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == accountId.Value && a.BranchId == branchId && !a.IsDeleted);

        var targetType = channel == PaymentMethod.InstaPay
            ? FinancialAccountType.InstaPay
            : (channel == PaymentMethod.BankTransfer || channel == PaymentMethod.Card)
                ? FinancialAccountType.BankAccount
                : FinancialAccountType.CashBox;

        return await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetType && !a.IsDeleted)
            ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);
    }

    private async Task<ReturnableInvoiceSearchResultDto> BuildJobCardReturnableAsync(JobCard j, int windowDays, DateTime utcNow)
    {
        var invDate = j.InsertDate ?? utcNow;
        int days = (int)(utcNow.Date - invDate.Date).TotalDays;
        var jProdIds = j.Products.Select(p => p.Id).ToList();
        var soldSerialsMap = await _context.ProductItems.AsNoTracking()
            .Where(pi => pi.JobCardProductId.HasValue && jProdIds.Contains(pi.JobCardProductId.Value) && !pi.IsDeleted && pi.Status == ProductItemStatus.Exited)
            .GroupBy(pi => pi.JobCardProductId!.Value)
            .ToDictionaryAsync(g => g.Key, g => g.Select(x => x.SerialNumber).ToList());

        var lines = new List<ReturnableInvoiceLineDto>();
        foreach (var s in j.Services.Where(x => !x.IsDeleted))
        {
            lines.Add(new ReturnableInvoiceLineDto
            {
                LineType = ReturnLineType.Service,
                JobCardServiceId = s.Id,
                Description = $"{s.ServiceName} (خدمة / مصنعية)",
                Unit = "خدمة",
                OriginalQuantity = 1,
                AlreadyReturnedQuantity = s.ReturnedAmount >= s.Price ? 1 : 0,
                RemainingReturnableQuantity = s.ReturnedAmount >= s.Price ? 0 : 1,
                UnitPrice = s.Price,
                CostPrice = 0,
                OriginalTotalAmount = s.Price,
                AlreadyReturnedAmount = s.ReturnedAmount,
                RemainingReturnableAmount = Math.Max(0, s.Price - s.ReturnedAmount)
            });
        }
        foreach (var p in j.Products.Where(x => !x.IsDeleted))
        {
            lines.Add(new ReturnableInvoiceLineDto
            {
                LineType = ReturnLineType.Product,
                JobCardProductId = p.Id,
                ProductId = p.ProductId,
                Description = p.ProductName,
                Unit = p.Unit,
                OriginalQuantity = p.Quantity,
                AlreadyReturnedQuantity = p.ReturnedQuantity,
                RemainingReturnableQuantity = Math.Max(0, p.Quantity - p.ReturnedQuantity),
                UnitPrice = p.UnitPrice,
                CostPrice = p.CostPrice,
                OriginalTotalAmount = p.TotalPrice,
                AlreadyReturnedAmount = p.ReturnedAmount,
                RemainingReturnableAmount = Math.Max(0, p.TotalPrice - p.ReturnedAmount),
                TrackSerialNumbers = p.Product?.TrackSerialNumbers ?? false,
                SoldSerials = soldSerialsMap.TryGetValue(p.Id, out var ser) ? ser : new List<string>()
            });
        }

        return new ReturnableInvoiceSearchResultDto
        {
            SourceType = "JobCard",
            DocumentId = j.Id,
            DocumentNumber = j.JobNumber,
            DocumentToken = j.DocumentToken,
            InvoiceDate = invDate,
            ClientId = j.ClientId,
            ClientName = j.CustomerName,
            ClientPhone = j.CustomerPhone,
            CarPlate = j.CarPlate,
            TotalAmount = j.TotalAmount,
            PaidAmount = j.PaidAmount,
            RemainingBalance = j.RemainingBalance,
            AlreadyReturnedAmount = j.ReturnedAmount,
            DaysSinceInvoice = days,
            IsOutsideReturnWindow = days > windowDays,
            Lines = lines
        };
    }

    private async Task<ReturnableInvoiceSearchResultDto> BuildPosReturnableAsync(PosInvoice p, int windowDays, DateTime utcNow)
    {
        int days = (int)(utcNow.Date - p.InvoiceDate.Date).TotalDays;
        var posItemIds = p.Items.Select(it => it.Id).ToList();
        var soldSerialsMap = await _context.ProductItems.AsNoTracking()
            .Where(pi => pi.PosInvoiceItemId.HasValue && posItemIds.Contains(pi.PosInvoiceItemId.Value) && !pi.IsDeleted && pi.Status == ProductItemStatus.Exited)
            .GroupBy(pi => pi.PosInvoiceItemId!.Value)
            .ToDictionaryAsync(g => g.Key, g => g.Select(x => x.SerialNumber).ToList());

        var lines = p.Items.Where(x => !x.IsDeleted).Select(it => new ReturnableInvoiceLineDto
        {
            LineType = ReturnLineType.Product,
            PosInvoiceItemId = it.Id,
            ProductId = it.ProductId,
            BatchId = it.AllocatedBatchId,
            Description = it.Product?.Name ?? $"صنف #{it.ProductId}",
            Unit = it.UnitName,
            OriginalQuantity = it.Quantity,
            AlreadyReturnedQuantity = it.ReturnedQuantity,
            RemainingReturnableQuantity = Math.Max(0, it.Quantity - it.ReturnedQuantity),
            UnitPrice = it.UnitPrice,
            CostPrice = it.CostPrice,
            OriginalTotalAmount = it.TotalPrice,
            AlreadyReturnedAmount = it.ReturnedQuantity * it.UnitPrice,
            RemainingReturnableAmount = Math.Max(0, (it.Quantity - it.ReturnedQuantity) * it.UnitPrice),
            TrackSerialNumbers = it.Product?.TrackSerialNumbers ?? false,
            SoldSerials = soldSerialsMap.TryGetValue(it.Id, out var ser) ? ser : new List<string>()
        }).ToList();

        decimal unpaid = Math.Max(0, p.NetAmount - p.PaidAmount - p.ReturnedAmount);
        return new ReturnableInvoiceSearchResultDto
        {
            SourceType = "PosInvoice",
            DocumentId = p.Id,
            DocumentNumber = p.InvoiceNumber,
            DocumentToken = p.DocumentToken,
            InvoiceDate = p.InvoiceDate,
            ClientId = p.ClientId,
            ClientName = p.Client?.Name ?? "عميل نقدي",
            ClientPhone = p.Client?.Phone,
            TotalAmount = p.NetAmount,
            PaidAmount = p.PaidAmount,
            RemainingBalance = unpaid,
            AlreadyReturnedAmount = p.ReturnedAmount,
            DaysSinceInvoice = days,
            IsOutsideReturnWindow = days > windowDays,
            Lines = lines
        };
    }

    private static ProductReturnDto MapToDto(ProductReturn r)
    {
        return new ProductReturnDto
        {
            Id = r.Id,
            ReturnNumber = r.ReturnNumber,
            DocumentToken = r.DocumentToken,
            ReturnType = r.ReturnType,
            ReturnDate = r.ReturnDate,
            SupplierId = r.SupplierId,
            SupplierName = r.Supplier?.CompanyName,
            ClientId = r.ClientId,
            ClientName = r.Client?.Name,
            OriginalPurchaseId = r.OriginalPurchaseId,
            OriginalPurchaseInvoiceNumber = r.OriginalPurchase?.InvoiceNumber,
            OriginalJobCardId = r.OriginalJobCardId,
            OriginalJobCardNumber = r.OriginalJobCard?.JobNumber,
            OriginalPosInvoiceId = r.OriginalPosInvoiceId,
            OriginalPosInvoiceNumber = r.OriginalPosInvoice?.InvoiceNumber,
            TotalAmount = r.TotalAmount,
            TotalCostValue = r.TotalCostValue,
            UnpaidBalanceApplied = r.UnpaidBalanceApplied,
            CashOrBalanceRefunded = r.CashOrBalanceRefunded,
            RefundMethod = r.RefundMethod,
            PaymentChannel = r.PaymentChannel,
            FinancialAccountId = r.FinancialAccountId,
            FinancialAccountName = r.FinancialAccount?.Name,
            Reason = r.Reason,
            Notes = r.Notes,
            CreatedByUserName = r.CreatedByUserName,
            RequiresManagerApproval = r.RequiresManagerApproval,
            IsApproved = r.IsApproved,
            ApprovedByUserName = r.ApprovedByUserName,
            ItemsCount = r.Items.Count,
            Items = r.Items.Select(i => new ProductReturnItemDto
            {
                Id = i.Id,
                ProductReturnId = i.ProductReturnId,
                LineType = i.LineType,
                ProductId = i.ProductId,
                ProductName = !string.IsNullOrWhiteSpace(i.Description) ? i.Description : (i.Product?.Name ?? "—"),
                ProductSku = i.Product?.SKU ?? "—",
                Unit = i.LineType == ReturnLineType.Service ? "خدمة" : (i.Product?.Unit ?? "قطعة"),
                Description = i.Description,
                JobCardProductId = i.JobCardProductId,
                JobCardServiceId = i.JobCardServiceId,
                PosInvoiceItemId = i.PosInvoiceItemId,
                BatchId = i.BatchId,
                RestockToInventory = i.RestockToInventory,
                SerialNumbersJson = i.SerialNumbersJson,
                Reason = i.Reason,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice,
                CostPrice = i.CostPrice,
                TotalPrice = i.TotalPrice,
                Notes = i.Notes
            }).ToList()
        };
    }
}
