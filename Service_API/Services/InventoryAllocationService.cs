using Contracts.DTOs.Inventory;
using Contracts.Interfaces.Services;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Services;

public class InventoryAllocationService : IInventoryAllocationService
{
    private readonly RepositoryContext _context;

    public InventoryAllocationService(RepositoryContext context)
    {
        _context = context;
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

        // Step 1: Pre-check availability for ALL products across their batches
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

            var totalAvailableInBatches = await _context.ProductBatches
                .Where(b => b.ProductId == req.ProductId && b.BranchId == branchId && b.QuantityRemaining > 0 && !b.IsDeleted)
                .SumAsync(b => b.QuantityRemaining);

            if (totalAvailableInBatches < req.TotalBaseQuantity)
            {
                string unitLabel = string.IsNullOrWhiteSpace(product.Unit) ? "وحدة" : product.Unit;
                return new SalePostingResult
                {
                    Success = false,
                    ErrorMessage = $"الرصيد المتاح من الصنف '{product.Name}' غير كافٍ. المطلوب: {req.TotalBaseQuantity:G29} {unitLabel}، المتوفر الفعلي في المخزن: {totalAvailableInBatches:G29} {unitLabel}."
                };
            }
        }

        // Step 2: Allocate from batches (FEFO if product has expiry, otherwise FIFO)
        var allocations = new List<AllocatedBatchItem>();
        decimal totalCogs = 0m;

        foreach (var req in productTotals)
        {
            var product = await _context.Products
                .FirstOrDefaultAsync(p => p.Id == req.ProductId && !p.IsDeleted);
            if (product == null) continue;

            var batchesQuery = _context.ProductBatches
                .Where(b => b.ProductId == req.ProductId && b.BranchId == branchId && b.QuantityRemaining > 0 && !b.IsDeleted);

            List<ProductBatch> batches;
            if (product.HasExpiryDate)
            {
                // FEFO: Earliest Expiry First, then oldest received
                batches = await batchesQuery
                    .OrderBy(b => b.ExpiryDate.HasValue ? b.ExpiryDate.Value : DateTime.MaxValue)
                    .ThenBy(b => b.ReceivedDate)
                    .ThenBy(b => b.Id)
                    .ToListAsync();
            }
            else
            {
                // FIFO: Oldest Received First
                batches = await batchesQuery
                    .OrderBy(b => b.ReceivedDate)
                    .ThenBy(b => b.Id)
                    .ToListAsync();
            }

            decimal remainingToDeduct = req.TotalBaseQuantity;

            foreach (var batch in batches)
            {
                if (remainingToDeduct <= 0) break;

                decimal take = Math.Min(remainingToDeduct, batch.QuantityRemaining);
                batch.QuantityRemaining -= take;
                batch.LastUpdate = DateTime.UtcNow;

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
                    MovementDate = DateTime.UtcNow,
                    UserName = userName
                });

                remainingToDeduct -= take;
            }

            // Sync Inventory entity if present
            var inv = await _context.Inventories
                .FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branchId && !i.IsDeleted);
            if (inv != null)
            {
                inv.Quantity = (int)product.CurrentQuantity;
                inv.LastUpdate = DateTime.UtcNow;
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
            targetBatch.LastUpdate = DateTime.UtcNow;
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
            MovementDate = DateTime.UtcNow,
            UserName = userName
        });

        var inv = await _context.Inventories
            .FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branchId && !i.IsDeleted);
        if (inv != null)
        {
            inv.Quantity = (int)product.CurrentQuantity;
            inv.LastUpdate = DateTime.UtcNow;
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
            targetBatch.LastUpdate = DateTime.UtcNow;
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
            MovementDate = DateTime.UtcNow,
            UserName = userName
        });

        var inv = await _context.Inventories
            .FirstOrDefaultAsync(i => i.ProductId == product.Id && i.BranchId == branchId && !i.IsDeleted);
        if (inv != null)
        {
            inv.Quantity = (int)product.CurrentQuantity;
            inv.LastUpdate = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
        return true;
    }
}
