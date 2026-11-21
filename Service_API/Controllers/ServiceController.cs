using Contracts.DTOs.WorkshopService;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ServiceController : ControllerBase
{
    private readonly RepositoryContext _context;

    public ServiceController(RepositoryContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var services = await _context.WorkshopServices
            .Include(s => s.ConsumedProducts)
                .ThenInclude(cp => cp.Product)
            .Where(s => !s.IsDeleted)
            .OrderBy(s => s.Category)
            .ThenBy(s => s.Name)
            .Select(s => new WorkshopServiceDto
            {
                Id = s.Id,
                Name = s.Name,
                Category = s.Category,
                Price = s.Price,
                EstimatedDurationMinutes = s.EstimatedDurationMinutes,
                RepeatIntervalMonths = s.RepeatIntervalMonths,
                RepeatIntervalKm = s.RepeatIntervalKm,
                Description = s.Description,
                IsActive = s.IsActive,
                ConsumedProducts = s.ConsumedProducts
                    .Where(cp => !cp.IsDeleted)
                    .Select(cp => new WorkshopServiceConsumptionDto
                    {
                        Id = cp.Id,
                        ProductId = cp.ProductId,
                        ProductName = cp.Product != null ? cp.Product.Name : "",
                        ProductSKU = cp.Product != null ? cp.Product.SKU : "",
                        Unit = cp.Product != null ? (cp.Product.Unit ?? "قطعة") : "قطعة",
                        Quantity = cp.Quantity,
                        Notes = cp.Notes
                    }).ToList()
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<WorkshopServiceDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب الخدمات بنجاح",
            Objects = services
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById([FromRoute] int id)
    {
        var service = await _context.WorkshopServices
            .Include(s => s.ConsumedProducts)
                .ThenInclude(cp => cp.Product)
            .Where(s => s.Id == id && !s.IsDeleted)
            .Select(s => new WorkshopServiceDto
            {
                Id = s.Id,
                Name = s.Name,
                Category = s.Category,
                Price = s.Price,
                EstimatedDurationMinutes = s.EstimatedDurationMinutes,
                RepeatIntervalMonths = s.RepeatIntervalMonths,
                RepeatIntervalKm = s.RepeatIntervalKm,
                Description = s.Description,
                IsActive = s.IsActive,
                ConsumedProducts = s.ConsumedProducts
                    .Where(cp => !cp.IsDeleted)
                    .Select(cp => new WorkshopServiceConsumptionDto
                    {
                        Id = cp.Id,
                        ProductId = cp.ProductId,
                        ProductName = cp.Product != null ? cp.Product.Name : "",
                        ProductSKU = cp.Product != null ? cp.Product.SKU : "",
                        Unit = cp.Product != null ? (cp.Product.Unit ?? "قطعة") : "قطعة",
                        Quantity = cp.Quantity,
                        Notes = cp.Notes
                    }).ToList()
            })
            .FirstOrDefaultAsync();

        if (service == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الخدمة غير موجودة." });

        return Ok(new SingleObjectResponseModel<WorkshopServiceDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات الخدمة بنجاح",
            SingleObject = service
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] WorkshopServiceCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم الخدمة مطلوب." });

        var service = new WorkshopService
        {
            Name = dto.Name.Trim(),
            Category = string.IsNullOrWhiteSpace(dto.Category) ? "ميكانيكا" : dto.Category.Trim(),
            Price = dto.Price,
            EstimatedDurationMinutes = dto.EstimatedDurationMinutes > 0 ? dto.EstimatedDurationMinutes : 30,
            RepeatIntervalMonths = dto.RepeatIntervalMonths,
            RepeatIntervalKm = dto.RepeatIntervalKm,
            Description = dto.Description,
            IsActive = true,
            InsertDate = DateTime.UtcNow
        };

        if (dto.ConsumedProducts != null && dto.ConsumedProducts.Any())
        {
            foreach (var item in dto.ConsumedProducts.Where(x => x.ProductId > 0 && x.Quantity > 0))
            {
                service.ConsumedProducts.Add(new WorkshopServiceConsumption
                {
                    ProductId = item.ProductId,
                    Quantity = item.Quantity,
                    Notes = item.Notes,
                    InsertDate = DateTime.UtcNow
                });
            }
        }

        await _context.WorkshopServices.AddAsync(service);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تمت إضافة الخدمة بنجاح.",
            SingleObject = new { service.Id, service.Name, service.Price }
        });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] WorkshopServiceUpdateDto dto)
    {
        var service = await _context.WorkshopServices
            .Include(s => s.ConsumedProducts)
            .FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted);

        if (service == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الخدمة غير موجودة." });

        if (!string.IsNullOrWhiteSpace(dto.Name)) service.Name = dto.Name.Trim();
        if (!string.IsNullOrWhiteSpace(dto.Category)) service.Category = dto.Category.Trim();
        service.Price = dto.Price;
        service.EstimatedDurationMinutes = dto.EstimatedDurationMinutes > 0 ? dto.EstimatedDurationMinutes : 30;
        service.RepeatIntervalMonths = dto.RepeatIntervalMonths;
        service.RepeatIntervalKm = dto.RepeatIntervalKm;
        service.Description = dto.Description;
        service.IsActive = dto.IsActive;
        service.LastUpdate = DateTime.UtcNow;

        // Update consumed products
        if (dto.ConsumedProducts != null)
        {
            // Soft delete existing consumptions
            foreach (var existing in service.ConsumedProducts.Where(cp => !cp.IsDeleted))
            {
                existing.IsDeleted = true;
                existing.DeleteDate = DateTime.UtcNow;
            }

            // Add new consumptions
            foreach (var item in dto.ConsumedProducts.Where(x => x.ProductId > 0 && x.Quantity > 0))
            {
                service.ConsumedProducts.Add(new WorkshopServiceConsumption
                {
                    WorkshopServiceId = service.Id,
                    ProductId = item.ProductId,
                    Quantity = item.Quantity,
                    Notes = item.Notes,
                    InsertDate = DateTime.UtcNow
                });
            }
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم تحديث الخدمة بنجاح.",
            SingleObject = new { service.Id, service.Name, service.Price }
        });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var service = await _context.WorkshopServices
            .Include(s => s.ConsumedProducts)
            .FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted);

        if (service == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الخدمة غير موجودة." });

        service.IsDeleted = true;
        service.DeleteDate = DateTime.UtcNow;

        foreach (var cp in service.ConsumedProducts.Where(x => !x.IsDeleted))
        {
            cp.IsDeleted = true;
            cp.DeleteDate = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف الخدمة بنجاح."
        });
    }
}
