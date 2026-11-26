using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Service_API.Services;

public class ExpiryWriteOffService
{
    private readonly RepositoryContext _context;
    private readonly ISystemClock _clock;
    private readonly ILogger<ExpiryWriteOffService> _logger;

    public ExpiryWriteOffService(
        RepositoryContext context,
        ISystemClock clock,
        ILogger<ExpiryWriteOffService> logger)
    {
        _context = context;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>
    /// Idempotently scans all branches (or a specific branch) for expired batches with remaining stock
    /// on or before CairoToday, and creates a Damage document (Posted or Draft per branch settings).
    /// </summary>
    public async Task<int> ProcessExpiredBatchesAsync(int? targetBranchId = null, CancellationToken cancellationToken = default)
    {
        var cairoToday = _clock.CairoToday;
        var utcNow = _clock.UtcNow;

        var branchesQuery = _context.Branches.AsNoTracking().Where(b => !b.IsDeleted && b.IsActive);
        if (targetBranchId.HasValue)
            branchesQuery = branchesQuery.Where(b => b.Id == targetBranchId.Value);

        var branches = await branchesQuery.ToListAsync(cancellationToken);
        int totalProcessedBatches = 0;

        foreach (var branch in branches)
        {
            var expiredBatches = await _context.ProductBatches
                .IgnoreQueryFilters()
                .Include(b => b.Product)
                .Where(b => b.BranchId == branch.Id &&
                            !b.IsDeleted &&
                            b.QuantityRemaining > 0 &&
                            b.ExpiryDate.HasValue &&
                            b.ExpiryDate.Value.Date <= cairoToday)
                .ToListAsync(cancellationToken);

            if (!expiredBatches.Any()) continue;

            decimal totalBranchQty = 0;
            decimal totalBranchValue = 0;
            int branchCount = 0;

            foreach (var batch in expiredBatches)
            {
                if (batch.Product == null || batch.Product.IsDeleted) continue;

                // Idempotency guard: if there is already an active Draft or Posted auto write-off for this batch covering it, skip if draft exists
                bool alreadyHasDraft = await _context.DamageDocuments
                    .IgnoreQueryFilters()
                    .AnyAsync(d => d.BranchId == branch.Id &&
                                   d.BatchId == batch.Id &&
                                   !d.IsDeleted &&
                                   d.IsAutoWriteOff &&
                                   d.Status == DamageDocumentStatus.Draft, cancellationToken);

                if (alreadyHasDraft) continue;

                decimal qtyToWriteOff = batch.QuantityRemaining;
                decimal costVal = qtyToWriteOff * batch.CostPerBaseUnit;
                string docNumber = $"DMG-EXP-{cairoToday:yyyyMMdd}-{batch.Id}";

                bool autoPost = branch.AutoPostExpiredDamage;

                var dmg = new DamageDocument
                {
                    BranchId = branch.Id,
                    DocumentNumber = docNumber,
                    DamageDate = utcNow,
                    ProductId = batch.ProductId,
                    BatchId = batch.Id,
                    Quantity = qtyToWriteOff,
                    UnitCost = batch.CostPerBaseUnit,
                    TotalCostValue = costVal,
                    Reason = DamageReason.Expired,
                    Notes = $"تكهين آلي لدفعة منتهية الصلاحية ({batch.BatchCode}) بتاريخ انتهاء {batch.ExpiryDate:yyyy-MM-dd}",
                    Status = autoPost ? DamageDocumentStatus.Posted : DamageDocumentStatus.Draft,
                    RequiresApproval = !autoPost,
                    IsApproved = autoPost,
                    ApprovedByUserName = autoPost ? "النظام (مهمة الصلاحية اليومية)" : null,
                    ApprovedAt = autoPost ? utcNow : null,
                    IsAutoWriteOff = true,
                    CreatedByUserName = "النظام (Auto-Expiry)",
                    InsertDate = utcNow
                };

                await _context.DamageDocuments.AddAsync(dmg, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);

                if (autoPost)
                {
                    batch.QuantityRemaining = 0;
                    batch.LastUpdate = utcNow;

                    var product = batch.Product;
                    decimal qtyBefore = product.CurrentQuantity;
                    product.CurrentQuantity = Math.Max(0, product.CurrentQuantity - qtyToWriteOff);
                    product.LastUpdate = utcNow;

                    var inv = await _context.Inventories
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branch.Id && !i.IsDeleted, cancellationToken);
                    if (inv != null)
                    {
                        inv.Quantity = (int)product.CurrentQuantity;
                        inv.LastUpdate = utcNow;
                    }

                    await _context.StockMovements.AddAsync(new StockMovement
                    {
                        BranchId = branch.Id,
                        ProductId = product.Id,
                        BatchId = batch.Id,
                        MovementType = StockMovementType.DamageOut,
                        Quantity = qtyToWriteOff,
                        QuantityBefore = qtyBefore,
                        QuantityAfter = product.CurrentQuantity,
                        CostPrice = batch.CostPerBaseUnit,
                        UnitPrice = product.UnitPrice,
                        DocumentType = "Damage",
                        DocumentId = dmg.Id,
                        Reference = $"{docNumber} - منتهي الصلاحية ({batch.BatchCode})",
                        MovementDate = utcNow,
                        UserName = "النظام (Auto-Expiry)",
                        InsertDate = utcNow
                    }, cancellationToken);

                    // Mark any in-stock serials if serialized
                    if (product.TrackSerialNumbers)
                    {
                        var serials = await _context.ProductItems
                            .IgnoreQueryFilters()
                            .Where(pi => pi.ProductId == product.Id && pi.BranchId == branch.Id && !pi.IsDeleted && pi.Status == ProductItemStatus.InStock)
                            .Take((int)qtyToWriteOff)
                            .ToListAsync(cancellationToken);
                        foreach (var s in serials)
                        {
                            s.Status = ProductItemStatus.Damaged;
                            s.Notes = $"تالف تلقائي لانتهاء الصلاحية #{docNumber}";
                            s.LastUpdate = utcNow;
                        }
                    }

                    await _context.SaveChangesAsync(cancellationToken);
                }

                totalBranchQty += qtyToWriteOff;
                totalBranchValue += costVal;
                branchCount++;
                totalProcessedBatches++;
            }

            if (branchCount > 0)
            {
                await _context.Notifications.AddAsync(new Notification
                {
                    BranchId = branch.Id,
                    Title = branch.AutoPostExpiredDamage ? "تكهين آلي لأصناف منتهية الصلاحية" : "مسودات تكهين أصناف منتهية بانتظار المراجعة",
                    Message = $"تم رصد {branchCount} دفعات منتهية الصلاحية بإجمالي كمية {totalBranchQty:G29} وتكلفة {totalBranchValue:N2} ج.م.",
                    Type = NotificationType.Warning,
                    IsRead = false,
                    InsertDate = utcNow
                }, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);
                _logger.LogInformation("[ExpiryWriteOff] Branch {BranchId}: processed {Count} expired batches (Qty={Qty}, Cost={Cost})", branch.Id, branchCount, totalBranchQty, totalBranchValue);
            }
        }

        return totalProcessedBatches;
    }
}
