using Contracts.DTOs.Inventory;
using Contracts.Interfaces.Services;
using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Services;

public class InventoryAllocationService : IInventoryAllocationService
{
    private readonly RepositoryContext _context;
    private readonly IBranchClock _clock;

    public InventoryAllocationService(RepositoryContext context, IBranchClock? clock = null)
    {
        _context = context;
        _clock = clock ?? new BranchClock(context);
    }

    public async Task<SalePostingResult> AllocateAndDeductSaleAsync(
        int branchId,
        List<SalePostingItemRequest> items,
        string documentType,
        int documentId,
        string documentNumber,
        string? customerInfo,
        string userName)
    {
        var branchToday = await _clock.GetLocalTodayAsync(branchId);
        if (items == null || !items.Any())
        {
            return new SalePostingResult { Success = true };
        }

        // Group required quantities by ProductId in base units
        var productTotals = items.GroupBy(i => i.ProductId).Select(g => new
        {
            ProductId = g.Key,
            TotalBaseQuantity = g.Sum(i => i.Quantity * (i.PackageMultiplier > 0 ? i.PackageMultiplier : 1m))
        }).ToList();

        // Step 1: Pre-check availability for ALL products across their batches & serials
        foreach (var req in productTotals)
        {
            var product = await _context.Products
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == req.ProductId && !p.IsDeleted);

            if (product == null)
            {
                return new SalePostingResult
                {
                    Success = false,
                    ErrorMessage = $"الصنف رقم #{req.ProductId} غير موجود في النظام أو تم حذفه."
                };
            }

            if (product.TrackSerialNumbers)
            {
                if (req.TotalBaseQuantity % 1 != 0)
                    return new SalePostingResult { Success = false, ErrorMessage = $"الصنف '{product.Name}' مسجل بأرقام تسلسلية ولا يقبل كسوراً في الكمية." };

                int neededSerials = (int)req.TotalBaseQuantity;
                int availableSerials = await _context.ProductItems
                    .CountAsync(pi => pi.BranchId == branchId && pi.ProductId == product.Id && !pi.IsDeleted && pi.Status == ProductItemStatus.InStock);

                if (availableSerials < neededSerials)
                {
                    return new SalePostingResult
                    {
                        Success = false,
                        ErrorMessage = $"الصنف '{product.Name}' به وحدات لم تُسجّل أرقامها التسلسلية بعد. المتاح بسيريال بالمخزن: {availableSerials} والمطلوب: {neededSerials}."
                    };
                }

                var providedSerials = items
                    .Where(i => i.ProductId == req.ProductId && i.SerialNumbers != null)
                    .SelectMany(i => i.SerialNumbers!)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (providedSerials.Count != neededSerials)
                {
                    return new SalePostingResult
                    {
                        Success = false,
                        ErrorMessage = $"الصنف '{product.Name}' يتطلب مسح أو اختيار {neededSerials} رقم تسلسلي بالضبط قبل إتمام البيع."
                    };
                }

                var matchedSerialItems = await _context.ProductItems
                    .Include(pi => pi.Batch)
                    .Where(pi => pi.BranchId == branchId && pi.ProductId == product.Id && !pi.IsDeleted &&
                                 pi.Status == ProductItemStatus.InStock && providedSerials.Contains(pi.SerialNumber))
                    .ToListAsync();

                if (matchedSerialItems.Count != neededSerials)
                {
                    return new SalePostingResult
                    {
                        Success = false,
                        ErrorMessage = $"بعض الأرقام التسلسلية المختارة للصنف '{product.Name}' غير متوفرة في المخزن أو تم صرفها."
                    };
                }

                foreach (var pi in matchedSerialItems)
                {
                    if (pi.Batch != null && pi.Batch.ExpiryDate.HasValue && pi.Batch.ExpiryDate.Value.Date <= branchToday)
                    {
                        return new SalePostingResult
                        {
                            Success = false,
                            ErrorMessage = $"السيريال '{pi.SerialNumber}' تابع لدفعة منتهية الصلاحية ({pi.Batch.BatchCode}) ولا يمكن بيعه."
                        };
                    }
                }
            }

            var allBatchesWithStock = await _context.ProductBatches
                .Where(b => b.ProductId == req.ProductId && b.BranchId == branchId && b.QuantityRemaining > 0 && !b.IsDeleted)
                .ToListAsync();

            var totalAvailableInBatches = allBatchesWithStock
                .Where(b => !b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > branchToday)
                .Sum(b => b.QuantityRemaining);

            if (totalAvailableInBatches < req.TotalBaseQuantity)
            {
                string unitLabel = string.IsNullOrWhiteSpace(product.Unit) ? "وحدة" : product.Unit;
                decimal expiredQty = allBatchesWithStock
                    .Where(b => b.ExpiryDate.HasValue && b.ExpiryDate.Value.Date <= branchToday)
                    .Sum(b => b.QuantityRemaining);
                string expiredNote = expiredQty > 0 ? $" (تنبيه: يوجد {expiredQty:G29} {unitLabel} منتهي الصلاحية لا يمكن بيعه ويجب تكهينه كتالف)" : "";
                return new SalePostingResult
                {
                    Success = false,
                    ErrorMessage = $"الرصيد الصالح للبيع من الصنف '{product.Name}' غير كافٍ. المطلوب: {req.TotalBaseQuantity:G29} {unitLabel}، المتوفر الصالح: {totalAvailableInBatches:G29} {unitLabel}.{expiredNote}"
                };
            }
        }

