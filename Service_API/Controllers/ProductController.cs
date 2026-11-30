using Contracts.DTOs.Product;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Tables;
using Entities.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.BaseControllers;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ProductController : BaseController<Product, ProductDto, ProductCreateDto, ProductUpdateDto>
{
    private readonly IRepositoryWrapper _repositoryWrapper;
    private readonly RepositoryContext _context;

    public ProductController(IRepositoryWrapper repositoryWrapper, RepositoryContext context)
    {
        _repositoryWrapper = repositoryWrapper;
        _repository = repositoryWrapper.Products;
        _context = context;
    }

    [HttpDelete("{id}")]
    public override async Task<IActionResult> Delete([FromRoute] string id)
    {
        if (!int.TryParse(id, out var productId))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "معرف المنتج غير صالح." });

        var existingProduct = await _context.Products.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == productId);
        if (existingProduct == null)
        {
            _repositoryWrapper.Products.InvalidateCache();
            return Ok(new SingleObjectResponseModel
            {
                IsDone = true,
                ReturnMessage = "تم حذف الصنف وتحديث القائمة بنجاح."
            });
        }

        if (existingProduct.IsDeleted)
        {
            _repositoryWrapper.Products.InvalidateCache();
            _repositoryWrapper.Inventories.InvalidateCache();
            return Ok(new SingleObjectResponseModel
            {
                IsDone = true,
                ReturnMessage = "الصنف محذوف بالفعل، وتم تحديث القائمة بنجاح."
            });
        }

        // Check if product is involved in active or historical exit requests
        var exitRequestsCount = await _context.ProductExitRequestItems
            .Include(i => i.ProductExitRequest)
            .CountAsync(i => i.ProductId == productId && !i.IsDeleted && i.ProductExitRequest != null && !i.ProductExitRequest.IsDeleted);

        // Check if product is involved in entry requests
        var entryRequestsCount = await _context.ProductEntryRequestItems
            .Include(i => i.ProductEntryRequest)
            .CountAsync(i => i.ProductId == productId && !i.IsDeleted && i.ProductEntryRequest != null && !i.ProductEntryRequest.IsDeleted);

        // Check if product is involved in orders
        var ordersCount = await _context.OrderDetails
            .CountAsync(o => o.ProductId == productId && !o.IsDeleted);

        // Check if any product item is actively assigned to an employee or in custody (not InStock)
        var assignedItemsCount = await _context.ProductItems
            .CountAsync(pi => pi.ProductId == productId && !pi.IsDeleted && pi.Status != ProductItemStatus.InStock);

        if (exitRequestsCount > 0 || entryRequestsCount > 0 || ordersCount > 0 || assignedItemsCount > 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"لا يمكن حذف هذا الصنف لوجود ارتباطات سارية أو تاريخية به (طلبات صرف: {exitRequestsCount}، طلبات إدخال: {entryRequestsCount}، عهد مستلمة: {assignedItemsCount}). يرجى إلغاء أو معالجة تلك الارتباطات أولاً."
            });
        }

        // Safe cascade cleanup for unused inventory and in-stock items
        var strategy = _context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var productItems = await _context.ProductItems.Where(pi => pi.ProductId == productId && !pi.IsDeleted).ToListAsync();
                foreach (var item in productItems)
                {
                    item.IsDeleted = true;
                    item.DeleteDate = DateTime.UtcNow;
                }

                var inventories = await _context.Inventories.Where(i => i.ProductId == productId && !i.IsDeleted).ToListAsync();
                foreach (var inv in inventories)
                {
                    inv.IsDeleted = true;
                    inv.DeleteDate = DateTime.UtcNow;
                    inv.Quantity = 0;
                }

                existingProduct.IsDeleted = true;
                existingProduct.DeleteDate = DateTime.UtcNow;

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                _repositoryWrapper.Products.InvalidateCache();
                _repositoryWrapper.Inventories.InvalidateCache();

                return Ok(new SingleObjectResponseModel
                {
                    IsDone = true,
                    ReturnMessage = "تم حذف الصنف ورصيده في المخزن بنجاح."
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = $"فشل حذف الصنف: {ex.Message}"
                });
            }
        });
    }

    [HttpGet]
    public override async Task<IActionResult> GetAll([FromQuery] int? pageNumber = null, [FromQuery] int? pageSize = null)
    {
        var response = await _repositoryWrapper.Products.FindAll(pageNumber, pageSize);
        var dtos = (response as ListOfObjectsResponseModel<ProductDto>)?.Objects;
        if (dtos != null && dtos.Any())
        {
            var productIds = dtos.Select(d => d.Id).ToList();
            var productsDb = await _context.Products.Where(p => productIds.Contains(p.Id)).ToListAsync();
            var productMap = productsDb.ToDictionary(p => p.Id);

            var quantities = await _repositoryWrapper.Inventories.GetQuantitiesByProductIdsAsync(productIds);
            var serialCounts = await _context.ProductItems.AsNoTracking()
                .Where(pi => productIds.Contains(pi.ProductId) && !pi.IsDeleted && pi.Status == ProductItemStatus.InStock)
                .GroupBy(pi => pi.ProductId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);

            foreach (var dto in dtos)
            {
                if (productMap.TryGetValue(dto.Id, out var prod))
                {
                    dto.Unit = prod.Unit ?? "قطعة";
                    dto.CurrentQuantity = prod.CurrentQuantity;
                    dto.MinQuantity = prod.MinQuantity;
                    dto.TrackSerialNumbers = prod.TrackSerialNumbers;
                    dto.HasExpiryDate = prod.HasExpiryDate;
                    dto.ExpiryAlertDays = prod.ExpiryAlertDays;
                    dto.DefaultShelfLocation = prod.DefaultShelfLocation;
                    if (prod.TrackSerialNumbers && prod.CurrentQuantity > 0)
                    {
                        int inStockSer = serialCounts.TryGetValue(dto.Id, out int sc) ? sc : 0;
                        dto.MissingSerialsCount = Math.Max(0, (int)prod.CurrentQuantity - inStockSer);
                    }
                }
                decimal qty = quantities.TryGetValue(dto.Id, out decimal q) ? q : 0m;
                dto.Amount = (int)qty;
                dto.Quantity = prod != null ? prod.CurrentQuantity : qty;
                if (dto.CurrentQuantity == 0 && qty > 0)
                {
                    dto.CurrentQuantity = qty;
                }
            }
        }
        return HandleResponse(response);
    }

    [HttpPost]
    public override async Task<IActionResult> Create([FromBody] ProductCreateDto createDto)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        if (string.IsNullOrWhiteSpace(createDto.Name))
        {
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = Contracts.enums.ErrorCatalog.missingValues,
                IsDone = false,
                ReturnMessage = "اسم المنتج / الصنف مطلوب."
            });
        }

        // Auto-generate sequential SKU (P-000123) per branch if omitted (no date in SKU)
        var branchIdClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        int seqBranchId = int.TryParse(branchIdClaim, out var bSeq) && bSeq > 0 
            ? bSeq 
            : (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0 ? _context.CurrentBranchId.Value : 1);
        if (string.IsNullOrWhiteSpace(createDto.SKU))
        {
            int countInBranch = await _context.Products.IgnoreQueryFilters().CountAsync(p => p.BranchId == seqBranchId);
            createDto.SKU = $"P-{(countInBranch + 1):D6}";
        }

        // Auto-generate Barcode if omitted
        if (string.IsNullOrWhiteSpace(createDto.Barcode))
        {
            createDto.Barcode = createDto.SKU;
        }

        // Map CostPrice and SellingPrice if provided
        if (createDto.CostPrice.HasValue)
        {
            createDto.PurchasePrice = createDto.CostPrice.Value;
        }
        if (createDto.SellingPrice.HasValue)
        {
            createDto.UnitPrice = createDto.SellingPrice.Value;
        }

        if (createDto.CategoryId <= 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = Contracts.enums.ErrorCatalog.missingValues,
                IsDone = false,
                ReturnMessage = "يرجى اختيار تصنيف / فئة صالحة للمنتج."
            });
        }

        // Check if SKU already exists
        var existingSku = await _repositoryWrapper.Products.GetBySKUAsync(createDto.SKU.Trim());
        if (existingSku != null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = Contracts.enums.ErrorCatalog.missingValues,
                IsDone = false,
                ReturnMessage = $"رمز الصنف (SKU) '{createDto.SKU}' مستخدم بالفعل لمنتج آخر."
            });
        }

        // Check if Barcode already exists (if provided)
        if (!string.IsNullOrWhiteSpace(createDto.Barcode))
        {
            var existingBarcode = await _repositoryWrapper.Products.GetByBarcodeAsync(createDto.Barcode.Trim());
            if (existingBarcode != null)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    ErrorCode = Contracts.enums.ErrorCatalog.missingValues,
                    IsDone = false,
                    ReturnMessage = $"الباركود '{createDto.Barcode}' مسجل مسبقاً لصنف آخر ({existingBarcode.Name})."
                });
            }
        }

        // Enforce MaxProducts quota configured by SuperAdmin
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        bool isSuperAdmin = User.IsInRole("SuperAdmin");
        if (int.TryParse(branchClaim, out var userBranchId) && userBranchId > 0 && !isSuperAdmin)
        {
            var branch = await _repositoryWrapper.Branches.GetByIdAsync(userBranchId);
            if (branch != null && branch.MaxProducts > 0)
            {
                var currentProductCount = await _repositoryWrapper.Branches.GetActiveProductCountAsync(userBranchId);
                if (currentProductCount >= branch.MaxProducts)
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        ErrorCode = Contracts.enums.ErrorCatalog.missingValues,
                        IsDone = false,
                        ReturnMessage = $"لقد تم استهلاك الحد الأقصى للأصناف والمنتجات المسموح بها لهذا الفرع ({branch.MaxProducts} صنف). تم تعيين هذا الحد بواسطة مدير المنصة (SuperAdmin)."
                    });
                }
            }
        }

        var strategy = _context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var response = await _repositoryWrapper.Products.Create(createDto);
                if (!response.IsDone)
                {
                    await transaction.RollbackAsync();
                    return HandleResponse(response);
                }

                var createdProduct = (response as SingleObjectResponseModel<ProductDto>)?.SingleObject;
                if (createdProduct != null)
                {
                    decimal initialAmount = createDto.InitialQuantity.HasValue && createDto.InitialQuantity.Value > 0 
                        ? createDto.InitialQuantity.Value 
                        : 0;

                    // Create corresponding Inventory record
                    await _repositoryWrapper.Inventories.Create(new Contracts.DTOs.Inventory.InventoryCreateDto
                    {
                        ProductId = createdProduct.Id,
                        Quantity = initialAmount,
                        MinStock = createDto.MinQuantity > 0 ? createDto.MinQuantity : 5,
                        MaxStock = 500
                    });

                    // Update entity fields
                    var prodEntity = await _context.Products.FirstOrDefaultAsync(p => p.Id == createdProduct.Id);
                    if (prodEntity != null)
                    {
                        prodEntity.CurrentQuantity = initialAmount;
                        prodEntity.Unit = string.IsNullOrWhiteSpace(createDto.Unit) ? "قطعة" : createDto.Unit;
                        prodEntity.MinQuantity = createDto.MinQuantity > 0 ? createDto.MinQuantity : 5;
                        if (createDto.CostPrice.HasValue) prodEntity.PurchasePrice = createDto.CostPrice.Value;
                        if (createDto.SellingPrice.HasValue) prodEntity.UnitPrice = createDto.SellingPrice.Value;
                        prodEntity.IsMeasurable = createDto.IsMeasurable;
                        prodEntity.TrackSerialNumbers = createDto.TrackSerialNumbers;
                        prodEntity.HasExpiryDate = createDto.HasExpiryDate;
                        prodEntity.DefaultShelfLocation = createDto.DefaultShelfLocation;

                        if (createDto.Packages != null && createDto.Packages.Any())
                        {
                            foreach (var pkg in createDto.Packages)
                            {
                                if (!string.IsNullOrWhiteSpace(pkg.Name) && pkg.Multiplier > 0)
                                {
                                    await _context.ProductPackages.AddAsync(new ProductPackage
                                    {
                                        ProductId = prodEntity.Id,
                                        BranchId = prodEntity.BranchId,
                                        Name = pkg.Name.Trim(),
                                        Multiplier = pkg.Multiplier,
                                        Barcode = pkg.Barcode?.Trim(),
                                        SalePrice = pkg.SalePrice,
                                        InsertDate = DateTime.UtcNow
                                    });
                                }
                            }
                        }

                        if (initialAmount > 0)
                        {
                            var batch = new ProductBatch
                            {
                                BranchId = prodEntity.BranchId,
                                ProductId = prodEntity.Id,
                                BatchCode = $"BATCH-INIT-{prodEntity.SKU}",
                                ReceivedDate = DateTime.UtcNow,
                                CostPerBaseUnit = createDto.CostPrice ?? 0,
                                QuantityReceived = initialAmount,
                                QuantityRemaining = initialAmount,
                                ShelfLocation = prodEntity.DefaultShelfLocation ?? "الرف الرئيسي",
                                Notes = "رصيد افتتاحي أولي"
                            };
                            await _context.ProductBatches.AddAsync(batch);
                            await _context.SaveChangesAsync();

                            await _context.StockMovements.AddAsync(new StockMovement
                            {
                                BranchId = prodEntity.BranchId,
                                ProductId = prodEntity.Id,
                                BatchId = batch.Id,
                                MovementType = StockMovementType.PurchaseIn,
                                Quantity = initialAmount,
                                QuantityBefore = 0,
                                QuantityAfter = initialAmount,
                                CostPrice = createDto.CostPrice ?? 0,
                                UnitPrice = createDto.SellingPrice ?? 0,
                                Reference = "رصيد افتتاحي",
                                Notes = "تم قيد رصيد أول المدة عند إنشاء الصنف",
                                MovementDate = DateTime.UtcNow,
                                UserName = User.Identity?.Name ?? "Admin"
                            });
                        }

                        await _context.SaveChangesAsync();
                        createdProduct.Unit = prodEntity.Unit;
                        createdProduct.CurrentQuantity = initialAmount;
                        createdProduct.MinQuantity = prodEntity.MinQuantity;
                    }

                    await _repositoryWrapper.SaveAsync();

                    createdProduct.Amount = 0;
                    createdProduct.Quantity = initialAmount;
                }

                await transaction.CommitAsync();
                _repositoryWrapper.Products.InvalidateCache();
                _repositoryWrapper.Inventories.InvalidateCache();
                return HandleResponse(response);
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException dbEx)
            {
                await transaction.RollbackAsync();
                var innerMsg = dbEx.InnerException?.Message ?? dbEx.Message;
                return BadRequest(new SingleObjectResponseModel
                {
                    ErrorCode = Contracts.enums.ErrorCatalog.DataBaseFauiler,
                    IsDone = false,
                    ReturnMessage = $"تعذر حفظ الصنف: تأكد من عدم تكرار الباركود أو السيريال وصحة البيانات المدخلة ({innerMsg})"
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new SingleObjectResponseModel
                {
                    ErrorCode = Contracts.enums.ErrorCatalog.missingValues,
                    IsDone = false,
                    ReturnMessage = $"حدث خطأ أثناء حفظ المنتج: {ex.Message}"
                });
            }
        });
    }

    [HttpPut("{id}")]
    public override async Task<IActionResult> Update([FromRoute] string id, [FromBody] ProductUpdateDto updateDto)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var response = await _repositoryWrapper.Products.Update(id, updateDto);
        if (response.IsDone)
        {
            int productId = Convert.ToInt32(id);
            var prod = await _context.Products.FirstOrDefaultAsync(p => p.Id == productId);
            if (prod != null)
            {
                if (!string.IsNullOrWhiteSpace(updateDto.Unit)) prod.Unit = updateDto.Unit;
                if (updateDto.CostPrice.HasValue) prod.PurchasePrice = updateDto.CostPrice.Value;
                if (updateDto.SellingPrice.HasValue) prod.UnitPrice = updateDto.SellingPrice.Value;
                if (updateDto.MinQuantity > 0) prod.MinQuantity = updateDto.MinQuantity;
                prod.TrackSerialNumbers = updateDto.TrackSerialNumbers;
                prod.HasExpiryDate = updateDto.HasExpiryDate;
                if (updateDto.DefaultShelfLocation != null) prod.DefaultShelfLocation = updateDto.DefaultShelfLocation;

                // Allow initializing stock if current stock is 0 and user provided a positive initial quantity
                if (prod.CurrentQuantity == 0 && updateDto.CurrentQuantity > 0)
                {
                    prod.CurrentQuantity = updateDto.CurrentQuantity;
                    var inv = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == prod.Id && i.BranchId == prod.BranchId);
                    if (inv != null) inv.Quantity = updateDto.CurrentQuantity;
                    else await _context.Inventories.AddAsync(new Inventory { BranchId = prod.BranchId, ProductId = prod.Id, Quantity = updateDto.CurrentQuantity, MinStock = prod.MinQuantity, MaxStock = 500 });

                    var existingBatch = await _context.ProductBatches.FirstOrDefaultAsync(b => b.ProductId == prod.Id && b.BranchId == prod.BranchId && !b.IsDeleted);
                    if (existingBatch != null)
                    {
                        existingBatch.QuantityRemaining = updateDto.CurrentQuantity;
                        existingBatch.QuantityReceived = updateDto.CurrentQuantity;
                        if (updateDto.CostPrice.HasValue) existingBatch.CostPerBaseUnit = updateDto.CostPrice.Value;
                    }
                    else
                    {
                        var batch = new ProductBatch
                        {
                            BranchId = prod.BranchId,
                            ProductId = prod.Id,
                            BatchCode = $"BATCH-INIT-{prod.SKU}",
                            ReceivedDate = DateTime.UtcNow,
                            CostPerBaseUnit = updateDto.CostPrice ?? (prod.PurchasePrice ?? 0),
                            QuantityReceived = updateDto.CurrentQuantity,
                            QuantityRemaining = updateDto.CurrentQuantity,
                            ShelfLocation = prod.DefaultShelfLocation ?? "الرف الرئيسي",
                            Notes = "رصيد افتتاحي محدد يدوياً"
                        };
                        await _context.ProductBatches.AddAsync(batch);
                        await _context.SaveChangesAsync();

                        await _context.StockMovements.AddAsync(new StockMovement
                        {
                            BranchId = prod.BranchId,
                            ProductId = prod.Id,
                            BatchId = batch.Id,
                            MovementType = StockMovementType.PurchaseIn,
                            Quantity = updateDto.CurrentQuantity,
                            QuantityBefore = 0,
                            QuantityAfter = updateDto.CurrentQuantity,
                            CostPrice = updateDto.CostPrice ?? (prod.PurchasePrice ?? 0),
                            UnitPrice = updateDto.SellingPrice ?? (prod.UnitPrice ?? 0),
                            Reference = "رصيد افتتاحي يدوي",
                            Notes = "تم قيد رصيد أول المدة عند تعديل الصنف",
                            MovementDate = DateTime.UtcNow,
                            UserName = User.Identity?.Name ?? "Admin"
                        });
                    }
                }

                await _context.SaveChangesAsync();
            }

            _repositoryWrapper.Products.InvalidateCache();
            _repositoryWrapper.Inventories.InvalidateCache();
        }
        return HandleResponse(response);
    }

    [HttpGet("low-stock")]
    public async Task<IActionResult> GetLowStockProducts()
    {
        var lowStock = await _context.Products
            .Include(p => p.Category)
            .Where(p => !p.IsDeleted && p.CurrentQuantity <= p.MinQuantity)
            .OrderBy(p => p.CurrentQuantity)
            .Select(p => new ProductDto
            {
                Id = p.Id,
                Name = p.Name,
                SKU = p.SKU,
                Barcode = p.Barcode,
                CategoryId = p.CategoryId,
                CategoryName = p.Category != null ? p.Category.Name : null,
                UnitPrice = p.UnitPrice,
                PurchasePrice = p.PurchasePrice,
                Unit = p.Unit ?? "قطعة",
                CurrentQuantity = p.CurrentQuantity,
                MinQuantity = p.MinQuantity,
                Quantity = p.CurrentQuantity,
                Amount = (int)p.CurrentQuantity
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<ProductDto>
        {
            IsDone = true,
            Objects = lowStock
        });
    }

    [HttpPost("stock-movement")]
    public Task<IActionResult> RecordStockMovement([FromBody] StockMovementCreateDto dto)
    {
        return Task.FromResult<IActionResult>(BadRequest(new SingleObjectResponseModel
        {
            IsDone = false,
            ReturnMessage = "تم إلغاء تسوية الجرد اليدوية نهائياً. يتغير رصيد المخزون حصراً عبر المستندات المعتمدة: فاتورة شراء، فاتورة بيع/أمر شغل، مرتجع عميل، مرتجع مورد، أو سند تالف."
        }));
    }

    [HttpGet("{id}/movements")]
    public async Task<IActionResult> GetProductMovements([FromRoute] int id)
    {
        var movements = await _context.StockMovements
            .Include(m => m.Product)
            .Where(m => m.ProductId == id && !m.IsDeleted)
            .OrderByDescending(m => m.MovementDate)
            .Take(100)
            .Select(m => new StockMovementDto
            {
                Id = m.Id,
                ProductId = m.ProductId,
                ProductName = m.Product != null ? m.Product.Name : "",
                ProductSKU = m.Product != null ? m.Product.SKU : "",
                MovementType = m.MovementType,
                Quantity = m.Quantity,
                QuantityBefore = m.QuantityBefore,
                QuantityAfter = m.QuantityAfter,
                UnitPrice = m.UnitPrice,
                CostPrice = m.CostPrice,
                Reference = m.Reference,
                Notes = m.Notes,
                MovementDate = m.MovementDate,
                UserId = m.UserId,
                UserName = m.UserName
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<StockMovementDto>
        {
            IsDone = true,
            Objects = movements
        });
    }

    [HttpPost("quick-update")]
    public async Task<IActionResult> QuickUpdate([FromBody] ProductQuickUpdateDto dto)
    {
        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == dto.Id && !p.IsDeleted);
        if (product == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المنتج غير موجود." });

        if (dto.SellingPrice.HasValue) product.UnitPrice = dto.SellingPrice.Value;
        if (dto.CostPrice.HasValue) product.PurchasePrice = dto.CostPrice.Value;
        if (dto.MinQuantity.HasValue) product.MinQuantity = dto.MinQuantity.Value;

        product.LastUpdate = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        _repositoryWrapper.Products.InvalidateCache();
        _repositoryWrapper.Inventories.InvalidateCache();

        return Ok(new SingleObjectResponseModel<Product>
        {
            IsDone = true,
            ReturnMessage = "تم تحديث بيانات الصنف بنجاح.",
            SingleObject = product
        });
    }

    [HttpGet("{id}/batches")]
    public async Task<IActionResult> GetProductBatches([FromRoute] int id)
    {
        var batches = await _context.ProductBatches
            .Where(b => b.ProductId == id && !b.IsDeleted && b.QuantityRemaining > 0)
            .OrderBy(b => b.ExpiryDate ?? DateTime.MaxValue)
            .ThenBy(b => b.ReceivedDate)
            .Select(b => new ProductBatchDto
            {
                Id = b.Id,
                ProductId = b.ProductId,
                BatchCode = b.BatchCode,
                ReceivedDate = b.ReceivedDate,
                ExpiryDate = b.ExpiryDate,
                CostPerBaseUnit = b.CostPerBaseUnit,
                QuantityReceived = b.QuantityReceived,
                QuantityRemaining = b.QuantityRemaining,
                ShelfLocation = b.ShelfLocation,
                Notes = b.Notes
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<ProductBatchDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب شحنات ودفعات الصنف بنجاح.",
            Objects = batches
        });
    }

    [HttpGet("{id}/packages")]
    public async Task<IActionResult> GetProductPackages([FromRoute] int id)
    {
        var packages = await _context.ProductPackages
            .Where(p => p.ProductId == id && !p.IsDeleted)
            .Select(p => new ProductPackageDto
            {
                Id = p.Id,
                ProductId = p.ProductId,
                Name = p.Name,
                Multiplier = p.Multiplier,
                Barcode = p.Barcode,
                SalePrice = p.SalePrice
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<ProductPackageDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب عبوات وتعبئات الصنف بنجاح.",
            Objects = packages
        });
    }

    [HttpPost("{id}/packages")]
    public async Task<IActionResult> AddProductPackage([FromRoute] int id, [FromBody] ProductPackageCreateDto dto)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.Name) || dto.Multiplier <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بيانات العبوة غير مكتملة." });

        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted);
        if (product == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المنتج غير موجود." });

        var package = new ProductPackage
        {
            ProductId = id,
            BranchId = product.BranchId,
            Name = dto.Name.Trim(),
            Multiplier = dto.Multiplier,
            Barcode = dto.Barcode?.Trim(),
            SalePrice = dto.SalePrice,
            InsertDate = DateTime.UtcNow
        };

        await _context.ProductPackages.AddAsync(package);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم إضافة خيار التعبئة بنجاح."
        });
    }

    [HttpDelete("packages/{packageId}")]
    public async Task<IActionResult> DeleteProductPackage([FromRoute] int packageId)
    {
        var pkg = await _context.ProductPackages.FirstOrDefaultAsync(p => p.Id == packageId && !p.IsDeleted);
        if (pkg == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العبوة غير موجودة." });

        pkg.IsDeleted = true;
        pkg.DeleteDate = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف خيار التعبئة بنجاح."
        });
    }

    [HttpGet("diagnostic-check")]
    public async Task<IActionResult> GetInventoryDiagnosticCheck()
    {
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        int branchId = (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            ? _context.CurrentBranchId.Value
            : (int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1);

        var products = await _context.Products
            .Include(p => p.Batches.Where(b => !b.IsDeleted))
            .Where(p => p.BranchId == branchId && !p.IsDeleted)
            .ToListAsync();

        var discrepancies = new List<ProductDiagnosticItemDto>();

        foreach (var p in products)
        {
            decimal sumBatches = p.Batches.Sum(b => b.QuantityRemaining);
            decimal diff = p.CurrentQuantity - sumBatches;

            if (Math.Abs(diff) > 0.0001m)
            {
                discrepancies.Add(new ProductDiagnosticItemDto
                {
                    ProductId = p.Id,
                    ProductName = p.Name,
                    SKU = p.SKU,
                    ProductCurrentQuantity = p.CurrentQuantity,
                    SumBatchesRemaining = sumBatches,
                    Difference = diff,
                    Status = diff > 0 ? "عجز في الدفعات المسجلة" : "زيادة في الدفعات المسجلة"
                });
            }
        }

        var result = new InventoryDiagnosticDto
        {
            HasMismatches = discrepancies.Any(),
            TotalCheckedProducts = products.Count,
            MismatchesCount = discrepancies.Count,
            Discrepancies = discrepancies
        };

        return Ok(new SingleObjectResponseModel<InventoryDiagnosticDto>
        {
            IsDone = true,
            ReturnMessage = discrepancies.Any() ? "تم العثور على فروقات في مطابقة رصيد الدفعات." : "جميع الأصناف مطابقة 100% بين رصيد الصنف ومجموع الدفعات (Batches).",
            SingleObject = result
        });
    }

    [HttpGet("barcode/{barcode}")]
    public async Task<IActionResult> GetByBarcode([FromRoute] string barcode)
    {
        var product = await _repositoryWrapper.Products.GetByBarcodeAsync(barcode);
        if (product == null)
        {
            return Ok(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"Product with barcode '{barcode}' not found."
            });
        }

        var inventory = await _repositoryWrapper.Inventories.GetByProductIdAsync(product.Id);
        decimal qty = inventory?.Quantity ?? product.CurrentQuantity;
        var productDto = new ProductDto
        {
            Id = product.Id,
            Name = product.Name,
            SKU = product.SKU,
            Barcode = product.Barcode,
            CategoryId = product.CategoryId,
            CategoryName = product.Category?.Name,
            SupplierId = product.SupplierId,
            SupplierName = product.Supplier?.CompanyName,
            UnitPrice = product.UnitPrice,
            InventoryType = product.InventoryType,
            PurchasePrice = product.PurchasePrice,
            AssetValue = product.AssetValue,
            Amount = (int)qty,
            Quantity = qty,
            CurrentQuantity = product.CurrentQuantity,
            Unit = product.Unit ?? "قطعة"
        };

        return Ok(new SingleObjectResponseModel<ProductDto>
        {
            IsDone = true,
            ReturnMessage = "Product retrieved successfully",
            SingleObject = productDto
        });
    }

    [HttpPost("{id}/disable-serial-tracking")]
    public async Task<IActionResult> DisableSerialTracking([FromRoute] int id)
    {
        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted);
        if (product == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الصنف غير موجود." });

        product.TrackSerialNumbers = false;
        product.LastUpdate = DateTime.UtcNow;

        // Clean up in-stock serial records that were added by mistake
        var unusedItems = await _context.ProductItems
            .Where(pi => pi.ProductId == id && !pi.IsDeleted && pi.Status == ProductItemStatus.InStock)
            .ToListAsync();

        foreach (var item in unusedItems)
        {
            item.IsDeleted = true;
            item.DeleteDate = DateTime.UtcNow;
            item.DeleteUserCode = User.Identity?.Name ?? "Admin";
        }

        await _context.SaveChangesAsync();
        _repositoryWrapper.Products.InvalidateCache();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم إلغاء تتبع السيريالات للصنف '{product.Name}' بنجاح، وتحويله لصنف كميات عادي مع الاحتفاظ برصيد المخزون ({product.CurrentQuantity} {product.Unit})."
        });
    }

    [HttpPost("disable-all-serials-tracking")]
    public async Task<IActionResult> DisableAllSerialsTracking()
    {
        var branchId = GetCurrentBranchId();
        var products = await _context.Products
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.TrackSerialNumbers)
            .ToListAsync();

        if (!products.Any())
            return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "لا توجد أصناف مفعل عليها تتبع السيريالات حالياً." });

        var productIds = products.Select(p => p.Id).ToList();
        foreach (var p in products)
        {
            p.TrackSerialNumbers = false;
            p.LastUpdate = DateTime.UtcNow;
        }

        var unusedItems = await _context.ProductItems
            .Where(pi => productIds.Contains(pi.ProductId) && !pi.IsDeleted && pi.Status == ProductItemStatus.InStock)
            .ToListAsync();

        foreach (var item in unusedItems)
        {
            item.IsDeleted = true;
            item.DeleteDate = DateTime.UtcNow;
            item.DeleteUserCode = User.Identity?.Name ?? "Admin";
        }

        await _context.SaveChangesAsync();
        _repositoryWrapper.Products.InvalidateCache();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم إلغاء تتبع السيريالات لجميع الأصناف ({products.Count} صنف) وتحويلها لأصناف كميات عادية بنجاح."
        });
    }

    private int GetCurrentBranchId()
    {
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            ? _context.CurrentBranchId.Value
            : (int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1);
    }
}
