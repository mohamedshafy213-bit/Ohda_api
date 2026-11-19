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
            foreach (var dto in dtos)
            {
                if (productMap.TryGetValue(dto.Id, out var prod))
                {
                    dto.Unit = prod.Unit ?? "قطعة";
                    dto.CurrentQuantity = prod.CurrentQuantity;
                    dto.MinQuantity = prod.MinQuantity;
                }
                int qty = quantities.TryGetValue(dto.Id, out int q) ? q : 0;
                dto.Amount = qty;
                dto.Quantity = qty;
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

        // Auto-generate SKU if omitted
        if (string.IsNullOrWhiteSpace(createDto.SKU))
        {
            createDto.SKU = $"PRD-{DateTime.UtcNow:yyMMdd}-{Random.Shared.Next(1000, 9999)}";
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
                    int initialAmount = createDto.Amount > 0 ? createDto.Amount : createDto.Quantity;
                    if (initialAmount <= 0) initialAmount = 1;

                    // Create corresponding Inventory record with initial amount
                    await _repositoryWrapper.Inventories.Create(new Contracts.DTOs.Inventory.InventoryCreateDto
                    {
                        ProductId = createdProduct.Id,
                        Quantity = initialAmount,
                        MinStock = 5,
                        MaxStock = 500
                    });

                    // Generate or assign individual ProductItems
                    var customSerials = createDto.SerialNumbers?
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Select(s => s.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList() ?? new List<string>();
                    
                    int assignedCount = 0;

                    foreach (var customSerial in customSerials)
                    {
                        assignedCount++;
                        string qrCode = $"QR-{customSerial}";
                        await _repositoryWrapper.ProductItems.Create(new Contracts.DTOs.ProductItem.ProductItemCreateDto
                        {
                            ProductId = createdProduct.Id,
                            SerialNumber = customSerial,
                            QRCode = qrCode,
                            Status = ProductItemStatus.InStock
                        });
                    }

                    for (int u = assignedCount + 1; u <= initialAmount; u++)
                    {
                        string guidSuffix = Guid.NewGuid().ToString().Substring(0, 8).ToUpper();
                        string serialNumber = $"SN-{createdProduct.SKU}-{u}-{guidSuffix}";
                        string qrCode = $"QR-{serialNumber}";

                        await _repositoryWrapper.ProductItems.Create(new Contracts.DTOs.ProductItem.ProductItemCreateDto
                        {
                            ProductId = createdProduct.Id,
                            SerialNumber = serialNumber,
                            QRCode = qrCode,
                            Status = ProductItemStatus.InStock
                        });
                    }

                    await _repositoryWrapper.SaveAsync();

                    var prodEntity = await _context.Products.FirstOrDefaultAsync(p => p.Id == createdProduct.Id);
                    if (prodEntity != null)
                    {
                        prodEntity.Unit = string.IsNullOrWhiteSpace(createDto.Unit) ? "قطعة" : createDto.Unit;
                        prodEntity.CurrentQuantity = initialAmount;
                        prodEntity.MinQuantity = createDto.MinQuantity > 0 ? createDto.MinQuantity : 5;
                        if (createDto.CostPrice.HasValue) prodEntity.PurchasePrice = createDto.CostPrice.Value;
                        if (createDto.SellingPrice.HasValue) prodEntity.UnitPrice = createDto.SellingPrice.Value;

                        // Record initial stock movement
                        await _context.StockMovements.AddAsync(new StockMovement
                        {
                            ProductId = prodEntity.Id,
                            BranchId = prodEntity.BranchId,
                            MovementType = StockMovementType.PurchaseIn,
                            Quantity = initialAmount,
                            QuantityBefore = 0,
                            QuantityAfter = initialAmount,
                            CostPrice = prodEntity.PurchasePrice,
                            UnitPrice = prodEntity.UnitPrice,
                            Reference = "رصيد أولي عند إضافة الصنف",
                            MovementDate = DateTime.UtcNow,
                            UserName = User.Identity?.Name ?? "Admin"
                        });
                        await _context.SaveChangesAsync();
                        createdProduct.Unit = prodEntity.Unit;
                        createdProduct.CurrentQuantity = prodEntity.CurrentQuantity;
                        createdProduct.MinQuantity = prodEntity.MinQuantity;
                    }

                    createdProduct.Amount = initialAmount;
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
            var inventory = await _repositoryWrapper.Inventories.GetByProductIdAsync(productId);
            int updatedAmount = updateDto.Amount > 0 ? updateDto.Amount : updateDto.Quantity;
            if (inventory != null)
            {
                int difference = updatedAmount - inventory.Quantity;
                if (difference != 0)
                {
                    await _repositoryWrapper.Inventories.Update(inventory.Id.ToString(), new Contracts.DTOs.Inventory.InventoryUpdateDto
                    {
                        Id = inventory.Id,
                        ProductId = inventory.ProductId,
                        Quantity = updatedAmount,
                        MinStock = inventory.MinStock,
                        MaxStock = inventory.MaxStock
                    });

                    if (difference > 0)
                    {
                        for (int u = 1; u <= difference; u++)
                        {
                            string guidSuffix = Guid.NewGuid().ToString().Substring(0, 8).ToUpper();
                            string serialNumber = $"SN-{updateDto.SKU}-{inventory.Quantity + u}-{guidSuffix}";
                            string qrCode = $"QR-{serialNumber}";

                            await _repositoryWrapper.ProductItems.Create(new Contracts.DTOs.ProductItem.ProductItemCreateDto
                            {
                                ProductId = productId,
                                SerialNumber = serialNumber,
                                QRCode = qrCode,
                                Status = ProductItemStatus.InStock
                            });
                        }
                    }

                    await _repositoryWrapper.SaveAsync();
                }
            }

            var prod = await _context.Products.FirstOrDefaultAsync(p => p.Id == productId);
            if (prod != null)
            {
                if (!string.IsNullOrWhiteSpace(updateDto.Unit)) prod.Unit = updateDto.Unit;
                if (updateDto.CostPrice.HasValue) prod.PurchasePrice = updateDto.CostPrice.Value;
                if (updateDto.SellingPrice.HasValue) prod.UnitPrice = updateDto.SellingPrice.Value;
                if (updateDto.MinQuantity > 0) prod.MinQuantity = updateDto.MinQuantity;
                prod.CurrentQuantity = updatedAmount;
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
                Quantity = (int)p.CurrentQuantity,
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
    public async Task<IActionResult> RecordStockMovement([FromBody] StockMovementCreateDto dto)
    {
        if (dto.ProductId <= 0 || dto.Quantity == 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "بيانات حركة المخزون غير صالحة." });

        var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == dto.ProductId && !p.IsDeleted);
        if (product == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المنتج غير موجود." });

        var inventory = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == dto.ProductId && !i.IsDeleted);

        decimal qtyBefore = product.CurrentQuantity;
        decimal changeQty = dto.Quantity;
        if (dto.MovementType == StockMovementType.JobUsed && changeQty > 0)
        {
            changeQty = -changeQty;
        }
        decimal qtyAfter = qtyBefore + changeQty;

        if (qtyAfter < 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"الرصيد المتاح ({qtyBefore}) لا يكفي لصرف الكمية المطلوبة ({Math.Abs(changeQty)})."
            });
        }

        product.CurrentQuantity = qtyAfter;
        if (inventory != null)
        {
            inventory.Quantity = (int)qtyAfter;
            inventory.LastUpdate = DateTime.UtcNow;
        }

        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        var movement = new StockMovement
        {
            ProductId = dto.ProductId,
            BranchId = product.BranchId,
            MovementType = dto.MovementType,
            Quantity = changeQty,
            QuantityBefore = qtyBefore,
            QuantityAfter = qtyAfter,
            CostPrice = dto.CostPrice ?? product.PurchasePrice,
            UnitPrice = dto.SellingPrice ?? product.UnitPrice,
            Reference = dto.Reference,
            Notes = dto.Notes,
            MovementDate = DateTime.UtcNow,
            UserId = userId,
            UserName = userName
        };

        await _context.StockMovements.AddAsync(movement);
        await _context.SaveChangesAsync();

        _repositoryWrapper.Products.InvalidateCache();
        _repositoryWrapper.Inventories.InvalidateCache();

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم تسجيل حركة المخزون وتحديث الرصيد بنجاح.",
            SingleObject = new
            {
                movement.Id,
                movement.ProductId,
                movement.Quantity,
                movement.QuantityBefore,
                movement.QuantityAfter,
                movement.MovementType,
                CurrentQuantity = product.CurrentQuantity
            }
        });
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

        if (dto.CurrentQuantity.HasValue && dto.CurrentQuantity.Value != product.CurrentQuantity)
        {
            decimal diff = dto.CurrentQuantity.Value - product.CurrentQuantity;
            decimal before = product.CurrentQuantity;
            product.CurrentQuantity = dto.CurrentQuantity.Value;

            var inventory = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == product.Id && !i.IsDeleted);
            if (inventory != null)
            {
                inventory.Quantity = (int)product.CurrentQuantity;
                inventory.LastUpdate = DateTime.UtcNow;
            }

            await _context.StockMovements.AddAsync(new StockMovement
            {
                ProductId = product.Id,
                BranchId = product.BranchId,
                MovementType = StockMovementType.ManualAdjustment,
                Quantity = diff,
                QuantityBefore = before,
                QuantityAfter = product.CurrentQuantity,
                CostPrice = product.PurchasePrice,
                UnitPrice = product.UnitPrice,
                Reference = "تعديل سريع للرصيد",
                MovementDate = DateTime.UtcNow,
                UserName = User.Identity?.Name ?? "Admin"
            });
        }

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
        int qty = inventory?.Quantity ?? 0;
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
            Amount = qty,
            Quantity = qty
        };

        return Ok(new SingleObjectResponseModel<ProductDto>
        {
            IsDone = true,
            ReturnMessage = "Product retrieved successfully",
            SingleObject = productDto
        });
    }
}
