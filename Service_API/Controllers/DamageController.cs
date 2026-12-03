using Contracts.DTOs.Damage;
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
using System.Text.Json;
using Service_API.Filters;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class DamageController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly ISystemClock _clock;
    private readonly IWebHostEnvironment _env;
    private readonly Contracts.interfaces.Repository.IRepositoryWrapper _repositoryWrapper;
    private readonly Service_API.Services.ExpiryWriteOffService _expiryService;

    public DamageController(
        RepositoryContext context,
        ISystemClock clock,
        IWebHostEnvironment env,
        Contracts.interfaces.Repository.IRepositoryWrapper repositoryWrapper,
        Service_API.Services.ExpiryWriteOffService expiryService)
    {
        _context = context;
        _clock = clock;
        _env = env;
        _repositoryWrapper = repositoryWrapper;
        _expiryService = expiryService;
    }

    private int GetCurrentBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] DamageReason? reason = null, [FromQuery] DamageDocumentStatus? status = null, [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        var branchId = GetCurrentBranchId();
        var query = _context.DamageDocuments
            .AsNoTracking()
            .Include(d => d.Product)
            .Include(d => d.Batch)
            .Where(d => d.BranchId == branchId && !d.IsDeleted);

        if (reason.HasValue) query = query.Where(d => d.Reason == reason.Value);
        if (status.HasValue) query = query.Where(d => d.Status == status.Value);
        if (from.HasValue) query = query.Where(d => d.DamageDate >= from.Value.Date);
        if (to.HasValue) query = query.Where(d => d.DamageDate < to.Value.Date.AddDays(1));

        var list = await query
            .OrderByDescending(d => d.DamageDate)
            .ThenByDescending(d => d.Id)
            .Select(d => new DamageDocumentDto
            {
                Id = d.Id,
                DocumentNumber = d.DocumentNumber,
                DamageDate = d.DamageDate,
                ProductId = d.ProductId,
                ProductName = d.Product != null ? d.Product.Name : "—",
                ProductSku = d.Product != null ? d.Product.SKU : "—",
                Unit = d.Product != null ? d.Product.Unit : "قطعة",
                BatchId = d.BatchId,
                BatchCode = d.Batch != null ? d.Batch.BatchCode : "—",
                BatchExpiryDate = d.Batch != null ? d.Batch.ExpiryDate : null,
                Quantity = d.Quantity,
                UnitCost = d.UnitCost,
                TotalCostValue = d.TotalCostValue,
                Reason = d.Reason,
                Notes = d.Notes,
                AttachmentUrl = d.AttachmentUrl,
                SerialNumbersJson = d.SerialNumbersJson,
                Status = d.Status,
                RequiresApproval = d.RequiresApproval,
                IsApproved = d.IsApproved,
                ApprovedByUserName = d.ApprovedByUserName,
                IsAutoWriteOff = d.IsAutoWriteOff,
                CreatedByUserName = d.CreatedByUserName,
                CancellationReason = d.CancellationReason
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<DamageDocumentDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب سجلات التالف بنجاح",
            Objects = list,
            TotalCount = list.Count
        });
    }

    [HttpGet("expiring-soon")]
    public async Task<IActionResult> GetExpiringSoon([FromQuery] int? overrideDays = null)
    {
        var branchId = GetCurrentBranchId();
        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId);
        int defaultWindow = overrideDays ?? branch?.ExpiryAlertDays ?? 30;
        var cairoToday = _clock.CairoToday;

        var batches = await _context.ProductBatches
            .AsNoTracking()
            .Include(b => b.Product)
                .ThenInclude(p => p!.Category)
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.QuantityRemaining > 0 && b.ExpiryDate.HasValue)
            .OrderBy(b => b.ExpiryDate)
            .ToListAsync();

        var alerts = new List<ExpiringBatchAlertDto>();
        foreach (var b in batches)
        {
            if (b.Product == null || b.Product.IsDeleted) continue;
            int window = overrideDays ?? b.Product.ExpiryAlertDays ?? b.Product.Category?.ExpiryAlertDays ?? defaultWindow;
            int daysLeft = (int)(b.ExpiryDate!.Value.Date - cairoToday).TotalDays;

            if (daysLeft <= window)
            {
                alerts.Add(new ExpiringBatchAlertDto
                {
                    BatchId = b.Id,
                    ProductId = b.ProductId,
                    ProductName = b.Product.Name,
                    ProductSku = b.Product.SKU,
                    CategoryName = b.Product.Category?.Name ?? "عام",
                    BatchCode = b.BatchCode,
                    ShelfLocation = b.ShelfLocation ?? b.Product.DefaultShelfLocation,
                    QuantityRemaining = b.QuantityRemaining,
                    Unit = b.Product.Unit ?? "قطعة",
                    CostPerBaseUnit = b.CostPerBaseUnit,
                    CostValue = b.QuantityRemaining * b.CostPerBaseUnit,
                    ExpiryDate = b.ExpiryDate.Value,
                    DaysLeft = daysLeft
                });
            }
        }

        return Ok(new ListOfObjectsResponseModel<ExpiringBatchAlertDto>
        {
            IsDone = true,
            ReturnMessage = $"تم رصد {alerts.Count} دفعة قريبة الانتهاء أو منتهية",
            Objects = alerts,
            TotalCount = alerts.Count
        });
    }

    [HttpGet("product/{productId}/batches")]
    public async Task<IActionResult> GetProductBatchesForDamage([FromRoute] int productId)
    {
        var branchId = GetCurrentBranchId();
        var batches = await _context.ProductBatches
            .AsNoTracking()
            .Where(b => b.BranchId == branchId && b.ProductId == productId && !b.IsDeleted && b.QuantityRemaining > 0)
            .OrderBy(b => b.ExpiryDate ?? DateTime.MaxValue)
            .ThenBy(b => b.ReceivedDate)
            .Select(b => new
            {
                b.Id,
                b.BatchCode,
                b.ReceivedDate,
                b.ExpiryDate,
                b.QuantityRemaining,
                b.CostPerBaseUnit,
                b.ShelfLocation
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<object>
        {
            IsDone = true,
            Objects = batches.Cast<object>().ToList()
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] DamageCreateDto dto)
    {
        if (dto.ProductId <= 0 || dto.BatchId <= 0 || dto.Quantity <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى اختيار الصنف والدفعة وإدخال كمية تالفة صحيحة." });

        if (dto.Reason == DamageReason.LostOrMissing && string.IsNullOrWhiteSpace(dto.Notes))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تكهين الفاقد أو العجز يتطلب كتابة سبب وملاحظة توضيحية إلزامية." });

        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "Admin";
        bool isManagerOrAdmin = User.IsInRole("Admin") || User.IsInRole("Manager") || User.IsInRole("SuperAdmin");

        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId);
        decimal threshold = branch?.DamageApprovalThreshold ?? 500m;

        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == dto.ProductId && p.BranchId == branchId && !p.IsDeleted);
        if (product == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الصنف غير موجود." });

        var batch = await _context.ProductBatches.FirstOrDefaultAsync(b => b.Id == dto.BatchId && b.ProductId == dto.ProductId && b.BranchId == branchId && !b.IsDeleted);
        if (batch == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الدفعة المحددة غير موجودة." });

        if (dto.Quantity > batch.QuantityRemaining)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"الكمية التالفة ({dto.Quantity}) تتجاوز المتبقي في الدفعة ({batch.QuantityRemaining})." });

        // Validate serials if product requires serial numbers
        List<ProductItem> selectedSerialItems = new();
        if (product.TrackSerialNumbers)
        {
            if (dto.Quantity % 1 != 0)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الكمية للأصناف المسلسلة يجب أن تكون عدداً صحيحاً." });

            var cleanedSerials = (dto.SerialNumbers ?? new List<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (cleanedSerials.Count != (int)dto.Quantity)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"يجب تحديد {dto.Quantity} رقم تسلسلي بالضبط للأصناف التالفة." });

            selectedSerialItems = await _context.ProductItems
                .Where(pi => pi.BranchId == branchId && pi.ProductId == product.Id && !pi.IsDeleted &&
                             pi.Status == ProductItemStatus.InStock && cleanedSerials.Contains(pi.SerialNumber))
                .ToListAsync();

            if (selectedSerialItems.Count != cleanedSerials.Count)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بعض الأرقام التسلسلية المحددة غير متوفرة في المخزن أو تم صرفها." });
        }

        decimal totalCostVal = dto.Quantity * batch.CostPerBaseUnit;
        bool requiresApproval = (dto.Reason == DamageReason.LostOrMissing || (dto.Reason == DamageReason.Other && totalCostVal > threshold));
        bool shouldPostNow = !dto.SaveAsDraft && (!requiresApproval || isManagerOrAdmin);

        var utcNow = _clock.UtcNow;
        var docNumber = $"DMG-{utcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            var dmg = new DamageDocument
            {
                BranchId = branchId,
                DocumentNumber = docNumber,
                DamageDate = utcNow,
                ProductId = product.Id,
                BatchId = batch.Id,
                Quantity = dto.Quantity,
                UnitCost = batch.CostPerBaseUnit,
                TotalCostValue = totalCostVal,
                Reason = dto.Reason,
                Notes = dto.Notes?.Trim(),
                AttachmentUrl = dto.AttachmentUrl,
                SerialNumbersJson = dto.SerialNumbers.Any() ? JsonSerializer.Serialize(dto.SerialNumbers) : null,
                Status = shouldPostNow ? DamageDocumentStatus.Posted : DamageDocumentStatus.Draft,
                RequiresApproval = requiresApproval,
                IsApproved = shouldPostNow,
                ApprovedByUserName = shouldPostNow ? userName : null,
                ApprovedAt = shouldPostNow ? utcNow : null,
                IsAutoWriteOff = false,
                CreatedByUserName = userName,
                InsertDate = utcNow
            };

            await _context.DamageDocuments.AddAsync(dmg);
            await _context.SaveChangesAsync();

            if (shouldPostNow)
            {
                await ExecuteDamagePostingAsync(dmg, product, batch, selectedSerialItems, userName, utcNow);
            }

            await tx.CommitAsync();
            _repositoryWrapper.Products.InvalidateCache();
            _repositoryWrapper.Inventories.InvalidateCache();

            string msg = shouldPostNow
                ? $"تم اعتماد سند التالف #{docNumber} وخصم {dto.Quantity:G29} {product.Unit} بتكلفة خسارة {totalCostVal:N2} ج.م."
                : $"تم حفظ سند التالف #{docNumber} كمسودة بانتظار اعتماد المدير (لا يخصم المخزون قبل الاعتماد).";

            return Ok(new SingleObjectResponseModel<object>
            {
                IsDone = true,
                ReturnMessage = msg,
                SingleObject = new { dmg.Id, dmg.DocumentNumber, dmg.Status, dmg.TotalCostValue }
            });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"فشل تسجيل التالف: {ex.Message}" });
        }
    }

    [HttpPost("{id}/approve")]
    [PostingGate(requiresDrawer: false)]
    [Authorize(Roles = "SuperAdmin,Admin,Manager")]
    public async Task<IActionResult> ApproveAndPost([FromRoute] int id)
    {
        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "Admin";

        var dmg = await _context.DamageDocuments
            .Include(d => d.Product)
            .Include(d => d.Batch)
            .FirstOrDefaultAsync(d => d.Id == id && d.BranchId == branchId && !d.IsDeleted);

        if (dmg == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سند التالف غير موجود." });

        if (dmg.Status != DamageDocumentStatus.Draft)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "هذا السند معتمد أو ملغي بالفعل." });

        if (dmg.Batch == null || dmg.Product == null || dmg.Quantity > dmg.Batch.QuantityRemaining)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الرصيد المتبقي بالدفعة لم يعد يكفي لاعتماد هذا التالف." });

        var utcNow = _clock.UtcNow;
        List<ProductItem> serialItems = new();
        if (dmg.Product.TrackSerialNumbers && !string.IsNullOrWhiteSpace(dmg.SerialNumbersJson))
        {
            var sns = JsonSerializer.Deserialize<List<string>>(dmg.SerialNumbersJson) ?? new();
            serialItems = await _context.ProductItems
                .Where(pi => pi.BranchId == branchId && pi.ProductId == dmg.ProductId && !pi.IsDeleted &&
                             pi.Status == ProductItemStatus.InStock && sns.Contains(pi.SerialNumber))
                .ToListAsync();
        }

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            dmg.Status = DamageDocumentStatus.Posted;
            dmg.IsApproved = true;
            dmg.ApprovedByUserName = userName;
            dmg.ApprovedAt = utcNow;
            dmg.DamageDate = utcNow;
            dmg.LastUpdate = utcNow;

            await ExecuteDamagePostingAsync(dmg, dmg.Product, dmg.Batch, serialItems, userName, utcNow);
            await tx.CommitAsync();

            _repositoryWrapper.Products.InvalidateCache();
            _repositoryWrapper.Inventories.InvalidateCache();

            return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = $"تم اعتماد وترحيل سند التالف #{dmg.DocumentNumber} بنجاح." });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"فشل الاعتماد: {ex.Message}" });
        }
    }

    [HttpPost("{id}/cancel")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> CancelPostedDamage([FromRoute] int id, [FromBody] DamageCancelDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto?.Reason))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يجب كتابة سبب إلغاء سند التالف." });

        var branchId = GetCurrentBranchId();
        var userName = User.Identity?.Name ?? "Admin";

        var dmg = await _context.DamageDocuments
            .Include(d => d.Product)
            .Include(d => d.Batch)
            .FirstOrDefaultAsync(d => d.Id == id && d.BranchId == branchId && !d.IsDeleted);

        if (dmg == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سند التالف غير موجود." });

        if (dmg.Status == DamageDocumentStatus.Cancelled)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "السند ملغي مسبقاً." });

        // Check closed period
        bool isClosedMonth = await _context.MonthClosings
            .AnyAsync(c => c.BranchId == branchId && !c.IsDeleted && c.IsLocked && c.Month == dmg.DamageDate.Month && c.Year == dmg.DamageDate.Year);
        if (isClosedMonth)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن إلغاء سند تالف في شهر مغلق ومعتمد." });

        var utcNow = _clock.UtcNow;
        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            if (dmg.Status == DamageDocumentStatus.Posted && dmg.Batch != null && dmg.Product != null)
            {
                dmg.Batch.QuantityRemaining += dmg.Quantity;
                dmg.Batch.LastUpdate = utcNow;

                decimal qtyBefore = dmg.Product.CurrentQuantity;
                dmg.Product.CurrentQuantity += dmg.Quantity;
                dmg.Product.LastUpdate = utcNow;

                var inv = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == dmg.ProductId && i.BranchId == branchId && !i.IsDeleted);
                if (inv != null)
                {
                    inv.Quantity = dmg.Product.CurrentQuantity;
                    inv.LastUpdate = utcNow;
                }

                await _context.StockMovements.AddAsync(new StockMovement
                {
                    BranchId = branchId,
                    ProductId = dmg.ProductId,
                    BatchId = dmg.BatchId,
                    MovementType = StockMovementType.CustomerReturnIn,
                    Quantity = dmg.Quantity,
                    QuantityBefore = qtyBefore,
                    QuantityAfter = dmg.Product.CurrentQuantity,
                    CostPrice = dmg.UnitCost,
                    UnitPrice = dmg.Product.UnitPrice,
                    DocumentType = "DamageReversal",
                    DocumentId = dmg.Id,
                    Reference = $"عكس وإلغاء سند تالف #{dmg.DocumentNumber} - السبب: {dto.Reason}",
                    MovementDate = utcNow,
                    UserName = userName,
                    InsertDate = utcNow
                });

                if (!string.IsNullOrWhiteSpace(dmg.SerialNumbersJson))
                {
                    var sns = JsonSerializer.Deserialize<List<string>>(dmg.SerialNumbersJson) ?? new();
                    var items = await _context.ProductItems
                        .Where(pi => pi.BranchId == branchId && pi.ProductId == dmg.ProductId && !pi.IsDeleted && sns.Contains(pi.SerialNumber))
                        .ToListAsync();
                    foreach (var pi in items)
                    {
                        pi.Status = ProductItemStatus.InStock;
                        pi.Notes = $"استرداد من إلغاء تالف #{dmg.DocumentNumber}";
                        pi.LastUpdate = utcNow;
                    }
                }
            }

            dmg.Status = DamageDocumentStatus.Cancelled;
            dmg.CancelledByUserName = userName;
            dmg.CancelledAt = utcNow;
            dmg.CancellationReason = dto.Reason.Trim();
            dmg.LastUpdate = utcNow;

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            _repositoryWrapper.Products.InvalidateCache();
            _repositoryWrapper.Inventories.InvalidateCache();

            return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = $"تم إلغاء سند التالف #{dmg.DocumentNumber} وعكس أثره على المخزون بنجاح." });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"فشل الإلغاء: {ex.Message}" });
        }
    }

    [HttpPost("run-expiry-check")]
    [Authorize(Roles = "SuperAdmin,Admin,Manager")]
    public async Task<IActionResult> TriggerExpiryWriteOff()
    {
        var branchId = GetCurrentBranchId();
        int count = await _expiryService.ProcessExpiredBatchesAsync(branchId);
        _repositoryWrapper.Products.InvalidateCache();
        _repositoryWrapper.Inventories.InvalidateCache();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = count > 0 ? $"تم فحص ومعالجة {count} دفعات منتهية الصلاحية." : "لا توجد دفعات منتهية الصلاحية غير معالجة."
        });
    }

    [HttpPost("upload-photo")]
    public async Task<IActionResult> UploadPhoto(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى اختيار صورة." });

        var allowed = new[] { ".jpg", ".jpeg", ".png", ".webp" };
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!allowed.Contains(ext))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "صيغة غير مدعومة." });

        var folder = Path.Combine(_env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), "uploads", "damage");
        if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);

        var name = $"dmg_{Guid.NewGuid():N}{ext}";
        var full = Path.Combine(folder, name);
        using (var s = new FileStream(full, FileMode.Create))
            await file.CopyToAsync(s);

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            SingleObject = new { FileUrl = $"/uploads/damage/{name}" }
        });
    }

    private async Task ExecuteDamagePostingAsync(DamageDocument dmg, Product product, ProductBatch batch, List<ProductItem> serialItems, string userName, DateTime utcNow)
    {
        batch.QuantityRemaining = Math.Max(0, batch.QuantityRemaining - dmg.Quantity);
        batch.LastUpdate = utcNow;

        decimal qtyBefore = product.CurrentQuantity;
        product.CurrentQuantity = Math.Max(0, product.CurrentQuantity - dmg.Quantity);
        product.LastUpdate = utcNow;

        var inv = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == dmg.BranchId && !i.IsDeleted);
        if (inv != null)
        {
            inv.Quantity = product.CurrentQuantity;
            inv.LastUpdate = utcNow;
        }

        await _context.StockMovements.AddAsync(new StockMovement
        {
            BranchId = dmg.BranchId,
            ProductId = product.Id,
            BatchId = batch.Id,
            MovementType = StockMovementType.DamageOut,
            Quantity = dmg.Quantity,
            QuantityBefore = qtyBefore,
            QuantityAfter = product.CurrentQuantity,
            CostPrice = dmg.UnitCost,
            UnitPrice = product.UnitPrice,
            DocumentType = "Damage",
            DocumentId = dmg.Id,
            Reference = $"{dmg.DocumentNumber} - تالف ({batch.BatchCode})",
            Notes = dmg.Notes,
            MovementDate = utcNow,
            UserName = userName,
            InsertDate = utcNow
        });

        foreach (var pi in serialItems)
        {
            pi.Status = ProductItemStatus.Damaged;
            pi.Notes = $"تالف بموجب سند #{dmg.DocumentNumber}";
            pi.LastUpdate = utcNow;
        }

        await _context.SaveChangesAsync();
    }
}