        // Step 2: Allocate from non-expired batches (FEFO if product has expiry, otherwise FIFO)
        var allocations = new List<AllocatedBatchItem>();
        decimal totalCogs = 0m;
        var allocationToday = branchToday;

        foreach (var req in productTotals)
        {
            var product = await _context.Products
                .FirstOrDefaultAsync(p => p.Id == req.ProductId && !p.IsDeleted);
            if (product == null) continue;

            // Serialized item exact-batch allocation
            if (product.TrackSerialNumbers)
            {
                var providedSerials = items
                    .Where(i => i.ProductId == req.ProductId && i.SerialNumbers != null)
                    .SelectMany(i => i.SerialNumbers!)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var serialEntities = await _context.ProductItems
                    .Include(pi => pi.Batch)
                    .Where(pi => pi.BranchId == branchId && pi.ProductId == product.Id && !pi.IsDeleted &&
                                 pi.Status == ProductItemStatus.InStock && providedSerials.Contains(pi.SerialNumber))
                    .ToListAsync();

                foreach (var sEntity in serialEntities)
                {
                    ProductBatch? b = sEntity.Batch;
                    if (b == null || b.QuantityRemaining <= 0 || b.IsDeleted)
                    {
                        b = await _context.ProductBatches
                            .Where(x => x.ProductId == product.Id && x.BranchId == branchId && x.QuantityRemaining > 0 && !x.IsDeleted)
                            .OrderBy(x => x.ReceivedDate)
                            .FirstOrDefaultAsync();
                    }
                    if (b != null)
                    {
                        b.QuantityRemaining = Math.Max(0, b.QuantityRemaining - 1);
                        b.LastUpdate = _clock.UtcNow;
                    }
                    decimal unitCost = b?.CostPerBaseUnit ?? product.PurchasePrice ?? 0m;
                    totalCogs += unitCost;
                    decimal qtyBefore = product.CurrentQuantity;
                    product.CurrentQuantity = Math.Max(0, product.CurrentQuantity - 1);

                    sEntity.Status = ProductItemStatus.Exited;
                    sEntity.ExitDate = _clock.UtcNow;
                    sEntity.SaleDate = _clock.UtcNow;
                    sEntity.RecipientName = customerInfo;
                    sEntity.LastUpdate = _clock.UtcNow;

                    allocations.Add(new AllocatedBatchItem
                    {
                        ProductId = product.Id,
                        ProductName = product.Name,
                        BatchId = b?.Id ?? 0,
                        BatchCode = b?.BatchCode ?? "SERIAL",
                        ShelfLocation = b?.ShelfLocation ?? product.DefaultShelfLocation,
                        QuantityAllocated = 1,
                        CostPerBaseUnit = unitCost
                    });

                    await _context.StockMovements.AddAsync(new StockMovement
                    {
                        ProductId = product.Id,
                        BranchId = branchId,
                        BatchId = b?.Id,
                        MovementType = StockMovementType.SaleOut,
                        Quantity = 1,
                        QuantityBefore = qtyBefore,
                        QuantityAfter = product.CurrentQuantity,
                        CostPrice = unitCost,
                        UnitPrice = product.UnitPrice,
                        DocumentType = documentType,
                        DocumentId = documentId,
                        Reference = $"{documentNumber} - سيريال {sEntity.SerialNumber}",
                        MovementDate = _clock.UtcNow,
                        UserName = userName
                    });
                }
                continue;
            }

            var candidateBatches = await _context.ProductBatches
                .Where(b => b.ProductId == req.ProductId && b.BranchId == branchId && b.QuantityRemaining > 0 && !b.IsDeleted)
                .ToListAsync();

            var nonExpired = candidateBatches
                .Where(b => !b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > allocationToday);

            List<ProductBatch> batches;
            if (product.HasExpiryDate)
            {
                // FEFO: Earliest Expiry First, then oldest received
                batches = nonExpired
                    .OrderBy(b => b.ExpiryDate.HasValue ? b.ExpiryDate.Value : DateTime.MaxValue)
                    .ThenBy(b => b.ReceivedDate)
                    .ThenBy(b => b.Id)
                    .ToList();
            }
            else
            {
                // FIFO: Oldest Received First
                batches = nonExpired
                    .OrderBy(b => b.ReceivedDate)
                    .ThenBy(b => b.Id)
                    .ToList();
            }

            decimal remainingToDeduct = req.TotalBaseQuantity;

            foreach (var batch in batches)
            {
                if (remainingToDeduct <= 0) break;

                decimal take = Math.Min(remainingToDeduct, batch.QuantityRemaining);
                batch.QuantityRemaining -= take;
                batch.LastUpdate = _clock.UtcNow;

                decimal itemCogs = take * batch.CostPerBaseUnit;
                totalCogs += itemCogs;

                allocations.Add(new AllocatedBatchItem
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    BatchId = batch.Id,
                    BatchCode = batch.BatchCode,
                    ShelfLocation = batch.ShelfLocation ?? product.DefaultShelfLocation,
                    QuantityAllocated = take,
                    CostPerBaseUnit = batch.CostPerBaseUnit
                });

                decimal qtyBefore = product.CurrentQuantity;
                product.CurrentQuantity = Math.Max(0, product.CurrentQuantity - take);

                // Add audit stock movement
                await _context.StockMovements.AddAsync(new StockMovement
                {
                    ProductId = product.Id,
                    BranchId = branchId,
                    BatchId = batch.Id,
                    MovementType = StockMovementType.SaleOut,
                    Quantity = take,
                    QuantityBefore = qtyBefore,
                    QuantityAfter = product.CurrentQuantity,
                    CostPrice = batch.CostPerBaseUnit,
                    UnitPrice = product.UnitPrice,
                    DocumentType = documentType,
                    DocumentId = documentId,
                    Reference = $"{documentNumber} - دفعة {batch.BatchCode} (رف {batch.ShelfLocation ?? "افتراضي"}) {(string.IsNullOrWhiteSpace(customerInfo) ? "" : $"للعميل {customerInfo}")}",
                    MovementDate = _clock.UtcNow,
                    UserName = userName
                });

                remainingToDeduct -= take;
            }

