using Contracts.DTOs.Return;
using Contracts.enums;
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
public class ReturnsController : ControllerBase
{
    private readonly RepositoryContext _context;

    public ReturnsController(RepositoryContext context)
    {
        _context = context;
    }

    private int GetUserBranchId()
    {
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] ProductReturnType? returnType = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.ProductReturns
            .Include(r => r.Supplier)
            .Include(r => r.Client)
            .Include(r => r.OriginalPurchase)
            .Include(r => r.OriginalJobCard)
            .Include(r => r.FinancialAccount)
            .Include(r => r.Items)
                .ThenInclude(i => i.Product)
            .Where(r => r.BranchId == branchId && !r.IsDeleted);

        if (returnType.HasValue)
        {
            query = query.Where(r => r.ReturnType == returnType.Value);
        }

        var returns = await query
            .OrderByDescending(r => r.ReturnDate)
            .Select(r => new ProductReturnDto
            {
                Id = r.Id,
                ReturnNumber = r.ReturnNumber,
                ReturnType = r.ReturnType,
                ReturnDate = r.ReturnDate,
                SupplierId = r.SupplierId,
                SupplierName = r.Supplier != null ? r.Supplier.CompanyName : null,
                ClientId = r.ClientId,
                ClientName = r.Client != null ? r.Client.Name : null,
                OriginalPurchaseId = r.OriginalPurchaseId,
                OriginalPurchaseInvoiceNumber = r.OriginalPurchase != null ? r.OriginalPurchase.InvoiceNumber : null,
                OriginalJobCardId = r.OriginalJobCardId,
                OriginalJobCardNumber = r.OriginalJobCard != null ? r.OriginalJobCard.JobNumber : null,
                TotalAmount = r.TotalAmount,
                TotalCostValue = r.TotalCostValue,
                RefundMethod = r.RefundMethod,
                FinancialAccountId = r.FinancialAccountId,
                FinancialAccountName = r.FinancialAccount != null ? r.FinancialAccount.Name : null,
                Reason = r.Reason,
                Notes = r.Notes,
                CreatedByUserName = r.CreatedByUserName,
                ItemsCount = r.Items.Count,
                Items = r.Items.Select(i => new ProductReturnItemDto
                {
                    Id = i.Id,
                    ProductReturnId = i.ProductReturnId,
                    ProductId = i.ProductId,
                    ProductName = i.Product != null ? i.Product.Name : "—",
                    ProductSku = i.Product != null ? i.Product.SKU : "—",
                    Unit = i.Product != null ? i.Product.Unit : "قطعة",
                    Quantity = i.Quantity,
                    UnitPrice = i.UnitPrice,
                    CostPrice = i.CostPrice,
                    TotalPrice = i.TotalPrice,
                    Notes = i.Notes
                }).ToList()
            })
            .ToListAsync();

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
            .Include(x => x.Supplier)
            .Include(x => x.Client)
            .Include(x => x.OriginalPurchase)
            .Include(x => x.OriginalJobCard)
            .Include(x => x.FinancialAccount)
            .Include(x => x.Items)
                .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branchId && !x.IsDeleted);

        if (r == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سند المرتجع غير موجود." });

        var dto = new ProductReturnDto
        {
            Id = r.Id,
            ReturnNumber = r.ReturnNumber,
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
            TotalAmount = r.TotalAmount,
            TotalCostValue = r.TotalCostValue,
            RefundMethod = r.RefundMethod,
            FinancialAccountId = r.FinancialAccountId,
            FinancialAccountName = r.FinancialAccount?.Name,
            Reason = r.Reason,
            Notes = r.Notes,
            CreatedByUserName = r.CreatedByUserName,
            ItemsCount = r.Items.Count,
            Items = r.Items.Select(i => new ProductReturnItemDto
            {
                Id = i.Id,
                ProductReturnId = i.ProductReturnId,
                ProductId = i.ProductId,
                ProductName = i.Product?.Name ?? "—",
                ProductSku = i.Product?.SKU ?? "—",
                Unit = i.Product?.Unit ?? "قطعة",
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice,
                CostPrice = i.CostPrice,
                TotalPrice = i.TotalPrice,
                Notes = i.Notes
            }).ToList()
        };

        return Ok(new SingleObjectResponseModel<ProductReturnDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Return retrieved successfully",
            SingleObject = dto
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ProductReturnCreateDto dto)
    {
        if (dto.Items == null || !dto.Items.Any())
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى اختيار صنف واحد على الأقل للمرتجع." });

        var branchId = GetUserBranchId();
        var currentUserName = User.Identity?.Name ?? "Admin";

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var productIds = dto.Items.Select(i => i.ProductId).Distinct().ToList();
            var products = await _context.Products.Where(p => productIds.Contains(p.Id) && p.BranchId == branchId).ToListAsync();

            decimal totalAmount = 0;
            decimal totalCostValue = 0;

            var returnNumber = $"RET-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";

            if (dto.ReturnType == ProductReturnType.SupplierReturn)
            {
                // A) Return to Supplier
                if (!dto.SupplierId.HasValue || dto.SupplierId.Value <= 0)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى تحديد المورد لإجراء مرتجع الشراء." });

                var supplier = await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == dto.SupplierId.Value && s.BranchId == branchId && !s.IsDeleted);
                if (supplier == null)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المورد المحدد غير موجود." });

                // Validate original purchase items if specified
                if (dto.OriginalPurchaseId.HasValue && dto.OriginalPurchaseId.Value > 0)
                {
                    var originalPurchase = await _context.Purchases
                        .Include(p => p.Items)
                        .FirstOrDefaultAsync(p => p.Id == dto.OriginalPurchaseId.Value && p.BranchId == branchId);

                    if (originalPurchase != null)
                    {
                        foreach (var item in dto.Items)
                        {
                            var purchasedItem = originalPurchase.Items.FirstOrDefault(pi => pi.ProductId == item.ProductId);
                            if (purchasedItem == null)
                                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"الصنف #{item.ProductId} لم يتم شراؤه في الفاتورة المحددة." });

                            if (item.Quantity > purchasedItem.Quantity)
                                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"الكمية المرتجعة للصنف ({item.Quantity}) تتجاوز الكمية المشتراة بالفاتورة ({purchasedItem.Quantity})." });
                        }
                    }
                }

                // Validate stock availability
                foreach (var item in dto.Items)
                {
                    var product = products.FirstOrDefault(p => p.Id == item.ProductId);
                    if (product == null)
                        throw new Exception($"الصنف #{item.ProductId} غير موجود.");

                    if (product.CurrentQuantity < item.Quantity)
                        return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"لا يمكن إرجاع ({item.Quantity}) من صنف '{product.Name}' لأن الرصيد المتوفر في المخزن هو ({product.CurrentQuantity}) فقط." });

                    var lineTotal = item.Quantity * item.UnitPrice;
                    totalAmount += lineTotal;
                    totalCostValue += item.Quantity * product.CostPrice;
                }

                var productReturn = new ProductReturn
                {
                    BranchId = branchId,
                    ReturnType = ProductReturnType.SupplierReturn,
                    ReturnNumber = returnNumber,
                    ReturnDate = dto.ReturnDate.Kind == DateTimeKind.Utc ? dto.ReturnDate : DateTime.SpecifyKind(dto.ReturnDate, DateTimeKind.Utc),
                    SupplierId = supplier.Id,
                    OriginalPurchaseId = dto.OriginalPurchaseId,
                    TotalAmount = totalAmount,
                    TotalCostValue = totalCostValue,
                    RefundMethod = dto.RefundMethod,
                    FinancialAccountId = dto.RefundMethod == RefundMethod.CashRefund ? dto.FinancialAccountId : null,
                    Reason = dto.Reason,
                    Notes = dto.Notes,
                    CreatedByUserName = currentUserName,
                    InsertDate = DateTime.UtcNow
                };

                await _context.ProductReturns.AddAsync(productReturn);
                await _context.SaveChangesAsync();

                // Process line items: decrease stock
                foreach (var item in dto.Items)
                {
                    var product = products.First(p => p.Id == item.ProductId);
                    var returnItem = new ProductReturnItem
                    {
                        BranchId = branchId,
                        ProductReturnId = productReturn.Id,
                        ProductId = product.Id,
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice,
                        CostPrice = product.CostPrice,
                        TotalPrice = item.Quantity * item.UnitPrice,
                        Notes = item.Notes,
                        InsertDate = DateTime.UtcNow
                    };
                    await _context.ProductReturnItems.AddAsync(returnItem);

                    var qtyBefore = product.CurrentQuantity;
                    product.CurrentQuantity -= item.Quantity;

                    // Log Stock Movement (Out / SupplierReturn)
                    var movement = new StockMovement
                    {
                        BranchId = branchId,
                        ProductId = product.Id,
                        MovementType = StockMovementType.SupplierReturn,
                        Quantity = item.Quantity,
                        QuantityBefore = qtyBefore,
                        QuantityAfter = product.CurrentQuantity,
                        CostPrice = product.CostPrice,
                        UnitPrice = item.UnitPrice,
                        Reference = $"مرتجع لمورد #{productReturn.ReturnNumber}",
                        Notes = $"إرجاع بضاعة للمورد: {supplier.CompanyName}",
                        MovementDate = DateTime.UtcNow,
                        UserName = currentUserName,
                        InsertDate = DateTime.UtcNow
                    };
                    await _context.StockMovements.AddAsync(movement);
                }

                // Balance effect
                if (dto.RefundMethod == RefundMethod.AccountBalance)
                {
                    // Decrease supplier balance (if we owed them 1000 and returned 200, we now owe 800)
                    supplier.CurrentBalance -= totalAmount;
                }
                else if (dto.RefundMethod == RefundMethod.CashRefund)
                {
                    // Supplier refunded us cash -> deposit into treasury/bank
                    FinancialAccount? account = null;
                    if (dto.FinancialAccountId.HasValue && dto.FinancialAccountId.Value > 0)
                    {
                        account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.FinancialAccountId.Value && a.BranchId == branchId);
                    }
                    if (account == null)
                    {
                        account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive);
                    }

                    if (account != null)
                    {
                        var balanceBefore = account.CurrentBalance;
                        account.CurrentBalance += totalAmount;

                        var finTx = new FinancialTransaction
                        {
                            BranchId = branchId,
                            AccountId = account.Id,
                            TransactionType = FinancialTransactionType.Income,
                            Amount = totalAmount,
                            BalanceBefore = balanceBefore,
                            BalanceAfter = account.CurrentBalance,
                            TransactionDate = DateTime.UtcNow,
                            Reference = $"استرداد نقدي لمرتجع مورد #{productReturn.ReturnNumber}",
                            ProductReturnId = productReturn.Id,
                            Notes = $"مرتجع بضاعة للمورد: {supplier.CompanyName}",
                            UserName = currentUserName,
                            InsertDate = DateTime.UtcNow
                        };
                        await _context.FinancialTransactions.AddAsync(finTx);
                    }
                }
            }
            else
            {
                // B) Return from Client
                if (!dto.ClientId.HasValue || dto.ClientId.Value <= 0)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى تحديد العميل لإجراء مرتجع المبيعات." });

                var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == dto.ClientId.Value && c.BranchId == branchId && !c.IsDeleted);
                if (client == null)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل المحدد غير موجود." });

                // Validate original sale items if specified
                if (dto.OriginalJobCardId.HasValue && dto.OriginalJobCardId.Value > 0)
                {
                    var originalJob = await _context.JobCards
                        .Include(j => j.Products)
                        .FirstOrDefaultAsync(j => j.Id == dto.OriginalJobCardId.Value && j.BranchId == branchId);

                    if (originalJob != null)
                    {
                        foreach (var item in dto.Items)
                        {
                            var soldProduct = originalJob.Products.FirstOrDefault(jp => jp.ProductId == item.ProductId);
                            if (soldProduct == null)
                                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"الصنف #{item.ProductId} لم يتم بيعه في أمر الشغل المحدد." });

                            if (item.Quantity > (decimal)soldProduct.Quantity)
                                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"الكمية المرتجعة ({item.Quantity}) تتجاوز الكمية المباعة في أمر الشغل ({soldProduct.Quantity})." });
                        }
                    }
                }

                foreach (var item in dto.Items)
                {
                    var product = products.FirstOrDefault(p => p.Id == item.ProductId);
                    if (product == null)
                        throw new Exception($"الصنف #{item.ProductId} غير موجود.");

                    var lineTotal = item.Quantity * item.UnitPrice;
                    totalAmount += lineTotal;
                    totalCostValue += item.Quantity * product.CostPrice;
                }

                var productReturn = new ProductReturn
                {
                    BranchId = branchId,
                    ReturnType = ProductReturnType.ClientReturn,
                    ReturnNumber = returnNumber,
                    ReturnDate = dto.ReturnDate.Kind == DateTimeKind.Utc ? dto.ReturnDate : DateTime.SpecifyKind(dto.ReturnDate, DateTimeKind.Utc),
                    ClientId = client.Id,
                    OriginalJobCardId = dto.OriginalJobCardId,
                    TotalAmount = totalAmount,
                    TotalCostValue = totalCostValue,
                    RefundMethod = dto.RefundMethod,
                    FinancialAccountId = dto.RefundMethod == RefundMethod.CashRefund ? dto.FinancialAccountId : null,
                    Reason = dto.Reason,
                    Notes = dto.Notes,
                    CreatedByUserName = currentUserName,
                    InsertDate = DateTime.UtcNow
                };

                await _context.ProductReturns.AddAsync(productReturn);
                await _context.SaveChangesAsync();

                // Process line items: increase stock
                foreach (var item in dto.Items)
                {
                    var product = products.First(p => p.Id == item.ProductId);
                    var returnItem = new ProductReturnItem
                    {
                        BranchId = branchId,
                        ProductReturnId = productReturn.Id,
                        ProductId = product.Id,
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice,
                        CostPrice = product.CostPrice,
                        TotalPrice = item.Quantity * item.UnitPrice,
                        Notes = item.Notes,
                        InsertDate = DateTime.UtcNow
                    };
                    await _context.ProductReturnItems.AddAsync(returnItem);

                    var qtyBefore = product.CurrentQuantity;
                    product.CurrentQuantity += item.Quantity;

                    // Log Stock Movement (In / ClientReturn)
                    var movement = new StockMovement
                    {
                        BranchId = branchId,
                        ProductId = product.Id,
                        MovementType = StockMovementType.ClientReturn,
                        Quantity = item.Quantity,
                        QuantityBefore = qtyBefore,
                        QuantityAfter = product.CurrentQuantity,
                        CostPrice = product.CostPrice,
                        UnitPrice = item.UnitPrice,
                        Reference = $"مرتجع من عميل #{productReturn.ReturnNumber}",
                        Notes = $"إرجاع بضاعة من العميل: {client.Name}",
                        MovementDate = DateTime.UtcNow,
                        UserName = currentUserName,
                        InsertDate = DateTime.UtcNow
                    };
                    await _context.StockMovements.AddAsync(movement);
                }

                // Balance effect
                if (dto.RefundMethod == RefundMethod.AccountBalance)
                {
                    // Decrease client balance (if they owed 500 and returned 100, they now owe 400)
                    client.CurrentBalance -= totalAmount;
                }
                else if (dto.RefundMethod == RefundMethod.CashRefund)
                {
                    // Refunded client with cash from treasury/bank
                    FinancialAccount? account = null;
                    if (dto.FinancialAccountId.HasValue && dto.FinancialAccountId.Value > 0)
                    {
                        account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.FinancialAccountId.Value && a.BranchId == branchId);
                    }
                    if (account == null)
                    {
                        account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive);
                    }

                    if (account != null)
                    {
                        var balanceBefore = account.CurrentBalance;
                        account.CurrentBalance -= totalAmount;

                        var finTx = new FinancialTransaction
                        {
                            BranchId = branchId,
                            AccountId = account.Id,
                            TransactionType = FinancialTransactionType.Expense,
                            Amount = totalAmount,
                            BalanceBefore = balanceBefore,
                            BalanceAfter = account.CurrentBalance,
                            TransactionDate = DateTime.UtcNow,
                            Reference = $"صرف نقدي لمرتجع مبيعات عميل #{productReturn.ReturnNumber}",
                            ProductReturnId = productReturn.Id,
                            Notes = $"مرتجع بضاعة للعميل: {client.Name}",
                            UserName = currentUserName,
                            InsertDate = DateTime.UtcNow
                        };
                        await _context.FinancialTransactions.AddAsync(finTx);
                    }
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new SingleObjectResponseModel<object>
            {
                ErrorCode = ErrorCatalog.noError,
                IsDone = true,
                ReturnMessage = "تم تسجيل المرتجع وتحديث المخزون والحسابات بنجاح.",
                SingleObject = new { ReturnNumber = returnNumber, TotalAmount = totalAmount }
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
}
