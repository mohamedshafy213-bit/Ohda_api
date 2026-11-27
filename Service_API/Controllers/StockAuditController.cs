using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Contracts.DTOs.Inventory;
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
public class StockAuditController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly Contracts.interfaces.Repository.IRepositoryWrapper _repositoryWrapper;

    public StockAuditController(RepositoryContext context, Contracts.interfaces.Repository.IRepositoryWrapper repositoryWrapper)
    {
        _context = context;
        _repositoryWrapper = repositoryWrapper;
    }

    private int GetCurrentBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            ? _context.CurrentBranchId.Value
            : (int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1);
    }

    [HttpGet("sheet")]
    public async Task<IActionResult> GetStockAuditSheet([FromQuery] int? categoryId = null)
    {
        var branchId = GetCurrentBranchId();

        var query = _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Where(p => p.BranchId == branchId && !p.IsDeleted);

        if (categoryId.HasValue && categoryId.Value > 0)
            query = query.Where(p => p.CategoryId == categoryId.Value);

        var products = await query
            .OrderBy(p => p.Category != null ? p.Category.Name : "")
            .ThenBy(p => p.Name)
            .Select(p => new StockAuditProductItemDto
            {
                ProductId = p.Id,
                Name = p.Name,
                SKU = p.SKU,
                Barcode = p.Barcode,
                CategoryName = p.Category != null ? p.Category.Name : "عام",
                Unit = p.Unit ?? "قطعة",
                DefaultShelfLocation = p.DefaultShelfLocation ?? "—",
                CostPrice = p.PurchasePrice ?? 0m,
                SellingPrice = p.UnitPrice ?? 0m,
                SystemQuantity = p.CurrentQuantity,
                TrackSerialNumbers = p.TrackSerialNumbers
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<StockAuditProductItemDto>
        {
            IsDone = true,
            ReturnMessage = "تم تجهيز كشف جرد المخزون بنجاح",
            Objects = products
        });
    }

    [HttpPost("reconcile")]
    public async Task<IActionResult> ReconcileStockAudit([FromBody] StockAuditReconciliationDto dto)
    {
        if (dto.Items == null || !dto.Items.Any())
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا توجد أصناف في طلب التسوية." });

        var branchId = GetCurrentBranchId();
        var currentUserName = User.Identity?.Name ?? "Admin";
        var now = DateTime.UtcNow;

        var productIds = dto.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await _context.Products
            .Include(p => p.Batches.Where(b => !b.IsDeleted))
            .Where(p => p.BranchId == branchId && !p.IsDeleted && productIds.Contains(p.Id))
            .ToListAsync();

        var inventories = await _context.Inventories
            .Where(i => i.BranchId == branchId && !i.IsDeleted && productIds.Contains(i.ProductId))
            .ToListAsync();

        var result = new StockAuditReconciliationResultDto
        {
            TotalProductsChecked = dto.Items.Count
        };

        var shortages = new List<(Product product, decimal diffQty, decimal costVal, decimal sellingVal, string? notes)>();
        var surpluses = new List<(Product product, decimal diffQty, decimal costVal)>();

        foreach (var item in dto.Items)
        {
            var product = products.FirstOrDefault(p => p.Id == item.ProductId);
            if (product == null) continue;

            decimal systemQty = product.CurrentQuantity;
            decimal actualQty = Math.Max(0, item.ActualQuantity);
            decimal diff = actualQty - systemQty;

            if (diff == 0)
            {
                result.MatchingCount++;
                continue;
            }

            if (diff < 0)
            {
                decimal shortageQty = Math.Abs(diff);
                decimal cost = shortageQty * product.CostPrice;
                decimal selling = shortageQty * (product.UnitPrice ?? product.CostPrice);

                result.ShortageCount++;
                result.TotalShortageCost += cost;
                result.TotalShortageSellingValue += selling;

                shortages.Add((product, shortageQty, cost, selling, item.Notes));
            }
            else
            {
                decimal surplusQty = diff;
                decimal cost = surplusQty * product.CostPrice;

                result.SurplusCount++;
                result.TotalSurplusCost += cost;

                surpluses.Add((product, surplusQty, cost));
            }
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            // 1. Process Shortages (العجز)
            if (shortages.Any())
            {
                if (dto.ShortageSettlement == ShortageSettlementType.DeductFromEmployee)
                {
                    // Option A: Deduct shortage from responsible employee's salary
                    var empId = dto.ResponsibleEmployeeId ?? 0;
                    var emp = await _context.Employees.FirstOrDefaultAsync(e => e.Id == empId && !e.IsDeleted);
                    if (emp == null)
                        return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى تحديد الموظف أو أمين المخزن المسؤول لتحميل العجز على راتبه." });

                    int deductionMonth = dto.DeductionMonth ?? now.Month;
                    int deductionYear = dto.DeductionYear ?? now.Year;
                    decimal deductionTotal = dto.UseSellingPriceForDeduction ? result.TotalShortageSellingValue : result.TotalShortageCost;

                    var payroll = await _context.Payrolls
                        .FirstOrDefaultAsync(p => p.EmployeeId == emp.Id && p.Month == deductionMonth && p.Year == deductionYear && !p.IsDeleted);

                    string deductionDetail = $"خصم عجز جرد مخزون بتاريخ {now:yyyy/MM/dd} ({shortages.Count} صنف) بقيمة {deductionTotal:N2} ج.م";

                    if (payroll == null)
                    {
                        payroll = new Payroll
                        {
                            BranchId = branchId,
                            EmployeeId = emp.Id,
                            Month = deductionMonth,
                            Year = deductionYear,
                            SalaryType = emp.SalaryType,
                            BaseSalary = emp.BaseSalary,
                            DeductionsAmount = deductionTotal,
                            NetSalary = Math.Max(0, emp.BaseSalary - deductionTotal),
                            IsPaid = false,
                            Notes = deductionDetail,
                            InsertDate = now,
                            InsertUserCode = currentUserName
                        };
                        await _context.Payrolls.AddAsync(payroll);
                    }
                    else
                    {
                        payroll.DeductionsAmount += deductionTotal;
                        payroll.NetSalary = Math.Max(0, payroll.BaseSalary + payroll.BonusAmount + payroll.CommissionAmount - payroll.DeductionsAmount - payroll.AdvancesAmount);
                        payroll.Notes = (payroll.Notes != null ? payroll.Notes + " | " : "") + deductionDetail;
                        payroll.LastUpdate = now;
                        payroll.UpdateUserCode = currentUserName;
                    }

                    result.SettlementSummary = $"تم تحميل العجز الإجمالي ({deductionTotal:N2} ج.م) كخصم رسمي على مسير راتب {emp.Name} لشهر {deductionMonth}/{deductionYear}.";
                    result.GeneratedDocuments.Add($"سند خصم من راتب الموظف: {emp.Name} ({deductionTotal:N2} ج.م)");
                }
                else if (dto.ShortageSettlement == ShortageSettlementType.WriteOffDamage)
                {
                    // Option B: Write off as approved damage/lost document (لا يتحمله أحد / هالك معتمد)
                    int docSeq = 1;
                    foreach (var sh in shortages)
                    {
                        var earliestBatch = sh.product.Batches
                            .Where(b => b.QuantityRemaining > 0)
                            .OrderBy(b => b.ReceivedDate)
                            .FirstOrDefault();

                        var dmg = new DamageDocument
                        {
                            BranchId = branchId,
                            DocumentNumber = $"DMG-AUDIT-{now:yyyyMMdd}-{docSeq++:D3}",
                            DamageDate = now,
                            ProductId = sh.product.Id,
                            BatchId = earliestBatch?.Id ?? 0,
                            Quantity = sh.diffQty,
                            UnitCost = sh.product.CostPrice,
                            TotalCostValue = sh.costVal,
                            Reason = DamageReason.LostOrMissing,
                            Notes = $"عجز جرد مخزون معتمد - صنف: {sh.product.Name} (تسوية هالك تشغيلي لا يتحمله أحد). {sh.notes ?? ""}".Trim(),
                            Status = DamageDocumentStatus.Posted,
                            IsApproved = true,
                            ApprovedByUserName = currentUserName,
                            ApprovedAt = now,
                            CreatedByUserName = currentUserName,
                            InsertDate = now,
                            InsertUserCode = currentUserName
                        };
                        await _context.DamageDocuments.AddAsync(dmg);
                    }

                    result.SettlementSummary = $"تم تسجيل العجز الإجمالي ({result.TotalShortageCost:N2} ج.م) كخسارة هالك ومفقودات معتمدة للمركز دون تحميل أي موظف.";
                    result.GeneratedDocuments.Add($"محاضر شطب وهالك معتمدة لعدد {shortages.Count} صنف بقيمة تكلفة {result.TotalShortageCost:N2} ج.م");
                }
                else if (dto.ShortageSettlement == ShortageSettlementType.ConvertToSalesInvoice)
                {
                    // Option C: Convert shortage into Sales / POS Invoice
                    var invoiceNumber = $"POS-AUDIT-{now:yyyyMMdd}-{now.Ticks % 10000:D4}";
                    decimal netAmount = result.TotalShortageSellingValue;

                    var invoice = new PosInvoice
                    {
                        BranchId = branchId,
                        InvoiceNumber = invoiceNumber,
                        InvoiceDate = now,
                        TotalAmount = netAmount,
                        NetAmount = netAmount,
                        PaidAmount = dto.SalesInvoicePaymentMethod == 1 ? netAmount : 0,
                        PaymentMethod = (PaymentMethod)dto.SalesInvoicePaymentMethod,
                        TotalCostOfGoodsSold = result.TotalShortageCost,
                        Notes = $"فاتورة بيع لتسوية عجز جرد المخزون بتاريخ {now:yyyy/MM/dd}",
                        CreatedByUserName = currentUserName,
                        InsertDate = now,
                        InsertUserCode = currentUserName
                    };

                    foreach (var sh in shortages)
                    {
                        invoice.Items.Add(new PosInvoiceItem
                        {
                            BranchId = branchId,
                            ProductId = sh.product.Id,
                            UnitName = sh.product.Unit ?? "قطعة",
                            PackageMultiplier = 1,
                            Quantity = sh.diffQty,
                            BaseQuantity = sh.diffQty,
                            UnitPrice = sh.product.UnitPrice ?? sh.product.CostPrice,
                            CostPrice = sh.product.CostPrice,
                            Discount = 0,
                            TotalPrice = sh.sellingVal,
                            InsertDate = now,
                            InsertUserCode = currentUserName
                        });
                    }

                    await _context.PosInvoices.AddAsync(invoice);

                    result.SettlementSummary = $"تم إصدار فاتورة مبيعات رقم {invoiceNumber} بقيمة {netAmount:N2} ج.م لتسوية العجز المفقود.";
                    result.GeneratedDocuments.Add($"فاتورة مبيعات رقم #{invoiceNumber} بقيمة {netAmount:N2} ج.م");
                }

                // Adjust batches for shortages (deduct QuantityRemaining FIFO)
                foreach (var sh in shortages)
                {
                    decimal remainingToDeduct = sh.diffQty;
                    foreach (var batch in sh.product.Batches.Where(b => b.QuantityRemaining > 0).OrderBy(b => b.ReceivedDate))
                    {
                        if (batch.QuantityRemaining >= remainingToDeduct)
                        {
                            batch.QuantityRemaining -= remainingToDeduct;
                            remainingToDeduct = 0;
                            break;
                        }
                        else
                        {
                            remainingToDeduct -= batch.QuantityRemaining;
                            batch.QuantityRemaining = 0;
                        }
                    }

                    // Update product & inventory quantities
                    var targetItem = dto.Items.First(i => i.ProductId == sh.product.Id);
                    sh.product.CurrentQuantity = Math.Max(0, targetItem.ActualQuantity);
                    sh.product.LastUpdate = now;

                    var inv = inventories.FirstOrDefault(i => i.ProductId == sh.product.Id);
                    if (inv != null)
                    {
                        inv.Quantity = (int)sh.product.CurrentQuantity;
                        inv.LastUpdate = now;
                    }
                }
            }

            // 2. Process Surpluses (الزيادة)
            if (surpluses.Any())
            {
                foreach (var sur in surpluses)
                {
                    var surplusBatch = new ProductBatch
                    {
                        BranchId = branchId,
                        ProductId = sur.product.Id,
                        BatchCode = $"SURPLUS-{now:yyyyMMdd}-{sur.product.Id}",
                        ReceivedDate = now,
                        CostPerBaseUnit = sur.product.CostPrice,
                        QuantityReceived = sur.diffQty,
                        QuantityRemaining = sur.diffQty,
                        Notes = $"تسوية زيادة جرد مخزون معتمدة بتاريخ {now:yyyy/MM/dd}",
                        InsertDate = now,
                        InsertUserCode = currentUserName
                    };
                    await _context.ProductBatches.AddAsync(surplusBatch);

                    var targetItem = dto.Items.First(i => i.ProductId == sur.product.Id);
                    sur.product.CurrentQuantity = targetItem.ActualQuantity;
                    sur.product.LastUpdate = now;

                    var inv = inventories.FirstOrDefault(i => i.ProductId == sur.product.Id);
                    if (inv != null)
                    {
                        inv.Quantity = (int)sur.product.CurrentQuantity;
                        inv.LastUpdate = now;
                    }
                }

                result.GeneratedDocuments.Add($"دفعات واردة لتسوية الزيادة لعدد {surpluses.Count} صنف بقيمة {result.TotalSurplusCost:N2} ج.م");
            }

            // If no shortages, set positive matching summary
            if (!shortages.Any() && !surpluses.Any())
            {
                result.SettlementSummary = "كافة الأصناف مطابقة 100% بين رصيد النظام ورصيد الجرد الفعلي.";
            }
            else if (!shortages.Any())
            {
                result.SettlementSummary = $"تمت تسوية الزيادة في {surpluses.Count} صنف بقيمة {result.TotalSurplusCost:N2} ج.م دون وجود أي عجز.";
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            _repositoryWrapper.Products.InvalidateCache();
            _repositoryWrapper.Inventories.InvalidateCache();

            return Ok(new SingleObjectResponseModel<StockAuditReconciliationResultDto>
            {
                IsDone = true,
                ReturnMessage = "تمت عملية مطابقة وتسوية الجرد الفعلي للمخزون بنجاح.",
                SingleObject = result
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء تسوية الجرد: {ex.Message}"
            });
        }
    }
}
