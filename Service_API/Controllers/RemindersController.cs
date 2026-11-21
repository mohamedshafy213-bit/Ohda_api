using Contracts.DTOs.Reminders;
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
public class RemindersController : ControllerBase
{
    private readonly RepositoryContext _context;

    public RemindersController(RepositoryContext context)
    {
        _context = context;
    }

    // ==========================================
    // 1. Service Reminders Endpoints (تذكيرات الصيانة)
    // ==========================================

    [HttpGet("services")]
    public async Task<IActionResult> GetServiceReminders(
        [FromQuery] ReminderStatus? status = null,
        [FromQuery] string? dueFilter = null,
        [FromQuery] string? search = null)
    {
        var query = _context.ServiceReminders
            .Include(r => r.Client)
            .Include(r => r.Vehicle)
            .Include(r => r.WorkshopService)
            .Include(r => r.SourceJobCard)
            .Include(r => r.ContactOutcomeLookup)
            .Where(r => !r.IsDeleted);

        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        var today = DateTime.UtcNow.Date;
        var endOfWeek = today.AddDays(7);

        if (!string.IsNullOrWhiteSpace(dueFilter))
        {
            switch (dueFilter.ToLower())
            {
                case "overdue":
                    query = query.Where(r => r.Status == ReminderStatus.Pending && r.DueDate < today);
                    break;
                case "this_week":
                    query = query.Where(r => r.DueDate >= today && r.DueDate <= endOfWeek);
                    break;
                case "due_or_overdue":
                    query = query.Where(r => r.DueDate <= endOfWeek);
                    break;
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(r =>
                (r.Client != null && (r.Client.Name.ToLower().Contains(s) || r.Client.Phone.Contains(s))) ||
                (r.Vehicle != null && r.Vehicle.PlateNumber.ToLower().Contains(s)) ||
                (r.WorkshopService != null && r.WorkshopService.Name.ToLower().Contains(s)));
        }

        var entities = await query
            .OrderBy(r => r.DueDate)
            .ToListAsync();

        var list = entities.Select(r => new ServiceReminderDto
        {
            Id = r.Id,
            VehicleId = r.VehicleId,
            VehiclePlate = r.Vehicle?.PlateNumber ?? "",
            VehicleModel = r.Vehicle != null ? $"{r.Vehicle.Model} {r.Vehicle.Year}".Trim() : null,
            ClientId = r.ClientId,
            ClientName = r.Client?.Name ?? "",
            ClientPhone = r.Client?.Phone ?? "",
            WorkshopServiceId = r.WorkshopServiceId,
            ServiceName = r.WorkshopService?.Name ?? "",
            ServiceCategory = r.WorkshopService?.Category ?? "ميكانيكا",
            SourceJobCardId = r.SourceJobCardId,
            SourceJobNumber = r.SourceJobCard?.JobNumber,
            DueDate = r.DueDate,
            DueMileage = r.DueMileage,
            CurrentVehicleMileage = r.Vehicle?.CurrentMileage,
            Status = r.Status,
            ContactOutcomeLookupId = r.ContactOutcomeLookupId,
            ContactOutcomeLabel = r.ContactOutcomeLookup?.LabelAr,
            ContactedAt = r.ContactedAt,
            ContactNotes = r.ContactNotes,
            ConvertedToBookingId = r.ConvertedToBookingId
        }).ToList();

        return Ok(new ListOfObjectsResponseModel<ServiceReminderDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تذكيرات الصيانة بنجاح",
            Objects = list
        });
    }

