using System.Security.Claims;
using Contracts.DTOs.Reservations;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Contracts.Interfaces.Services;

using Service_API.Services;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class BookingsController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IOutboxService _outboxService;
    private readonly IWhatsAppService _whatsAppService;
    private readonly IBranchClock _clock;
    private readonly IBranchOperationsService _operations;

    public BookingsController(RepositoryContext context, IOutboxService outboxService, IWhatsAppService whatsAppService,
        IBranchClock? clock = null, IBranchOperationsService? operations = null)
    {
        _context = context;
        _outboxService = outboxService;
        _whatsAppService = whatsAppService;
        _clock = clock ?? new BranchClock(context);
        _operations = operations ?? new BranchOperationsService(context, _clock, new MemoryCache(new MemoryCacheOptions()));
    }

    private int GetUserBranchId()
    {
        if (_context.CurrentBranchId is > 0)
            return _context.CurrentBranchId.Value;
        var branchClaim = User.FindFirst("BranchId")?.Value
            ?? User.FindFirst("branch_id")?.Value
            ?? User.FindFirst("branchId")?.Value;
        if (!string.IsNullOrEmpty(branchClaim) && int.TryParse(branchClaim, out int branchId) && branchId > 0)
            return branchId;
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var header) && int.TryParse(header, out var headerBranchId) && headerBranchId > 0)
            return headerBranchId;
        return 1;
    }

    // ==========================================
    // 1. Availability & Conflict Checker
    // ==========================================

    [HttpPost("check-availability")]
    public async Task<IActionResult> CheckAvailability([FromBody] CheckAvailabilityRequestDto dto)
    {
        var branchId = GetUserBranchId();
        var dateUtc = DateTime.SpecifyKind(dto.BookingDate.Date, DateTimeKind.Utc);

        if (!TimeSpan.TryParse(dto.StartTime, out var startTime))
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "صيغة وقت البدء غير صحيحة (مثال: 09:30)."
            });
        }

        var duration = dto.DurationMinutes > 0 ? dto.DurationMinutes : 60;
        var endTime = startTime.Add(TimeSpan.FromMinutes(duration));

        // 1. Check Holiday
        var isHoliday = await _context.HolidayDates.AnyAsync(h => h.BranchId == branchId && !h.IsDeleted &&
            (h.HolidayDateValue.Date == dateUtc || (h.IsRecurring && h.HolidayDateValue.Month == dateUtc.Month && h.HolidayDateValue.Day == dateUtc.Day)));

        if (isHoliday)
        {
            return Ok(new SingleObjectResponseModel<CheckAvailabilityResponseDto>
            {
                IsDone = true,
                SingleObject = new CheckAvailabilityResponseDto
                {
                    IsAvailable = false,
                    IsHoliday = true,
                    ConflictReason = "هذا التاريخ يوافق عطلة رسمية بالورشة."
                }
            });
        }

        // 2. Check Working Hours Config
        int dayOfWeek = (int)dateUtc.DayOfWeek;
        var workingConfig = await _context.WorkingHoursConfigs
            .FirstOrDefaultAsync(w => w.BranchId == branchId && w.DayOfWeek == dayOfWeek && !w.IsDeleted);

        if (workingConfig == null && dateUtc.DayOfWeek == DayOfWeek.Sunday)
        {
            return Ok(new SingleObjectResponseModel<CheckAvailabilityResponseDto>
            {
                IsDone = true,
                SingleObject = new CheckAvailabilityResponseDto
                {
                    IsAvailable = false,
                    IsClosedDay = true,
                    ConflictReason = "Sunday is the default weekly holiday. Configure working hours to change it."
                }
            });
        }

        if (workingConfig != null)
        {
            if (!workingConfig.IsWorkingDay)
            {
                return Ok(new SingleObjectResponseModel<CheckAvailabilityResponseDto>
                {
                    IsDone = true,
                    SingleObject = new CheckAvailabilityResponseDto
                    {
                        IsAvailable = false,
                        IsClosedDay = true,
                        ConflictReason = $"يوم {workingConfig.DayName} يوم إجازة وعطلة أسبوعية بالورشة."
                    }
                });
            }

            if (startTime < workingConfig.OpenTime || endTime > workingConfig.CloseTime)
            {
                return Ok(new SingleObjectResponseModel<CheckAvailabilityResponseDto>
                {
                    IsDone = true,
                    SingleObject = new CheckAvailabilityResponseDto
                    {
                        IsAvailable = false,
                        IsOutsideWorkingHours = true,
                        ConflictReason = $"الوقت المطلوب خارج مواعيد العمل الرسمية (ساعات العمل من {workingConfig.OpenTime:hh\\:mm} حتى {workingConfig.CloseTime:hh\\:mm})."
                    }
                });
            }
        }

        // 3. Check Bay Overlap
        var query = _context.Bookings.Where(b => b.BranchId == branchId && !b.IsDeleted &&
            b.BookingDate.Date == dateUtc &&
            b.Status != BookingStatus.Cancelled);

        if (dto.ExcludeBookingId.HasValue)
            query = query.Where(b => b.Id != dto.ExcludeBookingId.Value);

        var bayConflict = await query
            .Where(b => b.BayId == dto.BayId &&
                        startTime < b.EndTime && endTime > b.StartTime)
            .FirstOrDefaultAsync();

        if (bayConflict != null)
        {
            return Ok(new SingleObjectResponseModel<CheckAvailabilityResponseDto>
            {
                IsDone = true,
                SingleObject = new CheckAvailabilityResponseDto
                {
                    IsAvailable = false,
                    ConflictReason = $"يوجد تعارض في الحجز! الرافعة محجوزة بالفعل من الساعة {bayConflict.StartTime:hh\\:mm} حتى {bayConflict.EndTime:hh\\:mm} برقم حجز ({bayConflict.BookingNumber})."
                }
            });
        }

        // 4. Check Technician Overlap (if assigned)
        if (dto.TechnicianEmployeeId.HasValue && dto.TechnicianEmployeeId.Value > 0)
        {
            var techConflict = await query
                .Where(b => b.TechnicianEmployeeId == dto.TechnicianEmployeeId.Value &&
                            startTime < b.EndTime && endTime > b.StartTime)
                .FirstOrDefaultAsync();

            if (techConflict != null)
            {
                return Ok(new SingleObjectResponseModel<CheckAvailabilityResponseDto>
                {
                    IsDone = true,
                    SingleObject = new CheckAvailabilityResponseDto
                    {
                        IsAvailable = false,
                        ConflictReason = $"الفني المختار لديه حجز آخر في نفس التوقيت من {techConflict.StartTime:hh\\:mm} حتى {techConflict.EndTime:hh\\:mm}."
                    }
                });
            }
        }

        return Ok(new SingleObjectResponseModel<CheckAvailabilityResponseDto>
        {
            IsDone = true,
            SingleObject = new CheckAvailabilityResponseDto
            {
                IsAvailable = true,
                ConflictReason = null
            }
        });
    }

    // ==========================================
    // 2. Get Bookings
    // ==========================================

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] DateTime? date = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] int? bayId = null,
        [FromQuery] int? technicianId = null,
        [FromQuery] BookingStatus? status = null,
        [FromQuery] string? search = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.Bookings
            .Include(b => b.Client)
            .Include(b => b.Vehicle)
                .ThenInclude(v => v.BrandLookup)
            .Include(b => b.Bay)
            .Include(b => b.Technician)
            .Include(b => b.ConvertedJobCard)
            .Include(b => b.Services)
                .ThenInclude(s => s.WorkshopService)
            .Where(b => b.BranchId == branchId && !b.IsDeleted);

        if (date.HasValue)
        {
            var d = DateTime.SpecifyKind(date.Value.Date, DateTimeKind.Utc);
            query = query.Where(b => b.BookingDate.Date == d);
        }
        else
        {
            if (fromDate.HasValue)
            {
                var f = DateTime.SpecifyKind(fromDate.Value.Date, DateTimeKind.Utc);
                query = query.Where(b => b.BookingDate.Date >= f);
            }
            if (toDate.HasValue)
            {
                var t = DateTime.SpecifyKind(toDate.Value.Date, DateTimeKind.Utc);
                query = query.Where(b => b.BookingDate.Date <= t);
            }
        }

        if (bayId.HasValue)
            query = query.Where(b => b.BayId == bayId.Value);

        if (technicianId.HasValue)
            query = query.Where(b => b.TechnicianEmployeeId == technicianId.Value);

        if (status.HasValue)
            query = query.Where(b => b.Status == status.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(b =>
                (b.BookingNumber != null && b.BookingNumber.ToLower().Contains(s)) ||
                (b.Client != null && (b.Client.Name.ToLower().Contains(s) || b.Client.Phone.Contains(s))) ||
                (b.Vehicle != null && b.Vehicle.PlateNumber.ToLower().Contains(s)));
        }

        var entities = await query
            .OrderBy(b => b.BookingDate)
            .ThenBy(b => b.StartTime)
            .ToListAsync();

        var list = entities.Select(MapToDto).ToList();

        return Ok(new ListOfObjectsResponseModel<BookingDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب الحجوزات بنجاح",
            Objects = list
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById([FromRoute] int id)
    {
        var branchId = GetUserBranchId();
        var booking = await _context.Bookings
            .Include(b => b.Client)
            .Include(b => b.Vehicle)
                .ThenInclude(v => v.BrandLookup)
            .Include(b => b.Bay)
            .Include(b => b.Technician)
            .Include(b => b.ConvertedJobCard)
            .Include(b => b.Services)
                .ThenInclude(s => s.WorkshopService)
            .FirstOrDefaultAsync(b => b.Id == id && b.BranchId == branchId && !b.IsDeleted);

        if (booking == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحجز غير موجود." });

        return Ok(new SingleObjectResponseModel<BookingDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات الحجز بنجاح",
            SingleObject = MapToDto(booking)
        });
    }

    /// <summary>
    /// Soft-deletes a reservation so it no longer appears in calendar results.
    /// </summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete([FromRoute] int id, CancellationToken cancellationToken)
    {
        var branchId = GetUserBranchId();
        var booking = await _context.Bookings
            .FirstOrDefaultAsync(
                item => item.Id == id && item.BranchId == branchId && !item.IsDeleted,
                cancellationToken);

        if (booking == null)
        {
            return NotFound(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "الحجز غير موجود."
            });
        }

        var now = DateTime.UtcNow;
        booking.IsDeleted = true;
        booking.DeleteDate = now;
        booking.DeleteUserCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";
        booking.LastUpdate = now;
        booking.UpdateUserCode = booking.DeleteUserCode;

        await _context.SaveChangesAsync(cancellationToken);

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "تم حذف الحجز من التقويم بنجاح."
        });
    }

    // ==========================================
    // 3. Create Booking
    // ==========================================

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateBookingDto dto)
    {
        var branchId = GetUserBranchId();
        var userCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

        try
        {
            // 1. Resolve or Create Client
            int clientId;
            if (dto.ClientId.HasValue && dto.ClientId.Value > 0)
            {
                clientId = dto.ClientId.Value;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(dto.NewClientName) || string.IsNullOrWhiteSpace(dto.NewClientPhone))
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = "بيانات العميل مطلوبة (اسم العميل ورقم هاتفه)."
                    });
                }

                var phone = dto.NewClientPhone.Trim();
                var existingClient = await _context.Clients
                    .FirstOrDefaultAsync(c => c.BranchId == branchId && !c.IsDeleted && c.Phone == phone);

                if (existingClient != null)
                {
                    clientId = existingClient.Id;
                }
                else
                {
                    var newClient = new Client
                    {
                        Name = dto.NewClientName.Trim(),
                        Phone = phone,
                        Type = ClientType.Individual,
                        BranchId = branchId,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    };
                    await _context.Clients.AddAsync(newClient);
                    await _context.SaveChangesAsync();
                    clientId = newClient.Id;
                }
            }

            if (clientId <= 0)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "يرجى تحديد العميل أو إدخال بيانات العميل الجديد بشكل صحيح."
                });
            }

            // 2. Resolve or Create Vehicle
            int? vehicleId = dto.VehicleId;
            if (!vehicleId.HasValue && !string.IsNullOrWhiteSpace(dto.NewVehiclePlate))
            {
                var plate = dto.NewVehiclePlate.Trim().ToUpper();
                var existingVehicle = await _context.Vehicles
                    .FirstOrDefaultAsync(v => v.BranchId == branchId && !v.IsDeleted && v.PlateNumber == plate);

                if (existingVehicle != null)
                {
                    vehicleId = existingVehicle.Id;
                }
                else
                {
                    var newVehicle = new Vehicle
                    {
                        ClientId = clientId,
                        PlateNumber = plate,
                        NormalizedPlate = HistoricalCashbookParser.NormalizePlate(plate),
                        Brand = !string.IsNullOrWhiteSpace(dto.NewVehicleModel) ? dto.NewVehicleModel.Trim().Split(' ')[0] : "غير محدد",
                        Model = dto.NewVehicleModel?.Trim() ?? "",
                        Color = "",
                        FuelType = "بنزين",
                        CurrentMileage = dto.Odometer.HasValue && dto.Odometer.Value > 0 ? dto.Odometer.Value : null,
                        BranchId = branchId,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    };
                    await _context.Vehicles.AddAsync(newVehicle);
                    await _context.SaveChangesAsync();
                    vehicleId = newVehicle.Id;
                }
            }

            if (vehicleId.HasValue && vehicleId.Value > 0 && dto.Odometer.HasValue && dto.Odometer.Value > 0)
            {
                var targetVehicle = await _context.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId.Value && v.BranchId == branchId && !v.IsDeleted);
                if (targetVehicle != null)
                {
                    if (targetVehicle.CurrentMileage.HasValue && dto.Odometer.Value < targetVehicle.CurrentMileage.Value && !dto.ConfirmLowerMileage)
                    {
                        return BadRequest(new SingleObjectResponseModel
                        {
                            IsDone = false,
                            ReturnMessage = $"تنبيه: قراءة العداد المدخلة ({dto.Odometer.Value:N0} كم) أقل من آخر قراءة مسجلة للسيارة ({targetVehicle.CurrentMileage.Value:N0} كم). يرجى التأكيد للمتابعة."
                        });
                    }
                    targetVehicle.CurrentMileage = Math.Max(targetVehicle.CurrentMileage ?? 0, dto.Odometer.Value);
                    targetVehicle.LastUpdate = DateTime.UtcNow;
                }
            }

            // 3. Resolve Bay (Auto-fallback to first active bay if not specified or 0)
            int bayId = dto.BayId;
            if (bayId <= 0)
            {
                var defaultBay = await _context.Bays.FirstOrDefaultAsync(b => b.BranchId == branchId && b.IsActive && !b.IsDeleted);
                if (defaultBay != null)
                {
                    bayId = defaultBay.Id;
                }
                else
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = "يرجى تحديد الرافعة أو منطقة الصيانة أولاً."
                    });
                }
            }

            // 4. Time Calculations & Conflict Check
            var dateUtc = DateTime.SpecifyKind(dto.BookingDate.Date, DateTimeKind.Utc);
            if (!TimeSpan.TryParse(dto.StartTime, out var startTime))
                startTime = new TimeSpan(9, 0, 0);

            var duration = dto.DurationMinutes > 0 ? dto.DurationMinutes : 60;
            var endTime = startTime.Add(TimeSpan.FromMinutes(duration));

            if (!dto.AllowOverride)
            {
                var conflict = await _context.Bookings.AnyAsync(b => b.BranchId == branchId && !b.IsDeleted &&
                    b.BookingDate.Date == dateUtc &&
                    b.BayId == bayId &&
                    b.Status != BookingStatus.Cancelled &&
                    startTime < b.EndTime && endTime > b.StartTime);

                if (conflict)
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = "يوجد تعارض في الموعد! الرافعة محجوزة بالفعل في هذا التوقيت. يمكنك تأكيد الحجز بخيار تجاوز التعارض (Manager Override)."
                    });
                }
            }

            // 5. Generate Booking Number
            var prefix = $"BKG-{DateTime.UtcNow:yyMM}";
            var existingBookings = await _context.Bookings
                .IgnoreQueryFilters()
                .Where(b => b.BookingNumber.StartsWith(prefix))
                .Select(b => b.BookingNumber)
                .ToListAsync();

            int seq = 0;
            foreach (var bn in existingBookings)
            {
                var parts = bn.Split('-');
                if (parts.Length >= 3 && int.TryParse(parts[2], out int num))
                {
                    if (num > seq) seq = num;
                }
            }
            var bookingNumber = $"{prefix}-{(seq + 1):D4}";
            while (await _context.Bookings.IgnoreQueryFilters().AnyAsync(b => b.BookingNumber == bookingNumber))
            {
                seq++;
                bookingNumber = $"{prefix}-{(seq + 1):D4}";
            }

            var proposedTechnicians = dto.TechnicianEmployeeId.HasValue ? new List<int> { dto.TechnicianEmployeeId.Value } : new List<int>();
            var unavailableTechnician = await _context.EmployeeAttendances
                .Where(a => a.BranchId == branchId && proposedTechnicians.Contains(a.EmployeeId) && !a.IsDeleted && a.AttendanceDate.Date == dateUtc.Date &&
                            (a.Status == AttendanceStatus.Absent || a.Status == AttendanceStatus.OnLeave || a.Status == AttendanceStatus.PaidLeave || a.Status == AttendanceStatus.UnpaidLeave))
                .Select(a => a.Employee!.Name).FirstOrDefaultAsync();
            if (unavailableTechnician != null)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"لا يمكن حجز الفني {unavailableTechnician} في هذا اليوم لأنه مسجل غائباً أو في إجازة. اختر فنيًا آخر." });

            var booking = new Booking
            {
                BookingNumber = bookingNumber,
                ClientId = clientId,
                VehicleId = vehicleId,
                BayId = bayId,
                TechnicianEmployeeId = dto.TechnicianEmployeeId > 0 ? dto.TechnicianEmployeeId : null,
                BookingDate = dateUtc,
                StartTime = startTime,
                EndTime = endTime,
                DurationMinutes = duration,
                Status = BookingStatus.Pending,
                Source = dto.Source,
                Notes = dto.Notes,
                CustomerNotes = dto.CustomerNotes,
                BranchId = branchId,
                InsertDate = DateTime.UtcNow,
                InsertUserCode = userCode
            };

            await _context.Bookings.AddAsync(booking);
            await _context.SaveChangesAsync();

            // 6. Add Services
            if (dto.Services != null && dto.Services.Any())
            {
                var serviceEntities = new List<BookingService>();
                foreach (var s in dto.Services)
                {
                    var ws = await _context.WorkshopServices.FindAsync(s.WorkshopServiceId);
                    serviceEntities.Add(new BookingService
                    {
                        BookingId = booking.Id,
                        WorkshopServiceId = s.WorkshopServiceId,
                        EstimatedDurationMinutes = s.EstimatedDurationMinutes ?? ws?.EstimatedDurationMinutes ?? 30,
                        Price = s.Price ?? ws?.Price ?? 0,
                        BranchId = branchId,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    });
                }
                await _context.BookingServices.AddRangeAsync(serviceEntities);
                await _context.SaveChangesAsync();
            }

            // 7. Queue Outbox Event for Automation
            await _outboxService.QueueEventAsync("BookingCreated", new
            {
                BookingId = booking.Id,
                BookingNumber = booking.BookingNumber,
                ClientId = booking.ClientId,
                CustomerName = dto.NewClientName,
                CustomerPhone = dto.NewClientPhone,
                VehiclePlate = dto.NewVehiclePlate,
                BookingDate = booking.BookingDate.ToString("yyyy-MM-dd"),
                StartTime = booking.StartTime.ToString(@"hh\:mm"),
                DurationMinutes = booking.DurationMinutes
            }, branchId);

            return Ok(new SingleObjectResponseModel<BookingDto>
            {
                IsDone = true,
                ReturnMessage = $"تم تسجيل الحجز بنجاح برقم {booking.BookingNumber}",
                SingleObject = MapToDto(booking)
            });
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر حفظ بيانات الحجز بقاعدة البيانات: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء تسجيل الحجز: {ex.Message}"
            });
        }
    }

    // ==========================================
    // 4. Update Status (Arrived, InProgress, Cancelled, etc.)
    // ==========================================

    [HttpPut("{id}/status")]
    public async Task<IActionResult> UpdateStatus([FromRoute] int id, [FromBody] UpdateBookingStatusDto dto)
    {
        var branchId = GetUserBranchId();
        try
        {
            var booking = await _context.Bookings
                .FirstOrDefaultAsync(b => b.Id == id && b.BranchId == branchId && !b.IsDeleted);

            if (booking == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحجز غير موجود." });

            booking.Status = dto.Status;
            if (!string.IsNullOrEmpty(dto.Notes))
                booking.Notes = (booking.Notes ?? "") + $" [{DateTime.UtcNow:dd/MM}: {dto.Notes}]";

            booking.LastUpdate = DateTime.UtcNow;
            booking.UpdateUserCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

            await _context.SaveChangesAsync();

            // Queue Outbox Event
            var eventType = dto.Status switch
            {
                BookingStatus.Confirmed => "BookingConfirmed",
                BookingStatus.Cancelled => "BookingCancelled",
                _ => "BookingStatusChanged"
            };
            await _outboxService.QueueEventAsync(eventType, new
            {
                BookingId = booking.Id,
                BookingNumber = booking.BookingNumber,
                NewStatus = (int)dto.Status,
                StatusName = GetStatusName(dto.Status)
            }, branchId);

            return Ok(new SingleObjectResponseModel
            {
                IsDone = true,
                ReturnMessage = $"تم تحديث حالة الحجز إلى '{GetStatusName(dto.Status)}' بنجاح."
            });
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر تحديث حالة الحجز بقاعدة البيانات: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء تحديث حالة الحجز: {ex.Message}"
            });
        }
    }

    // ==========================================
    // 5. One-Click Convert to Job Card
    // ==========================================

    [HttpPost("{id}/convert-to-job")]
    public async Task<IActionResult> ConvertToJob([FromRoute] int id)
    {
        var branchId = GetUserBranchId();
        var postingGate = await _operations.CheckPostingGateAsync(branchId, requiresDrawer: true, HttpContext.RequestAborted);
        if (postingGate != null)
            return Conflict(new { code = postingGate.Code, message = postingGate.Message, redirectTo = postingGate.RedirectTo });
        var (businessDateUtc, _, _, _) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId, HttpContext.RequestAborted);
        var userCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

        var booking = await _context.Bookings
            .Include(b => b.Client)
            .Include(b => b.Vehicle)
            .Include(b => b.Technician)
            .Include(b => b.Services)
                .ThenInclude(s => s.WorkshopService)
            .FirstOrDefaultAsync(b => b.Id == id && b.BranchId == branchId && !b.IsDeleted);

        if (booking == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الحجز غير موجود." });

        if (booking.ConvertedJobCardId.HasValue)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تم تحويل هذا الحجز مسبقاً إلى أمر الشغل رقم {booking.ConvertedJobCard?.JobNumber ?? booking.ConvertedJobCardId.ToString()}."
            });
        }

        // Job numbers are unique within the active branch, so each tenant can
        // maintain its own independent invoice sequence.
        var prefix = $"JOB-{DateTime.UtcNow:yyMM}";
        var existingJobs = await _context.JobCards
            .IgnoreQueryFilters()
            .Where(j => j.BranchId == branchId && j.JobNumber.StartsWith(prefix))
            .Select(j => j.JobNumber)
            .ToListAsync();

        int maxSeq = 0;
        foreach (var jn in existingJobs)
        {
            var parts = jn.Split('-');
            if (parts.Length >= 3 && int.TryParse(parts[2], out int num))
            {
                if (num > maxSeq) maxSeq = num;
            }
        }
        var jobNumber = $"{prefix}-{(maxSeq + 1):D4}";
        while (await _context.JobCards.IgnoreQueryFilters().AnyAsync(j => j.BranchId == branchId && j.JobNumber == jobNumber))
        {
            maxSeq++;
            jobNumber = $"{prefix}-{(maxSeq + 1):D4}";
        }

        var vehiclePlate = booking.Vehicle?.PlateNumber ?? booking.Client?.CarPlate ?? "غير محدد";
        var vehicleModel = booking.Vehicle?.Model ?? booking.Client?.CarModel ?? "";

        int? validClientId = null;
        if (booking.ClientId > 0 && await _context.Clients.AnyAsync(c => c.Id == booking.ClientId))
        {
            validClientId = booking.ClientId;
        }

        int? validVehicleId = null;
        if (booking.VehicleId.HasValue && booking.VehicleId.Value > 0 && await _context.Vehicles.AnyAsync(v => v.Id == booking.VehicleId.Value))
        {
            validVehicleId = booking.VehicleId.Value;
        }

        var jobCard = new JobCard
        {
            JobNumber = jobNumber,
            BookingId = booking.Id,
            BusinessDate = businessDateUtc,
            ClientId = validClientId,
            CustomerName = booking.Client?.Name ?? "عميل حجز",
            CustomerPhone = booking.Client?.Phone ?? "",
            CarPlate = vehiclePlate,
            CarModel = vehicleModel,
            VehicleId = validVehicleId,
            Status = JobCardStatus.Open,
            BranchId = branchId,
            SubTotal = 0,
            Discount = 0,
            Tax = 0,
            TotalAmount = 0,
            PaidAmount = 0,
            RemainingBalance = 0,
            InsertDate = DateTime.UtcNow,
            InsertUserCode = userCode,
            UserName = userCode
        };

        try
        {
            await _context.JobCards.AddAsync(jobCard);
            await _context.SaveChangesAsync();

            // Copy services
            decimal totalServices = 0;
            if (booking.Services != null && booking.Services.Any())
            {
                var jobServices = booking.Services.Select(s => new JobCardService
                {
                    JobCardId = jobCard.Id,
                    WorkshopServiceId = s.WorkshopServiceId,
                    ServiceName = s.WorkshopService?.Name ?? "خدمة صيانة",
                    Category = "صيانة",
                    Price = s.Price,
                    Notes = booking.Technician != null ? $"الفني المكلف: {booking.Technician.Name}" : null,
                    BranchId = branchId,
                    InsertDate = DateTime.UtcNow,
                    InsertUserCode = userCode
                }).ToList();

                await _context.JobCardServices.AddRangeAsync(jobServices);
                totalServices = jobServices.Sum(s => s.Price);
            }

            jobCard.TotalAmount = totalServices;
            jobCard.RemainingBalance = totalServices;

            // Update booking state
            booking.ConvertedJobCardId = jobCard.Id;
            booking.Status = BookingStatus.InProgress;
            booking.LastUpdate = DateTime.UtcNow;
            booking.UpdateUserCode = userCode;

            await _context.SaveChangesAsync();

            if (validClientId.HasValue && validClientId.Value > 0)
            {
                await ClientsController.RecalculateClientBalanceInternalAsync(_context, validClientId.Value, branchId);
            }
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر فتح أمر الشغل: {innerMsg}"
            });
        }

        // Queue Outbox Event
        await _outboxService.QueueEventAsync("BookingConvertedToJob", new
        {
            BookingId = booking.Id,
            BookingNumber = booking.BookingNumber,
            JobCardId = jobCard.Id,
            JobNumber = jobCard.JobNumber
        }, branchId);

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = $"تم تحويل الحجز بنجاح إلى أمر شغل رقم {jobCard.JobNumber}",
            SingleObject = new
            {
                JobId = jobCard.Id,
                JobNumber = jobCard.JobNumber,
                BookingId = booking.Id,
                ClientId = validClientId,
                CustomerName = jobCard.CustomerName,
                CustomerPhone = jobCard.CustomerPhone,
                PlateNumber = jobCard.CarPlate,
                Brand = booking.Vehicle?.Brand,
                Model = booking.Vehicle?.Model ?? jobCard.CarModel,
                Year = booking.Vehicle?.Year,
                Color = booking.Vehicle?.Color,
                Odometer = jobCard.Odometer,
                Notes = jobCard.Notes
            }
        });
    }

    [HttpPost("instant-walkin")]
    public async Task<IActionResult> CreateInstantWalkIn([FromBody] InstantWalkInRequestDto dto)
    {
        var branchId = GetUserBranchId();
        var postingGate = await _operations.CheckPostingGateAsync(branchId, requiresDrawer: true, HttpContext.RequestAborted);
        if (postingGate != null)
            return Conflict(new { code = postingGate.Code, message = postingGate.Message, redirectTo = postingGate.RedirectTo });
        var (businessDateUtc, _, _, _) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId, HttpContext.RequestAborted);
        var userCode = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "Admin";

        if (string.IsNullOrWhiteSpace(dto.CustomerName) || string.IsNullOrWhiteSpace(dto.CarPlate))
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "اسم العميل ورقم اللوحة مطلوبان للحجز الفوري."
            });
        }

        try
        {
            // 1. Bay selection or fallback
            int bayId = dto.BayId ?? 0;
            if (bayId <= 0)
            {
                var defaultBay = await _context.Bays
                    .FirstOrDefaultAsync(b => b.BranchId == branchId && !b.IsDeleted && b.IsActive)
                    ?? await _context.Bays.FirstOrDefaultAsync(b => b.BranchId == branchId && !b.IsDeleted);
                if (defaultBay == null)
                {
                    defaultBay = new Bay
                    {
                        Name = "منطقة الصيانة الرئيسية (1)",
                        BranchId = branchId,
                        IsActive = true
                    };
                    await _context.Bays.AddAsync(defaultBay);
                    await _context.SaveChangesAsync();
                }
                bayId = defaultBay.Id;
            }

            // 2. Resolve or Create Client
            int clientId = dto.ClientId ?? 0;
            if (clientId > 0)
            {
                var exists = await _context.Clients.AnyAsync(c => c.Id == clientId && c.BranchId == branchId && !c.IsDeleted);
                if (!exists) clientId = 0;
            }

            if (clientId <= 0)
            {
                var phone = dto.CustomerPhone?.Trim() ?? "";
                Client? existingClient = null;
                if (!string.IsNullOrWhiteSpace(phone))
                {
                    existingClient = await _context.Clients
                        .FirstOrDefaultAsync(c => c.BranchId == branchId && !c.IsDeleted && c.Phone == phone);
                }
                if (existingClient != null)
                {
                    clientId = existingClient.Id;
                }
                else
                {
                    var clientName = dto.CustomerName.Trim();
                    if (clientName.Length > 150) clientName = clientName.Substring(0, 150);

                    var newClient = new Client
                    {
                        Name = clientName,
                        Phone = !string.IsNullOrWhiteSpace(phone) ? (phone.Length > 50 ? phone.Substring(0, 50) : phone) : "0000000000",
                        Type = ClientType.Individual,
                        BranchId = branchId,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    };
                    await _context.Clients.AddAsync(newClient);
                    await _context.SaveChangesAsync();
                    clientId = newClient.Id;
                }
            }

            // 3. Resolve or Create Vehicle
            int? vehicleId = dto.VehicleId > 0 ? dto.VehicleId : null;
            if (vehicleId.HasValue && vehicleId.Value > 0)
            {
                var exists = await _context.Vehicles.AnyAsync(v => v.Id == vehicleId.Value && v.BranchId == branchId && !v.IsDeleted);
                if (!exists) vehicleId = null;
            }

            if (!vehicleId.HasValue && !string.IsNullOrWhiteSpace(dto.CarPlate))
            {
                var plate = dto.CarPlate.Trim().ToUpper();
                if (plate.Length > 50) plate = plate.Substring(0, 50);

                var existingVehicle = await _context.Vehicles
                    .FirstOrDefaultAsync(v => v.BranchId == branchId && !v.IsDeleted && v.PlateNumber == plate);
                if (existingVehicle != null)
                {
                    vehicleId = existingVehicle.Id;
                    if (dto.Odometer.HasValue && dto.Odometer.Value > 0)
                    {
                        if (existingVehicle.CurrentMileage.HasValue && dto.Odometer.Value < existingVehicle.CurrentMileage.Value && !dto.ConfirmLowerMileage)
                        {
                            return BadRequest(new SingleObjectResponseModel
                            {
                                IsDone = false,
                                ReturnMessage = $"تنبيه: قراءة العداد المدخلة ({dto.Odometer.Value:N0} كم) أقل من آخر قراءة مسجلة للسيارة ({existingVehicle.CurrentMileage.Value:N0} كم). يرجى التأكيد للمتابعة."
                            });
                        }
                        existingVehicle.CurrentMileage = Math.Max(existingVehicle.CurrentMileage ?? 0, dto.Odometer.Value);
                        existingVehicle.LastUpdate = DateTime.UtcNow;
                    }
                }
                else
                {
                    var modelStr = dto.CarModel?.Trim() ?? "";
                    if (modelStr.Length > 100) modelStr = modelStr.Substring(0, 100);

                    var brandStr = !string.IsNullOrWhiteSpace(dto.CarModel) ? dto.CarModel.Trim().Split(' ')[0] : "غير محدد";
                    if (brandStr.Length > 100) brandStr = brandStr.Substring(0, 100);

                    var newVehicle = new Vehicle
                    {
                        ClientId = clientId > 0 ? clientId : null,
                        PlateNumber = plate,
                        NormalizedPlate = HistoricalCashbookParser.NormalizePlate(plate),
                        Brand = brandStr,
                        Model = modelStr,
                        Color = "",
                        FuelType = "بنزين",
                        CurrentMileage = dto.Odometer,
                        BranchId = branchId,
                        InsertDate = DateTime.UtcNow,
                        InsertUserCode = userCode
                    };
                    await _context.Vehicles.AddAsync(newVehicle);
                    await _context.SaveChangesAsync();
                    vehicleId = newVehicle.Id;
                }
            }

            // 4. Generate Booking Number: BK-YYMM-XXXX
            var bkPrefix = $"BK-{DateTime.UtcNow:yyMM}";
            var existingBk = await _context.Bookings
                .IgnoreQueryFilters()
                .Where(b => b.BookingNumber.StartsWith(bkPrefix))
                .Select(b => b.BookingNumber)
                .ToListAsync();
            int maxBkSeq = 0;
            foreach (var bn in existingBk)
            {
                var parts = bn.Split('-');
                if (parts.Length >= 3 && int.TryParse(parts[2], out int num) && num > maxBkSeq) maxBkSeq = num;
            }
            var bookingNumber = $"{bkPrefix}-{(maxBkSeq + 1):D4}";

            if (dto.TechnicianId.HasValue)
            {
                var unavailableToday = await _context.EmployeeAttendances.AnyAsync(a => a.BranchId == branchId && a.EmployeeId == dto.TechnicianId.Value &&
                    !a.IsDeleted && a.AttendanceDate.Date == DateTime.UtcNow.Date && (a.Status == AttendanceStatus.Absent || a.Status == AttendanceStatus.OnLeave || a.Status == AttendanceStatus.PaidLeave || a.Status == AttendanceStatus.UnpaidLeave));
                if (unavailableToday)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن تعيين هذا الفني؛ فهو مسجل غائباً أو في إجازة اليوم." });
            }

            // 5. Create Booking (WalkIn, InProgress)
            var nowTime = DateTime.UtcNow.TimeOfDay;
            var booking = new Booking
            {
                BookingNumber = bookingNumber,
                BranchId = branchId,
                ClientId = clientId,
                VehicleId = vehicleId,
                BayId = bayId,
                TechnicianEmployeeId = dto.TechnicianId > 0 ? dto.TechnicianId.Value : null,
                BookingDate = DateTime.UtcNow.Date,
                StartTime = nowTime,
                EndTime = nowTime.Add(TimeSpan.FromMinutes(60)),
                DurationMinutes = 60,
                Source = BookingSource.WalkIn,
                Status = BookingStatus.InProgress,
                Notes = dto.Notes,
                InsertDate = DateTime.UtcNow,
                InsertUserCode = userCode
            };

            await _context.Bookings.AddAsync(booking);
            await _context.SaveChangesAsync();

            // 6. Add Services to Booking if any
            decimal totalServices = 0;
            if (dto.ServiceIds != null && dto.ServiceIds.Any())
            {
                var servicesDb = await _context.WorkshopServices
                    .Where(s => dto.ServiceIds.Contains(s.Id) && !s.IsDeleted)
                    .ToListAsync();

                var bServices = servicesDb.Select(s => new BookingService
                {
                    BookingId = booking.Id,
                    WorkshopServiceId = s.Id,
                    Price = s.Price,
                    InsertDate = DateTime.UtcNow
                }).ToList();

                await _context.BookingServices.AddRangeAsync(bServices);
                totalServices = bServices.Sum(s => s.Price);
                await _context.SaveChangesAsync();
            }

            // 7. Generate JobCard Number: JOB-YYMM-XXXX
            var jobPrefix = $"JOB-{DateTime.UtcNow:yyMM}";
            var existingJobs = await _context.JobCards
                .IgnoreQueryFilters()
                .Where(j => j.BranchId == branchId && j.JobNumber.StartsWith(jobPrefix))
                .Select(j => j.JobNumber)
                .ToListAsync();
            int maxJobSeq = 0;
            foreach (var jn in existingJobs)
            {
                var parts = jn.Split('-');
                if (parts.Length >= 3 && int.TryParse(parts[2], out int num) && num > maxJobSeq) maxJobSeq = num;
            }
            var jobNumber = $"{jobPrefix}-{(maxJobSeq + 1):D4}";

            var jobCard = new JobCard
            {
                JobNumber = jobNumber,
                BusinessDate = businessDateUtc,
                BookingId = booking.Id,
                ClientId = booking.ClientId > 0 ? booking.ClientId : null,
                VehicleId = booking.VehicleId,
                CustomerName = dto.CustomerName.Trim(),
                CustomerPhone = dto.CustomerPhone?.Trim() ?? "",
                CarPlate = dto.CarPlate.Trim(),
                CarModel = dto.CarModel?.Trim() ?? "",
                Odometer = dto.Odometer,
                Status = JobCardStatus.Open,
                BranchId = branchId,
                SubTotal = totalServices,
                Discount = 0,
                Tax = 0,
                TotalAmount = totalServices,
                PaidAmount = 0,
                RemainingBalance = totalServices,
                Notes = dto.Notes,
                InsertDate = DateTime.UtcNow,
                InsertUserCode = userCode,
                UserName = userCode
            };

            await _context.JobCards.AddAsync(jobCard);
            await _context.SaveChangesAsync();

            // Copy services to job
            if (dto.ServiceIds != null && dto.ServiceIds.Any())
            {
                var servicesDb = await _context.WorkshopServices
                    .Where(s => dto.ServiceIds.Contains(s.Id) && !s.IsDeleted)
                    .ToListAsync();

                var jobServices = servicesDb.Select(s => new JobCardService
                {
                    JobCardId = jobCard.Id,
                    WorkshopServiceId = s.Id,
                    ServiceName = s.Name,
                    Category = "صيانة",
                    Price = s.Price,
                    BranchId = branchId,
                    InsertDate = DateTime.UtcNow,
                    InsertUserCode = userCode
                }).ToList();

                await _context.JobCardServices.AddRangeAsync(jobServices);
                await _context.SaveChangesAsync();
            }

            booking.ConvertedJobCardId = jobCard.Id;
            await _context.SaveChangesAsync();

            if (booking.ClientId > 0)
            {
                await ClientsController.RecalculateClientBalanceInternalAsync(_context, booking.ClientId, branchId);
            }

            return Ok(new SingleObjectResponseModel<object>
            {
                IsDone = true,
                ReturnMessage = $"تم تسجيل الحضور وبدء أمر الشغل رقم {jobCard.JobNumber} بنجاح",
                SingleObject = new
                {
                    JobId = jobCard.Id,
                    JobNumber = jobCard.JobNumber,
                    BookingId = booking.Id,
                    BookingNumber = booking.BookingNumber
                }
            });
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر إتمام الحجز الفوري في قاعدة البيانات: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء معالجة الحجز الفوري: {ex.Message}"
            });
        }
    }

    // ==========================================
    // 6. Today's Board
    // ==========================================

    [HttpGet("todays-board")]
    public async Task<IActionResult> GetTodaysBoard()
    {
        var branchId = GetUserBranchId();
        var today = DateTime.UtcNow.Date;

        var bookings = await _context.Bookings
            .Include(b => b.Client)
            .Include(b => b.Vehicle)
                .ThenInclude(v => v.BrandLookup)
            .Include(b => b.Bay)
            .Include(b => b.Technician)
            .Include(b => b.ConvertedJobCard)
            .Include(b => b.Services)
                .ThenInclude(s => s.WorkshopService)
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.BookingDate.Date == today)
            .OrderBy(b => b.StartTime)
            .ToListAsync();

        var list = bookings.Select(MapToDto).ToList();

        var summary = new
        {
            TotalToday = list.Count,
            PendingCount = list.Count(b => b.Status == BookingStatus.Pending),
            ConfirmedCount = list.Count(b => b.Status == BookingStatus.Confirmed),
            ArrivedCount = list.Count(b => b.Status == BookingStatus.Arrived),
            InProgressCount = list.Count(b => b.Status == BookingStatus.InProgress),
            CompletedCount = list.Count(b => b.Status == BookingStatus.Completed),
            Bookings = list
        };

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم جلب لوحة حجوزات اليوم بنجاح",
            SingleObject = summary
        });
    }

    // ==========================================
    // 7. Capacity Indicator (Next 7 Days)
    // ==========================================

    [HttpGet("capacity-indicator")]
    public async Task<IActionResult> GetCapacityIndicator()
    {
        var branchId = GetUserBranchId();
        var startDate = DateTime.UtcNow.Date;
        var endDate = startDate.AddDays(7);

        var activeBaysCount = await _context.Bays
            .CountAsync(b => b.BranchId == branchId && !b.IsDeleted && b.IsActive);

        if (activeBaysCount == 0) activeBaysCount = 1;

        var workingConfigs = await _context.WorkingHoursConfigs
            .Where(w => w.BranchId == branchId && !w.IsDeleted)
            .ToDictionaryAsync(w => w.DayOfWeek);

        var bookings = await _context.Bookings
            .Where(b => b.BranchId == branchId && !b.IsDeleted &&
                b.BookingDate.Date >= startDate && b.BookingDate.Date < endDate &&
                b.Status != BookingStatus.Cancelled)
            .ToListAsync();

        var days = new List<CalendarOverviewDto>();

        for (int i = 0; i < 7; i++)
        {
            var day = startDate.AddDays(i);
            var dayBookings = bookings.Where(b => b.BookingDate.Date == day).ToList();

            int dayOfWeek = (int)day.DayOfWeek;
            double openHours = 12; // default 09:00 - 21:00
            if (workingConfigs.TryGetValue(dayOfWeek, out var cfg))
            {
                if (!cfg.IsWorkingDay)
                    openHours = 0;
                else
                    openHours = (cfg.CloseTime - cfg.OpenTime).TotalHours;
            }

            double totalCapacityHours = activeBaysCount * openHours;
            double bookedMinutes = dayBookings.Sum(b => b.DurationMinutes);
            double bookedHours = bookedMinutes / 60.0;

            double capacityPct = totalCapacityHours > 0
                ? Math.Min(100.0, Math.Round((bookedHours / totalCapacityHours) * 100, 1))
                : 0;

            days.Add(new CalendarOverviewDto
            {
                Date = day,
                TotalBookings = dayBookings.Count,
                ConfirmedCount = dayBookings.Count(b => b.Status == BookingStatus.Confirmed),
                ArrivedCount = dayBookings.Count(b => b.Status == BookingStatus.Arrived),
                InProgressCount = dayBookings.Count(b => b.Status == BookingStatus.InProgress),
                CompletedCount = dayBookings.Count(b => b.Status == BookingStatus.Completed),
                CancelledCount = dayBookings.Count(b => b.Status == BookingStatus.Cancelled),
                NoShowCount = dayBookings.Count(b => b.Status == BookingStatus.NoShow),
                CapacityPercentage = capacityPct
            });
        }

        return Ok(new ListOfObjectsResponseModel<CalendarOverviewDto>
        {
            IsDone = true,
            ReturnMessage = "تم حساب مؤشر سعة الحجوزات بنجاح",
            Objects = days
        });
    }

    // ==========================================
    // Helper Mappers
    // ==========================================

    private BookingDto MapToDto(Booking b)
    {
        var normPhone = _whatsAppService.NormalizePhone(b.Client?.Phone ?? "");
        var plate = b.Vehicle?.PlateNumber ?? b.Client?.CarPlate ?? "بدون لوحة";
        var carModel = b.Vehicle?.Model ?? b.Client?.CarModel ?? "سيارتكم";
        var dateStr = b.BookingDate.ToString("yyyy/MM/dd");
        var timeStr = b.StartTime.ToString(@"hh\:mm");
        var reminderText = $"مرحباً بك أستاذ/ة {b.Client?.Name ?? "عميلنا العزيز"} 🚗\nتذكير بموعد حجز صيانة سيارتكم ({plate} - {carModel}).\n📅 التاريخ: {dateStr}\n⏰ الموعد: الساعة {timeStr}\nيسعدنا استقبالكم بالورشة!";
        var waUrl = string.IsNullOrWhiteSpace(normPhone) ? null : _whatsAppService.BuildWhatsAppUrl(normPhone, reminderText);

        return new BookingDto
        {
            Id = b.Id,
            BookingNumber = b.BookingNumber,
            ClientId = b.ClientId,
            ClientName = b.Client?.Name ?? "غير محدد",
            ClientPhone = b.Client?.Phone ?? "",
            VehicleId = b.VehicleId,
            PlateNumber = plate,
            VehicleBrand = b.Vehicle?.BrandLookup?.LabelAr ?? b.Vehicle?.Brand,
            VehicleModel = carModel,
            BayId = b.BayId,
            BayName = b.Bay?.Name ?? "الرافعة الرئيسية",
            TechnicianEmployeeId = b.TechnicianEmployeeId,
            TechnicianName = b.Technician?.Name,
            BookingDate = b.BookingDate,
            StartTime = b.StartTime.ToString(@"hh\:mm"),
            EndTime = b.EndTime.ToString(@"hh\:mm"),
            DurationMinutes = b.DurationMinutes,
            Status = b.Status,
            StatusName = GetStatusName(b.Status),
            Source = b.Source,
            SourceName = GetSourceName(b.Source),
            Notes = b.Notes,
            CustomerNotes = b.CustomerNotes,
            ConvertedJobCardId = b.ConvertedJobCardId,
            ConvertedJobCardNumber = b.ConvertedJobCard?.JobNumber,
            TotalEstimatedPrice = b.Services?.Sum(s => s.Price) ?? 0,
            ReminderSentAt = b.ReminderSentAt,
            WhatsAppReminderUrl = waUrl,
            Services = b.Services?.Select(s => new BookingServiceItemDto
            {
                Id = s.Id,
                WorkshopServiceId = s.WorkshopServiceId,
                ServiceName = s.WorkshopService?.Name ?? "خدمة ورشة",
                EstimatedDurationMinutes = s.EstimatedDurationMinutes,
                Price = s.Price
            }).ToList() ?? new List<BookingServiceItemDto>()
        };
    }

    private static string GetStatusName(BookingStatus status) => status switch
    {
        BookingStatus.Pending => "قيد التأكيد",
        BookingStatus.Confirmed => "مؤكد",
        BookingStatus.Arrived => "حضر للورشة",
        BookingStatus.InProgress => "قيد العمل",
        BookingStatus.Completed => "مكتمل",
        BookingStatus.Cancelled => "ملغي",
        BookingStatus.NoShow => "لم يحضر",
        _ => "أخرى"
    };

    private static string GetSourceName(BookingSource source) => source switch
    {
        BookingSource.Phone => "هاتفياً",
        BookingSource.WalkIn => "حضور مباشر",
        BookingSource.Online => "رابط الحجز",
        BookingSource.WhatsApp => "واتساب",
        _ => "أخرى"
    };
}
