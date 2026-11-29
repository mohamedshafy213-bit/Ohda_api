using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Contracts.DTOs.WarehouseBin;
using Contracts.Interfaces.Repository;
using Entities.Models.Databases;
using Entities.Models.Tables;
using LoggerService;
using MapsterMapper;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Repositories.Repositories;

namespace Repositories.Models;

public class WarehouseBinRepository
    : RepositoryBase<WarehouseBin, WarehouseBinDto, WarehouseBinCreateDto, WarehouseBinUpdateDto>, IWarehouseBinRepository
{
    public WarehouseBinRepository(
        ILoggerManager logger,
        RepositoryContext repositoryContext,
        IHttpContextAccessor httpContextAccessor,
        IMapper mapper)
        : base(logger, repositoryContext, httpContextAccessor, mapper)
    {
    }

    public async Task<WarehouseBin?> GetByIdAsync(int id)
    {
        return await RepositoryContext.WarehouseBins
            .Include(b => b.Department)
            .FirstOrDefaultAsync(b => b.Id == id && !b.IsDeleted);
    }

    public async Task<IEnumerable<WarehouseBin>> GetAllWithDetailsAsync(int? departmentId = null)
    {
        var query = RepositoryContext.WarehouseBins
            .Include(b => b.Department)
            .Where(b => !b.IsDeleted);

        if (departmentId.HasValue && departmentId.Value > 0)
        {
            query = query.Where(b => b.DepartmentId == departmentId.Value);
        }

        return await query.OrderBy(b => b.Code).ToListAsync();
    }

    public async Task<IEnumerable<ProductItem>> GetItemsByBinIdAsync(int binId)
    {
        return await RepositoryContext.ProductItems
            .Include(pi => pi.Product)
            .Where(pi => pi.BinId == binId && !pi.IsDeleted)
            .OrderBy(pi => pi.SerialNumber)
            .ToListAsync();
    }

    public async Task<List<WarehouseBinDto>> GetBinsWithCountsAsync(int? departmentId = null)
    {
        var query = RepositoryContext.WarehouseBins
            .Include(b => b.Department)
            .AsNoTracking()
            .Where(b => !b.IsDeleted);

        if (departmentId.HasValue && departmentId.Value > 0)
        {
            query = query.Where(b => b.DepartmentId == departmentId.Value);
        }

        var bins = await query.OrderBy(b => b.Code).ToListAsync();

        var products = await RepositoryContext.Products
            .AsNoTracking()
            .Where(p => !p.IsDeleted && !string.IsNullOrWhiteSpace(p.DefaultShelfLocation) && p.CurrentQuantity > 0)
            .Select(p => new {
                p.Id,
                p.Name,
                p.DefaultShelfLocation,
                p.CurrentQuantity,
                p.TrackSerialNumbers
            })
            .ToListAsync();

        var serializedCounts = await RepositoryContext.ProductItems
            .AsNoTracking()
            .Where(pi => pi.BinId.HasValue && !pi.IsDeleted && pi.Status == Entities.Models.Enums.ProductItemStatus.InStock)
            .GroupBy(pi => pi.BinId!.Value)
            .Select(g => new { BinId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.BinId, x => x.Count);

        var result = new List<WarehouseBinDto>();
        foreach (var b in bins)
        {
            int serCount = serializedCounts.TryGetValue(b.Id, out int sc) ? sc : 0;
            decimal nonSerCount = 0;
            string bName = b.Name?.Trim().ToLowerInvariant() ?? "";
            string bCode = b.Code?.Trim().ToLowerInvariant() ?? "";
            string deptName = b.Department?.Name?.Trim().ToLowerInvariant() ?? "";

            foreach (var p in products)
            {
                if (p.TrackSerialNumbers) continue;

                string loc = (p.DefaultShelfLocation ?? "").Trim().ToLowerInvariant();
                bool matches = false;

                if (loc.StartsWith("[") && loc.Contains("]"))
                {
                    int closeIdx = loc.IndexOf(']');
                    string pDept = loc.Substring(1, closeIdx - 1).Trim();
                    string pShelf = loc.Substring(closeIdx + 1).Trim();

                    bool deptMatches = string.IsNullOrEmpty(pDept) || string.IsNullOrEmpty(deptName) || deptName.Contains(pDept) || pDept.Contains(deptName);
                    if (deptMatches && (!string.IsNullOrEmpty(bName) && (pShelf == bName || pShelf.Contains(bName) || bName.Contains(pShelf)) ||
                                        !string.IsNullOrEmpty(bCode) && (pShelf == bCode || pShelf.Contains(bCode) || bCode.Contains(pShelf))))
                    {
                        matches = true;
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(bCode) && loc.Contains(bCode)) matches = true;
                    else if (!string.IsNullOrEmpty(bName) && (loc == bName || loc.Contains(bName) || bName.Contains(loc))) matches = true;
                }

                if (matches)
                {
                    nonSerCount += p.CurrentQuantity;
                }
            }

            result.Add(new WarehouseBinDto
            {
                Id = b.Id,
                Code = b.Code,
                Name = b.Name,
                Aisle = b.Aisle,
                Shelf = b.Shelf,
                Capacity = b.Capacity,
                Description = b.Description,
                IsActive = b.IsActive,
                DepartmentId = b.DepartmentId,
                DepartmentName = b.Department != null ? b.Department.Name : "غير محدد",
                ItemsCount = serCount + (int)Math.Round(nonSerCount),
                InsertDate = b.InsertDate,
                LastUpdate = b.LastUpdate
            });
        }

        return result;
    }

    public async Task<List<WarehouseBinItemDto>> GetBinItemsDtoAsync(int binId)
    {
        var bin = await RepositoryContext.WarehouseBins
            .Include(b => b.Department)
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == binId && !b.IsDeleted);

        var list = await RepositoryContext.ProductItems
            .AsNoTracking()
            .Where(pi => pi.BinId == binId && !pi.IsDeleted)
            .OrderBy(pi => pi.SerialNumber)
            .Select(pi => new WarehouseBinItemDto
            {
                Id = pi.Id,
                ProductId = pi.ProductId,
                ProductName = pi.Product != null ? pi.Product.Name : "Unknown",
                ProductSKU = pi.Product != null ? pi.Product.SKU : "N/A",
                SerialNumber = pi.SerialNumber,
                QRCode = pi.QRCode,
                Status = (int)pi.Status,
                StatusLabel = pi.Status == Entities.Models.Enums.ProductItemStatus.InStock ? "متوفر بالمستودع" :
                              pi.Status == Entities.Models.Enums.ProductItemStatus.Exited ? "منصرف كعهدة" :
                              pi.Status == Entities.Models.Enums.ProductItemStatus.Damaged ? "تالف" :
                              pi.Status == Entities.Models.Enums.ProductItemStatus.InMaintenance ? "تحت الصيانة" : "أخرى",
                Place = pi.Place,
                InsertDate = pi.InsertDate
            })
            .ToListAsync();

        if (bin != null)
        {
            string bName = bin.Name?.Trim().ToLowerInvariant() ?? "";
            string bCode = bin.Code?.Trim().ToLowerInvariant() ?? "";
            string deptName = bin.Department?.Name?.Trim().ToLowerInvariant() ?? "";

            var nonSerProducts = await RepositoryContext.Products
                .AsNoTracking()
                .Where(p => !p.IsDeleted && !p.TrackSerialNumbers && !string.IsNullOrWhiteSpace(p.DefaultShelfLocation) && p.CurrentQuantity > 0)
                .ToListAsync();

            foreach (var p in nonSerProducts)
            {
                string loc = (p.DefaultShelfLocation ?? "").Trim().ToLowerInvariant();
                bool matches = false;

                if (loc.StartsWith("[") && loc.Contains("]"))
                {
                    int closeIdx = loc.IndexOf(']');
                    string pDept = loc.Substring(1, closeIdx - 1).Trim();
                    string pShelf = loc.Substring(closeIdx + 1).Trim();

                    bool deptMatches = string.IsNullOrEmpty(pDept) || string.IsNullOrEmpty(deptName) || deptName.Contains(pDept) || pDept.Contains(deptName);
                    if (deptMatches && (!string.IsNullOrEmpty(bName) && (pShelf == bName || pShelf.Contains(bName) || bName.Contains(pShelf)) ||
                                        !string.IsNullOrEmpty(bCode) && (pShelf == bCode || pShelf.Contains(bCode) || bCode.Contains(pShelf))))
                    {
                        matches = true;
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(bCode) && loc.Contains(bCode)) matches = true;
                    else if (!string.IsNullOrEmpty(bName) && (loc == bName || loc.Contains(bName) || bName.Contains(loc))) matches = true;
                }

                if (matches)
                {
                    list.Add(new WarehouseBinItemDto
                    {
                        Id = p.Id,
                        ProductId = p.Id,
                        ProductName = p.Name,
                        ProductSKU = p.SKU ?? "N/A",
                        SerialNumber = "N/A (صنف مخزني)",
                        QRCode = p.Barcode ?? "",
                        Status = (int)Entities.Models.Enums.ProductItemStatus.InStock,
                        StatusLabel = $"{p.CurrentQuantity} {p.Unit ?? "قطعة"}",
                        Place = bin.Name,
                        InsertDate = p.InsertDate
                    });
                }
            }
        }

        return list;
    }

    public async Task<(bool Success, string Message)> AssignProductToBinAsync(int binId, int productId, int quantity)
    {
        var bin = await RepositoryContext.WarehouseBins.Include(b => b.Department).FirstOrDefaultAsync(b => b.Id == binId && !b.IsDeleted);
        if (bin == null)
            return (false, "الرف غير موجود أو تم حذفه.");

        var product = await RepositoryContext.Products.FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted);
        if (product == null)
            return (false, "الصنف المحدد غير موجود.");

        if (quantity <= 0) quantity = 1;

        // If product is non-serialized (oil, filters, spare parts)
        if (!product.TrackSerialNumbers)
        {
            string shelfStr = bin.Department != null ? $"[{bin.Department.Name}] {bin.Name}" : bin.Name;
            product.DefaultShelfLocation = shelfStr;
            product.LastUpdate = DateTime.UtcNow;

            var inventoryRec = await RepositoryContext.Inventories.FirstOrDefaultAsync(inv => inv.ProductId == productId && !inv.IsDeleted);
            if (inventoryRec != null)
            {
                inventoryRec.BinId = binId;
            }

            var batch = await RepositoryContext.ProductBatches.FirstOrDefaultAsync(b => b.ProductId == productId && !b.IsDeleted);
            if (batch != null)
            {
                batch.ShelfLocation = shelfStr;
            }

            await RepositoryContext.SaveChangesAsync();
            return (true, $"تم تسكين الصنف '{product.Name}' بنجاح في الرف {bin.Code} ({bin.Name})");
        }

        int currentCount = await RepositoryContext.ProductItems.CountAsync(pi => pi.BinId == binId && !pi.IsDeleted);
        if (bin.Capacity.HasValue && bin.Capacity.Value > 0)
        {
            int remaining = bin.Capacity.Value - currentCount;
            if (quantity > remaining)
            {
                return (false, $"السعة المتبقية في الرف ({remaining}) لا تكفي لتسكين الكمية المطلوبة ({quantity}).");
            }
        }

        // Find available unassigned product items in stock
        var availableItems = await RepositoryContext.ProductItems
            .Where(pi => pi.ProductId == productId && pi.Status == Entities.Models.Enums.ProductItemStatus.InStock && !pi.IsDeleted && pi.BinId != binId)
            .Take(quantity)
            .ToListAsync();

        int assignedCount = 0;
        foreach (var item in availableItems)
        {
            item.BinId = binId;
            item.Place = bin.Name;
            item.LastUpdate = DateTime.UtcNow;
            assignedCount++;
        }

        // If more items requested than existing unassigned items, create new serialized items for the remaining quantity
        int needed = quantity - assignedCount;
        if (needed > 0)
        {
            string barcode = !string.IsNullOrWhiteSpace(product.Barcode) ? product.Barcode : (!string.IsNullOrWhiteSpace(product.SKU) ? product.SKU : "PRD");
            for (int i = 0; i < needed; i++)
            {
                string guidSuffix = Guid.NewGuid().ToString().Substring(0, 8).ToUpper();
                string serialNumber = $"SN-{barcode}-{guidSuffix}";
                string qrCode = $"QR-{serialNumber}";
                var newItem = new ProductItem
                {
                    ProductId = productId,
                    SerialNumber = serialNumber,
                    QRCode = qrCode,
                    Status = Entities.Models.Enums.ProductItemStatus.InStock,
                    BinId = binId,
                    Place = bin.Name,
                    BranchId = bin.BranchId,
                    InsertDate = DateTime.UtcNow,
                    IsDeleted = false
                };
                await RepositoryContext.ProductItems.AddAsync(newItem);
                assignedCount++;
            }
        }

        // Also associate inventory record if not linked
        var inventory = await RepositoryContext.Inventories.FirstOrDefaultAsync(inv => inv.ProductId == productId && !inv.IsDeleted);
        if (inventory != null && inventory.BinId == null)
        {
            inventory.BinId = binId;
        }

        await RepositoryContext.SaveChangesAsync();
        return (true, $"تم تسكين {assignedCount} قطعة من '{product.Name}' بنجاح في الرف {bin.Code} ({bin.Name})");
    }

    public async Task<(bool Success, string Message)> UnassignItemFromBinAsync(int binId, int itemId)
    {
        var item = await RepositoryContext.ProductItems.FirstOrDefaultAsync(pi => pi.Id == itemId && !pi.IsDeleted);
        if (item == null)
            return (false, "الجهاز أو الصنف غير موجود.");

        item.BinId = null;
        item.LastUpdate = DateTime.UtcNow;
        await RepositoryContext.SaveChangesAsync();

        return (true, "تم إلغاء تسكين الجهاز من الرف بنجاح.");
    }

    public async Task<(bool Success, string Message)> UnassignProductFromBinAsync(int binId, int productId)
    {
        var product = await RepositoryContext.Products.FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted);
        if (product != null)
        {
            product.DefaultShelfLocation = null;
            product.LastUpdate = DateTime.UtcNow;
        }

        var items = await RepositoryContext.ProductItems
            .Where(pi => pi.BinId == binId && pi.ProductId == productId && !pi.IsDeleted)
            .ToListAsync();

        foreach (var it in items)
        {
            it.BinId = null;
            it.LastUpdate = DateTime.UtcNow;
        }

        await RepositoryContext.SaveChangesAsync();
        return (true, "تم إلغاء تسكين الصنف من الرف بنجاح.");
    }
}