            // Sync Inventory entity if present
            var inv = await _context.Inventories
                .FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branchId && !i.IsDeleted);
            if (inv != null)
            {
                inv.Quantity = product.CurrentQuantity;
                inv.LastUpdate = _clock.UtcNow;
            }
        }

        await _context.SaveChangesAsync();

        return new SalePostingResult
        {
            Success = true,
            TotalCostOfGoodsSold = totalCogs,
            Allocations = allocations
        };
    }

    public async Task<bool> RestoreCustomerReturnAsync(
        int branchId,
        int productId,
        decimal quantity,
        int? originalBatchId,
        int returnDocumentId,
        string returnDocumentNumber,
        string userName)
    {
        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted);
        if (product == null || quantity <= 0) return false;

        ProductBatch? targetBatch = null;
        if (originalBatchId.HasValue && originalBatchId.Value > 0)
        {
            targetBatch = await _context.ProductBatches
                .FirstOrDefaultAsync(b => b.Id == originalBatchId.Value && b.ProductId == productId && !b.IsDeleted);
        }

        if (targetBatch == null)
        {
            // Fallback: restore to the newest batch or create a return batch
            targetBatch = await _context.ProductBatches
                .Where(b => b.ProductId == productId && b.BranchId == branchId && !b.IsDeleted)
                .OrderByDescending(b => b.ReceivedDate)
                .FirstOrDefaultAsync();
        }

        decimal qtyBefore = product.CurrentQuantity;
        product.CurrentQuantity += quantity;

        if (targetBatch != null)
        {
            targetBatch.QuantityRemaining += quantity;
            targetBatch.LastUpdate = _clock.UtcNow;
        }

        await _context.StockMovements.AddAsync(new StockMovement
        {
            ProductId = product.Id,
            BranchId = branchId,
            BatchId = targetBatch?.Id,
            MovementType = StockMovementType.CustomerReturnIn,
            Quantity = quantity,
            QuantityBefore = qtyBefore,
            QuantityAfter = product.CurrentQuantity,
            CostPrice = targetBatch?.CostPerBaseUnit ?? product.PurchasePrice,
            UnitPrice = product.UnitPrice,
            DocumentType = "CustomerReturn",
            DocumentId = returnDocumentId,
            Reference = $"{returnDocumentNumber} - إرجاع من عميل إلى دفعة {(targetBatch != null ? targetBatch.BatchCode : "مخزن عام")}",
            MovementDate = _clock.UtcNow,
            UserName = userName
        });

        var inv = await _context.Inventories
            .FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branchId && !i.IsDeleted);
        if (inv != null)
        {
            inv.Quantity = product.CurrentQuantity;
            inv.LastUpdate = _clock.UtcNow;
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeductSupplierReturnAsync(
        int branchId,
        int productId,
        decimal quantity,
        int? originalBatchId,
        int returnDocumentId,
        string returnDocumentNumber,
        string userName)
    {
        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted);
        if (product == null || quantity <= 0) return false;

        ProductBatch? targetBatch = null;
        if (originalBatchId.HasValue && originalBatchId.Value > 0)
        {
            targetBatch = await _context.ProductBatches
                .FirstOrDefaultAsync(b => b.Id == originalBatchId.Value && b.ProductId == productId && !b.IsDeleted);
        }

        if (targetBatch == null)
        {
            targetBatch = await _context.ProductBatches
                .Where(b => b.ProductId == productId && b.BranchId == branchId && b.QuantityRemaining >= quantity && !b.IsDeleted)
                .OrderBy(b => b.ReceivedDate)
                .FirstOrDefaultAsync();
        }

        if (targetBatch != null)
        {
            targetBatch.QuantityRemaining = Math.Max(0, targetBatch.QuantityRemaining - quantity);
            targetBatch.LastUpdate = _clock.UtcNow;
        }

        decimal qtyBefore = product.CurrentQuantity;
        product.CurrentQuantity = Math.Max(0, product.CurrentQuantity - quantity);

        await _context.StockMovements.AddAsync(new StockMovement
        {
            ProductId = product.Id,
            BranchId = branchId,
            BatchId = targetBatch?.Id,
            MovementType = StockMovementType.SupplierReturnOut,
            Quantity = quantity,
            QuantityBefore = qtyBefore,
            QuantityAfter = product.CurrentQuantity,
            CostPrice = targetBatch?.CostPerBaseUnit ?? product.PurchasePrice,
            UnitPrice = product.UnitPrice,
            DocumentType = "SupplierReturn",
            DocumentId = returnDocumentId,
            Reference = $"{returnDocumentNumber} - مرتجع مورد من دفعة {(targetBatch != null ? targetBatch.BatchCode : "مخزن عام")}",
            MovementDate = _clock.UtcNow,
            UserName = userName
        });

        var inv = await _context.Inventories
            .FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branchId && !i.IsDeleted);
        if (inv != null)
        {
            inv.Quantity = product.CurrentQuantity;
            inv.LastUpdate = _clock.UtcNow;
        }

        await _context.SaveChangesAsync();
        return true;
    }
}
