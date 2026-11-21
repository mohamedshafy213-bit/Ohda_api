using System.Security.Claims;
using Contracts.DTOs.Reservations;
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
public class BaysController : ControllerBase
{
    private readonly RepositoryContext _context;

    public BaysController(RepositoryContext context)
    {
        _context = context;
    }

    private int GetUserBranchId()
    {
        var branchClaim = User.FindFirst("BranchId")?.Value;
        if (!string.IsNullOrEmpty(branchClaim) && int.TryParse(branchClaim, out int branchId))
            return branchId;
        return 1;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] bool? onlyActive = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.Bays
            .Include(b => b.BayTypeLookup)
            .Where(b => b.BranchId == branchId && !b.IsDeleted);

        if (onlyActive == true)
            query = query.Where(b => b.IsActive);

        var today = DateTime.UtcNow.Date;
        var bays = await query
            .OrderBy(b => b.SortOrder)
            .ThenBy(b => b.Name)
            .Select(b => new BayDto
            {
                Id = b.Id,
                Name = b.Name,
                BayTypeLookupId = b.BayTypeLookupId,
                BayTypeName = b.BayTypeLookup != null ? b.BayTypeLookup.LabelAr : null,
                IsActive = b.IsActive,
                SortOrder = b.SortOrder,
                Notes = b.Notes,
                ActiveBookingsCount = _context.Bookings.Count(bk => bk.BayId == b.Id && !bk.IsDeleted &&
                    bk.BookingDate.Date == today &&
                    (int)bk.Status != 6) // not Cancelled
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<BayDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات الرافعات وحارات الورشة بنجاح",
            Objects = bays
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById([FromRoute] int id)
    {
        var branchId = GetUserBranchId();
        var bay = await _context.Bays
            .Include(b => b.BayTypeLookup)
            .FirstOrDefaultAsync(b => b.Id == id && b.BranchId == branchId && !b.IsDeleted);

        if (bay == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الرافعة غير موجودة." });

        var dto = new BayDto
        {
            Id = bay.Id,
            Name = bay.Name,
            BayTypeLookupId = bay.BayTypeLookupId,
            BayTypeName = bay.BayTypeLookup != null ? bay.BayTypeLookup.LabelAr : null,
            IsActive = bay.IsActive,
            SortOrder = bay.SortOrder,
            Notes = bay.Notes
        };

        return Ok(new SingleObjectResponseModel<BayDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات الرافعة بنجاح",
            SingleObject = dto
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateBayDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم الرافعة / الحارة مطلوب." });

        var branchId = GetUserBranchId();
        var userCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

        var bay = new Bay
        {
            Name = dto.Name.Trim(),
            BayTypeLookupId = dto.BayTypeLookupId,
            IsActive = dto.IsActive,
            SortOrder = dto.SortOrder > 0 ? dto.SortOrder : 1,
            Notes = dto.Notes,
            BranchId = branchId,
            InsertDate = DateTime.UtcNow,
            InsertUserCode = userCode
        };

        await _context.Bays.AddAsync(bay);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تمت إضافة الرافعة / منطقة العمل بنجاح."
        });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] UpdateBayDto dto)
    {
        var branchId = GetUserBranchId();
        var bay = await _context.Bays.FirstOrDefaultAsync(b => b.Id == id && b.BranchId == branchId && !b.IsDeleted);

        if (bay == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الرافعة غير موجودة." });

        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم الرافعة مطلوب." });

        bay.Name = dto.Name.Trim();
        bay.BayTypeLookupId = dto.BayTypeLookupId;
        bay.IsActive = dto.IsActive;
        bay.SortOrder = dto.SortOrder;
        bay.Notes = dto.Notes;
        bay.LastUpdate = DateTime.UtcNow;
        bay.UpdateUserCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم تحديث بيانات الرافعة بنجاح."
        });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var branchId = GetUserBranchId();
        var bay = await _context.Bays.FirstOrDefaultAsync(b => b.Id == id && b.BranchId == branchId && !b.IsDeleted);

        if (bay == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الرافعة غير موجودة." });

        // Check if there are active or upcoming bookings
        var hasUpcomingBookings = await _context.Bookings.AnyAsync(bk => bk.BayId == id && !bk.IsDeleted &&
            bk.BookingDate >= DateTime.UtcNow.Date && (int)bk.Status != 6);

        if (hasUpcomingBookings)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن حذف الرافعة لأنها مرتبطة بحجوزات قائمة أو مستقبلية. يمكنك إيقاف تفعيلها بدلاً من ذلك."
            });
        }

        bay.IsDeleted = true;
        bay.DeleteDate = DateTime.UtcNow;
        bay.DeleteUserCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف الرافعة بنجاح."
        });
    }
}
