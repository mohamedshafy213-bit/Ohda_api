using Contracts.DTOs.Estimate;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize(Roles = "SuperAdmin,Admin,Manager,Supervisor,Cashier,Receptionist")]
[ApiController]
[Route("api/[controller]")]
public class EstimatesController : ControllerBase
{
    private readonly RepositoryContext _context;

    public EstimatesController(RepositoryContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] EstimateStatus? status = null, [FromQuery] int? clientId = null, [FromQuery] string? search = null)
    {
        var query = _context.Estimates
            .Include(e => e.Client)
            .Include(e => e.Vehicle)
            .Include(e => e.Services.Where(s => !s.IsDeleted))
            .Include(e => e.Products.Where(p => !p.IsDeleted))
            .Include(e => e.ConvertedToJobCard)
            .Where(e => !e.IsDeleted);

        if (status.HasValue)
        {
            query = query.Where(e => e.Status == status.Value);
        }

        if (clientId.HasValue)
        {
            query = query.Where(e => e.ClientId == clientId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(e =>
                e.EstimateNumber.ToLower().Contains(s) ||
                (e.Client != null && (e.Client.Name.ToLower().Contains(s) || e.Client.Phone.Contains(s))) ||
                (e.Vehicle != null && e.Vehicle.PlateNumber.ToLower().Contains(s)));
        }

        var entities = await query
            .OrderByDescending(e => e.InsertDate)
            .ToListAsync();

        var list = entities.Select(MapToDto).ToList();

        return Ok(new ListOfObjectsResponseModel<EstimateDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب عروض الأسعار بنجاح",
            Objects = list
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById([FromRoute] int id)
    {
        var estimate = await _context.Estimates
            .Include(e => e.Client)
            .Include(e => e.Vehicle)
            .Include(e => e.Services.Where(s => !s.IsDeleted))
            .Include(e => e.Products.Where(p => !p.IsDeleted))
            .Include(e => e.ConvertedToJobCard)
            .FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);

        if (estimate == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "عرض السعر غير موجود." });

        return Ok(new SingleObjectResponseModel<EstimateDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات عرض السعر بنجاح",
            SingleObject = MapToDto(estimate)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] EstimateCreateDto dto)
    {
        var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == dto.ClientId && !c.IsDeleted);
        if (client == null)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل المحدد غير موجود." });

        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        // Auto-generate Estimate Number: EST-YYMM-XXXX
        var datePrefix = $"EST-{DateTime.UtcNow:yyMM}";
        var countThisMonth = await _context.Estimates.IgnoreQueryFilters().CountAsync(e => e.EstimateNumber.StartsWith(datePrefix));
        var estimateNumber = $"{datePrefix}-{(countThisMonth + 1):D4}";

        var estimate = new Estimate
        {
            EstimateNumber = estimateNumber,
            ClientId = dto.ClientId,
            VehicleId = dto.VehicleId,
            Status = EstimateStatus.Draft,
            ValidUntil = dto.ValidUntil ?? DateTime.UtcNow.AddDays(7),
            Discount = dto.Discount,
            Tax = dto.Tax,
            Notes = dto.Notes,
            UserId = userId,
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };

        decimal subTotal = 0;

        // 1. Add Services
        if (dto.Services != null && dto.Services.Any())
        {
            foreach (var s in dto.Services.Where(x => !string.IsNullOrWhiteSpace(x.ServiceName)))
            {
                estimate.Services.Add(new EstimateService
                {
                    WorkshopServiceId = s.WorkshopServiceId,
                    ServiceName = s.ServiceName.Trim(),
                    Category = s.Category ?? "ميكانيكا",
                    Price = s.Price,
                    Notes = s.Notes,
                    InsertDate = DateTime.UtcNow
                });
                subTotal += s.Price;
            }
        }

        // 2. Add Products
        if (dto.Products != null && dto.Products.Any())
        {
            var productIds = dto.Products.Select(p => p.ProductId).Distinct().ToList();
            var productsDb = await _context.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            foreach (var p in dto.Products)
            {
                productsDb.TryGetValue(p.ProductId, out var prod);
                var costPrice = prod?.PurchasePrice ?? 0;
                var unitPrice = p.UnitPrice > 0 ? p.UnitPrice : (prod?.UnitPrice ?? 0);
                var lineTotal = unitPrice * p.Quantity;

                estimate.Products.Add(new EstimateProduct
                {
                    ProductId = p.ProductId,
                    ProductName = prod?.Name ?? p.ProductName,
                    ProductSKU = prod?.SKU ?? p.ProductSKU ?? "",
                    Unit = prod?.Unit ?? p.Unit ?? "قطعة",
                    Quantity = p.Quantity,
                    UnitPrice = unitPrice,
                    CostPrice = costPrice,
                    TotalPrice = lineTotal,
                    Notes = p.Notes,
                    InsertDate = DateTime.UtcNow
                });
                subTotal += lineTotal;
            }
        }

        estimate.SubTotal = subTotal;
        estimate.TotalAmount = Math.Max(0, subTotal - estimate.Discount + estimate.Tax);

        _context.Estimates.Add(estimate);
        await _context.SaveChangesAsync();

        // Reload to map relations
        await _context.Entry(estimate).Reference(e => e.Client).LoadAsync();
        if (estimate.VehicleId.HasValue)
            await _context.Entry(estimate).Reference(e => e.Vehicle).LoadAsync();

        return Ok(new SingleObjectResponseModel<EstimateDto>
        {
            IsDone = true,
            ReturnMessage = "تم إنشاء عرض السعر بنجاح",
            SingleObject = MapToDto(estimate)
        });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] EstimateUpdateDto dto)
    {
        var estimate = await _context.Estimates
            .Include(e => e.Services)
            .Include(e => e.Products)
            .FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);

        if (estimate == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "عرض السعر غير موجود." });

        if (estimate.Status == EstimateStatus.Approved && estimate.ConvertedToJobCardId.HasValue)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن تعديل عرض سعر تم تحويله بالفعل إلى أمر شغل." });

        if (dto.VehicleId.HasValue)
            estimate.VehicleId = dto.VehicleId;

        if (dto.ValidUntil.HasValue)
            estimate.ValidUntil = dto.ValidUntil.Value;

        estimate.Discount = dto.Discount;
        estimate.Tax = dto.Tax;
        estimate.Notes = dto.Notes;
        estimate.LastUpdate = DateTime.UtcNow;

        // Clear existing line items
        _context.EstimateServices.RemoveRange(estimate.Services);
        _context.EstimateProducts.RemoveRange(estimate.Products);

        decimal subTotal = 0;

        // Re-add Services
        if (dto.Services != null && dto.Services.Any())
        {
            foreach (var s in dto.Services.Where(x => !string.IsNullOrWhiteSpace(x.ServiceName)))
            {
                estimate.Services.Add(new EstimateService
                {
                    WorkshopServiceId = s.WorkshopServiceId,
                    ServiceName = s.ServiceName.Trim(),
                    Category = s.Category ?? "ميكانيكا",
                    Price = s.Price,
                    Notes = s.Notes,
                    InsertDate = DateTime.UtcNow
                });
                subTotal += s.Price;
            }
        }

        // Re-add Products
        if (dto.Products != null && dto.Products.Any())
        {
            var productIds = dto.Products.Select(p => p.ProductId).Distinct().ToList();
            var productsDb = await _context.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            foreach (var p in dto.Products)
            {
                productsDb.TryGetValue(p.ProductId, out var prod);
                var costPrice = prod?.PurchasePrice ?? 0;
                var unitPrice = p.UnitPrice > 0 ? p.UnitPrice : (prod?.UnitPrice ?? 0);
                var lineTotal = unitPrice * p.Quantity;

                estimate.Products.Add(new EstimateProduct
                {
                    ProductId = p.ProductId,
                    ProductName = prod?.Name ?? p.ProductName,
                    ProductSKU = prod?.SKU ?? p.ProductSKU ?? "",
                    Unit = prod?.Unit ?? p.Unit ?? "قطعة",
                    Quantity = p.Quantity,
                    UnitPrice = unitPrice,
                    CostPrice = costPrice,
                    TotalPrice = lineTotal,
                    Notes = p.Notes,
                    InsertDate = DateTime.UtcNow
                });
                subTotal += lineTotal;
            }
        }

        estimate.SubTotal = subTotal;
        estimate.TotalAmount = Math.Max(0, subTotal - estimate.Discount + estimate.Tax);

        await _context.SaveChangesAsync();

        await _context.Entry(estimate).Reference(e => e.Client).LoadAsync();
        if (estimate.VehicleId.HasValue)
            await _context.Entry(estimate).Reference(e => e.Vehicle).LoadAsync();

        return Ok(new SingleObjectResponseModel<EstimateDto>
        {
            IsDone = true,
            ReturnMessage = "تم تحديث عرض السعر بنجاح",
            SingleObject = MapToDto(estimate)
        });
    }

    [HttpPut("{id}/status")]
    public async Task<IActionResult> UpdateStatus([FromRoute] int id, [FromBody] EstimateStatusUpdateDto dto)
    {
        var estimate = await _context.Estimates
            .Include(e => e.Client)
            .Include(e => e.Vehicle)
            .FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);

        if (estimate == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "عرض السعر غير موجود." });

        estimate.Status = dto.Status;
        if (dto.Status == EstimateStatus.Rejected && !string.IsNullOrWhiteSpace(dto.Reason))
        {
            estimate.RejectReason = dto.Reason.Trim();
        }
        estimate.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<EstimateDto>
        {
            IsDone = true,
            ReturnMessage = "تم تغيير حالة عرض السعر بنجاح",
            SingleObject = MapToDto(estimate)
        });
    }

    [HttpPost("{id}/convert-to-job")]
    public async Task<IActionResult> ConvertToJobCard([FromRoute] int id)
    {
        var estimate = await _context.Estimates
            .Include(e => e.Client)
            .Include(e => e.Vehicle)
            .Include(e => e.Services.Where(s => !s.IsDeleted))
            .Include(e => e.Products.Where(p => !p.IsDeleted))
            .FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);

        if (estimate == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "عرض السعر غير موجود." });

        if (estimate.ConvertedToJobCardId.HasValue)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "تم تحويل عرض السعر هذا بالفعل من قبل إلى أمر شغل."
            });
        }

        var userName = User.Identity?.Name ?? "Admin";
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        // Generate Job Number: JOB-YYMM-XXXX
        var datePrefix = $"JOB-{DateTime.UtcNow:yyMM}";
        var countThisMonth = await _context.JobCards.IgnoreQueryFilters().CountAsync(j => j.JobNumber.StartsWith(datePrefix));
        var jobNumber = $"{datePrefix}-{(countThisMonth + 1):D4}";

        var job = new JobCard
        {
            JobNumber = jobNumber,
            ClientId = estimate.ClientId,
            VehicleId = estimate.VehicleId,
            CustomerName = estimate.Client?.Name ?? "عميل",
            CustomerPhone = estimate.Client?.Phone ?? "",
            CarPlate = estimate.Vehicle?.PlateNumber ?? estimate.Client?.CarPlate ?? "بدون لوحة",
            CarModel = estimate.Vehicle != null ? $"{estimate.Vehicle.Model} {estimate.Vehicle.Year}".Trim() : (estimate.Client?.CarModel ?? ""),
            Odometer = estimate.Vehicle?.CurrentMileage,
            Notes = $"محول من عرض سعر رقم: {estimate.EstimateNumber}. " + (estimate.Notes ?? ""),
            Status = JobCardStatus.Open,
            SubTotal = estimate.SubTotal,
            Discount = estimate.Discount,
            Tax = estimate.Tax,
            TotalAmount = estimate.TotalAmount,
            PaidAmount = 0,
            RemainingBalance = estimate.TotalAmount,
            UserId = userId,
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };

        // Copy services
        foreach (var s in estimate.Services)
        {
            job.Services.Add(new JobCardService
            {
                WorkshopServiceId = s.WorkshopServiceId,
                ServiceName = s.ServiceName,
                Category = s.Category,
                Price = s.Price,
                Notes = s.Notes,
                InsertDate = DateTime.UtcNow
            });
        }

        // Copy products
        foreach (var p in estimate.Products)
        {
            job.Products.Add(new JobCardProduct
            {
                ProductId = p.ProductId,
                ProductName = p.ProductName,
                ProductSKU = p.ProductSKU,
                Unit = p.Unit,
                Quantity = p.Quantity,
                UnitPrice = p.UnitPrice,
                CostPrice = p.CostPrice,
                TotalPrice = p.TotalPrice,
                Notes = p.Notes,
                InsertDate = DateTime.UtcNow
            });
        }

        _context.JobCards.Add(job);
        await _context.SaveChangesAsync();

        // Update Estimate link
        estimate.ConvertedToJobCardId = job.Id;
        estimate.Status = EstimateStatus.Approved;
        estimate.LastUpdate = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<EstimateConvertToJobResultDto>
        {
            IsDone = true,
            ReturnMessage = $"تم تحويل عرض السعر إلى أمر الشغل رقم {job.JobNumber} بنجاح",
            SingleObject = new EstimateConvertToJobResultDto
            {
                JobCardId = job.Id,
                JobNumber = job.JobNumber,
                EstimateId = estimate.Id
            }
        });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var estimate = await _context.Estimates.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (estimate == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "عرض السعر غير موجود." });

        if (estimate.ConvertedToJobCardId.HasValue)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن حذف عرض سعر محول لأمر شغل." });

        estimate.IsDeleted = true;
        estimate.DeleteDate = DateTime.UtcNow;
        estimate.DeleteUserCode = User.Identity?.Name;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف عرض السعر بنجاح"
        });
    }

    private static EstimateDto MapToDto(Estimate e)
    {
        return new EstimateDto
        {
            Id = e.Id,
            EstimateNumber = e.EstimateNumber,
            ClientId = e.ClientId,
            ClientName = e.Client?.Name ?? "",
            ClientPhone = e.Client?.Phone ?? "",
            VehicleId = e.VehicleId,
            VehiclePlate = e.Vehicle?.PlateNumber,
            VehicleModel = e.Vehicle != null ? $"{e.Vehicle.Model} {e.Vehicle.Year}".Trim() : null,
            Status = e.Status,
            ValidUntil = e.ValidUntil,
            SubTotal = e.SubTotal,
            Discount = e.Discount,
            Tax = e.Tax,
            TotalAmount = e.TotalAmount,
            Notes = e.Notes,
            RejectReason = e.RejectReason,
            ConvertedToJobCardId = e.ConvertedToJobCardId,
            ConvertedToJobNumber = e.ConvertedToJobCard?.JobNumber,
            InsertDate = e.InsertDate,
            UserId = e.UserId,
            UserName = e.UserName,
            Services = e.Services.Where(s => !s.IsDeleted).Select(s => new EstimateServiceDto
            {
                Id = s.Id,
                WorkshopServiceId = s.WorkshopServiceId,
                ServiceName = s.ServiceName,
                Category = s.Category,
                Price = s.Price,
                Notes = s.Notes
            }).ToList(),
            Products = e.Products.Where(p => !p.IsDeleted).Select(p => new EstimateProductDto
            {
                Id = p.Id,
                ProductId = p.ProductId,
                ProductName = p.ProductName,
                ProductSKU = p.ProductSKU,
                Unit = p.Unit,
                Quantity = p.Quantity,
                UnitPrice = p.UnitPrice,
                CostPrice = p.CostPrice,
                TotalPrice = p.TotalPrice,
                Notes = p.Notes
            }).ToList()
        };
    }
}