    [HttpPut("services/{id}/contact")]
    public async Task<IActionResult> RecordContact([FromRoute] int id, [FromBody] RecordContactDto dto)
    {
        var reminder = await _context.ServiceReminders.FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted);
        if (reminder == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تذكير الصيانة غير موجود." });

        reminder.Status = dto.Status;
        reminder.ContactOutcomeLookupId = dto.ContactOutcomeLookupId;
        reminder.ContactNotes = dto.ContactNotes?.Trim();
        reminder.ContactedAt = DateTime.UtcNow;
        reminder.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم تسجيل نتيجة التواصل مع العميل بنجاح"
        });
    }

    [HttpPut("services/{id}/dismiss")]
    public async Task<IActionResult> DismissReminder([FromRoute] int id)
    {
        var reminder = await _context.ServiceReminders.FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted);
        if (reminder == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تذكير الصيانة غير موجود." });

        reminder.Status = ReminderStatus.Dismissed;
        reminder.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم تجاهل التذكير بنجاح"
        });
    }

    // ==========================================
    // 2. Manual Follow-up Tasks (مهام المتابعة اليدوية)
    // ==========================================

    [HttpGet("tasks")]
    public async Task<IActionResult> GetFollowUpTasks([FromQuery] FollowUpStatus? status = null, [FromQuery] long? assignedUserId = null)
    {
        var query = _context.FollowUpTasks
            .Include(t => t.Client)
            .Include(t => t.AssignedUser)
            .Where(t => !t.IsDeleted);

        if (status.HasValue)
        {
            query = query.Where(t => t.Status == status.Value);
        }

        if (assignedUserId.HasValue)
        {
            query = query.Where(t => t.AssignedUserId == assignedUserId.Value);
        }

        var entities = await query
            .OrderBy(t => t.Status)
            .ThenBy(t => t.DueDate)
            .ToListAsync();

        var list = entities.Select(t => new FollowUpTaskDto
        {
            Id = t.Id,
            ClientId = t.ClientId,
            ClientName = t.Client?.Name ?? "",
            ClientPhone = t.Client?.Phone ?? "",
            Title = t.Title,
            DueDate = t.DueDate,
            AssignedUserId = t.AssignedUserId,
            AssignedUserName = t.AssignedUser?.PersonName,
            Status = t.Status,
            Notes = t.Notes,
            CompletedAt = t.CompletedAt,
            InsertDate = t.InsertDate
        }).ToList();

        return Ok(new ListOfObjectsResponseModel<FollowUpTaskDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب مهام المتابعة بنجاح",
            Objects = list
        });
    }

    [HttpPost("tasks")]
    public async Task<IActionResult> CreateTask([FromBody] FollowUpTaskCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Title) || dto.ClientId <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "عنوان المهمة والعميل مطلوبان." });

        var client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == dto.ClientId && !c.IsDeleted);
        if (client == null)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل المحدد غير موجود." });

        var task = new FollowUpTask
        {
            ClientId = dto.ClientId,
            Title = dto.Title.Trim(),
            DueDate = dto.DueDate,
            AssignedUserId = dto.AssignedUserId,
            Notes = dto.Notes?.Trim(),
            Status = FollowUpStatus.Open,
            InsertDate = DateTime.UtcNow
        };

        _context.FollowUpTasks.Add(task);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم إنشاء مهمة المتابعة بنجاح"
        });
    }

    [HttpPut("tasks/{id}/complete")]
    public async Task<IActionResult> CompleteTask([FromRoute] int id)
    {
        var task = await _context.FollowUpTasks.FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted);
        if (task == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مهمة المتابعة غير موجودة." });

        task.Status = FollowUpStatus.Done;
        task.CompletedAt = DateTime.UtcNow;
        task.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم تحديد مهمة المتابعة كمكتملة بنجاح"
        });
    }

    [HttpDelete("tasks/{id}")]
    public async Task<IActionResult> DeleteTask([FromRoute] int id)
    {
        var task = await _context.FollowUpTasks.FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted);
        if (task == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مهمة المتابعة غير موجودة." });

        task.IsDeleted = true;
        task.DeleteDate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف مهمة المتابعة بنجاح"
        });
    }

    // ==========================================
    // 3. Unpaid Balance Aging (أعمار الديون والتحصيل)
    // ==========================================

    [HttpGet("unpaid-aging")]
    public async Task<IActionResult> GetUnpaidAging()
    {
        // Find all unpaid job cards to calculate exact age of balance
        var unpaidJobs = await _context.JobCards
            .Where(j => !j.IsDeleted && j.RemainingBalance > 0 && j.Status != JobCardStatus.Cancelled && j.ClientId.HasValue)
            .OrderBy(j => j.InsertDate)
            .ToListAsync();

        var clientIds = unpaidJobs.Select(j => j.ClientId!.Value).Distinct().ToList();
        var clients = await _context.Clients
            .Where(c => clientIds.Contains(c.Id) && !c.IsDeleted)
            .ToDictionaryAsync(c => c.Id);

        var report = new UnpaidAgingReportDto
        {
            Bucket0To30 = new AgingBucketDto { RangeKey = "0-30", RangeLabel = "من 0 إلى 30 يوماً" },
            Bucket31To60 = new AgingBucketDto { RangeKey = "31-60", RangeLabel = "من 31 إلى 60 يوماً" },
            Bucket61To90 = new AgingBucketDto { RangeKey = "61-90", RangeLabel = "من 61 إلى 90 يوماً" },
            BucketOver90 = new AgingBucketDto { RangeKey = "90+", RangeLabel = "أكثر من 90 يوماً (ديون قديمة)" }
        };

        var now = DateTime.UtcNow;

        // Group jobs by client
        var groupedByClient = unpaidJobs.GroupBy(j => j.ClientId!.Value);

        foreach (var group in groupedByClient)
        {
            clients.TryGetValue(group.Key, out var client);
            if (client == null) continue;

            var oldestJob = group.OrderBy(j => j.InsertDate).First();
            var totalClientOwed = group.Sum(j => j.RemainingBalance);
            var ageDays = (int)(now - (oldestJob.InsertDate ?? now)).TotalDays;
            if (ageDays < 0) ageDays = 0;

            var clientItem = new AgingBucketClientDto
            {
                ClientId = client.Id,
                ClientName = client.Name,
                ClientPhone = client.Phone,
                BalanceOwed = totalClientOwed,
                AgeDays = ageDays,
                OldestInvoiceDate = oldestJob.InsertDate ?? now,
                LastJobNumber = group.OrderByDescending(j => j.InsertDate).First().JobNumber
            };

            report.TotalUnpaidReceivables += totalClientOwed;
            report.TotalDebtorClients++;

            if (ageDays <= 30)
            {
                report.Bucket0To30.Clients.Add(clientItem);
                report.Bucket0To30.TotalAmount += totalClientOwed;
                report.Bucket0To30.ClientsCount++;
            }
            else if (ageDays <= 60)
            {
                report.Bucket31To60.Clients.Add(clientItem);
                report.Bucket31To60.TotalAmount += totalClientOwed;
                report.Bucket31To60.ClientsCount++;
            }
            else if (ageDays <= 90)
            {
                report.Bucket61To90.Clients.Add(clientItem);
                report.Bucket61To90.TotalAmount += totalClientOwed;
                report.Bucket61To90.ClientsCount++;
            }
            else
            {
                report.BucketOver90.Clients.Add(clientItem);
                report.BucketOver90.TotalAmount += totalClientOwed;
                report.BucketOver90.ClientsCount++;
            }
        }

        return Ok(new SingleObjectResponseModel<UnpaidAgingReportDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تقرير أعمار الديون بنجاح",
            SingleObject = report
        });
    }
}
