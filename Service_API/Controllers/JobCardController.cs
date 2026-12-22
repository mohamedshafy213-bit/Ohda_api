using Contracts.DTOs.JobCard;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Service_API.Services;
using Contracts.Interfaces.Services;
using Service_API.Filters;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class JobCardController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly Contracts.Interfaces.Services.IInventoryAllocationService _allocationService;
    private readonly IWhatsAppService _whatsAppService;
    private readonly IBranchClock _clock;
    private readonly IAuditTrailService _auditTrail;
    private readonly IBranchOperationsService _operations;

    public JobCardController(
        RepositoryContext context, 
        Contracts.Interfaces.Services.IInventoryAllocationService allocationService,
        IWhatsAppService whatsAppService,
        IBranchClock? clock = null,
        IAuditTrailService? auditTrail = null,
        IBranchOperationsService? operations = null)
    {
        _context = context;
        _allocationService = allocationService;
        _whatsAppService = whatsAppService;
        _clock = clock ?? new BranchClock(context);
        _auditTrail = auditTrail ?? new AuditTrailService(context, _clock);
        _operations = operations ?? new BranchOperationsService(context, _clock, new MemoryCache(new MemoryCacheOptions()));
    }

    private int GetBranchId()
    {
        if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            return _context.CurrentBranchId.Value;
        var claim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        if (int.TryParse(claim, out var bId) && bId > 0)
            return bId;
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        return 1;
    }

    /// <summary>
    /// Creates the hidden walk-in booking for a job card opened directly (no appointment).
    /// Finds or creates the client by phone, and uses the first active chair (or creates one).
    /// </summary>
    private async Task<int> CreateWalkInBookingAsync(int branchId, JobCardCreateDto dto)
    {
        var name = dto.CustomerName.Trim();
        var phone = dto.CustomerPhone?.Trim() ?? "";

        Client? client = null;
        if (dto.ClientId.HasValue && dto.ClientId.Value > 0)
            client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == dto.ClientId.Value && c.BranchId == branchId && !c.IsDeleted);
        if (client == null && phone.Length > 0)
            client = await _context.Clients.FirstOrDefaultAsync(c => c.Phone == phone && c.BranchId == branchId && !c.IsDeleted);
        if (client == null)
        {
            client = new Client { BranchId = branchId, Name = name, Phone = phone, Type = ClientType.Individual, InsertDate = _clock.UtcNow };
            await _context.Clients.AddAsync(client);
            await _context.SaveChangesAsync();
        }
        dto.ClientId = client.Id;

        var bay = await _context.Bays.Where(b => b.BranchId == branchId && b.IsActive && !b.IsDeleted)
            .OrderBy(b => b.SortOrder).ThenBy(b => b.Id).FirstOrDefaultAsync();
        if (bay == null)
        {
            bay = new Bay { BranchId = branchId, Name = "كرسي 1", IsActive = true, SortOrder = 1, InsertDate = _clock.UtcNow };
            await _context.Bays.AddAsync(bay);
            await _context.SaveChangesAsync();
        }

        var localNow = await _clock.GetLocalNowAsync(branchId);
        var prefix = $"WALK-{localNow:yyMMdd}";
        var seq = await _context.Bookings.IgnoreQueryFilters().CountAsync(b => b.BookingNumber.StartsWith(prefix));
        var bookingNumber = $"{prefix}-{(seq + 1):D4}";
        while (await _context.Bookings.IgnoreQueryFilters().AnyAsync(b => b.BookingNumber == bookingNumber))
            bookingNumber = $"{prefix}-{(++seq + 1):D4}";

        var techId = dto.Services?.FirstOrDefault(s => s.TechnicianId.HasValue)?.TechnicianId;
        var booking = new Booking
        {
            BookingNumber = bookingNumber,
            BranchId = branchId,
            ClientId = client.Id,
            BayId = bay.Id,
            TechnicianEmployeeId = techId,
            BookingDate = DateTime.SpecifyKind(localNow.Date, DateTimeKind.Utc),
            StartTime = localNow.TimeOfDay,
            // keep within the same day: a "time" column cannot hold 24:00 or more
            EndTime = TimeSpan.FromMinutes(Math.Min(localNow.TimeOfDay.TotalMinutes + 30, 23 * 60 + 59)),
            DurationMinutes = 30,
            Source = BookingSource.WalkIn,
            Status = BookingStatus.InProgress,
            Notes = "زبون بدون حجز (Walk-in)",
            InsertDate = _clock.UtcNow
        };
        await _context.Bookings.AddAsync(booking);
        await _context.SaveChangesAsync();
        return booking.Id;
    }

    private async Task<string?> GetUnavailableTechnicianMessage(int branchId, DateTime date, List<int> employeeIds)
    {
        if (employeeIds.Count == 0) return null;
        var unavailableName = await _context.EmployeeAttendances
            .Where(a => a.BranchId == branchId && employeeIds.Contains(a.EmployeeId) && !a.IsDeleted && a.AttendanceDate.Date == date.Date &&
                        (a.Status == AttendanceStatus.Absent || a.Status == AttendanceStatus.OnLeave || a.Status == AttendanceStatus.PaidLeave || a.Status == AttendanceStatus.UnpaidLeave))
            .Select(a => a.Employee!.Name)
            .FirstOrDefaultAsync();
        return unavailableName == null ? null : $"لا يمكن إسناد العمل إلى الموظف {unavailableName} في هذا التاريخ لأنه مسجل غائباً أو في إجازة. اختر فنيًا آخر.";
    }

    private int? GetResolvedBranchId()
    {
        if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            return _context.CurrentBranchId.Value;

        var claim = User.FindFirst("branch_id")?.Value ??
                    User.FindFirst("BranchId")?.Value ??
                    User.FindFirst("branchId")?.Value;
        if (int.TryParse(claim, out var branchId) && branchId > 0)
            return branchId;

        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var header) &&
            int.TryParse(header, out branchId) &&
            branchId > 0)
            return branchId;

        return null;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] JobCardStatus? status = null)
    {
        var branchId = GetResolvedBranchId();
        if (!branchId.HasValue)
            return Forbid();

        var query = _context.JobCards
            .AsNoTracking()
            .Include(j => j.Services.Where(s => !s.IsDeleted))
            .Include(j => j.Products.Where(p => !p.IsDeleted))
            .Include(j => j.Payments.Where(p => !p.IsDeleted))
            .Where(j => j.BranchId == branchId.Value && !j.IsDeleted);

        if (status.HasValue)
        {
            query = query.Where(j => j.Status == status.Value);
        }

        var entities = await query
            .OrderByDescending(j => j.ClosedDate ?? j.InsertDate)
            .ToListAsync();

        var list = entities
            .Select(MapToDto)
            .ToList();

        return Ok(new ListOfObjectsResponseModel<JobCardDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب أوامر الشغل بنجاح",
            Objects = list
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById([FromRoute] int id)
    {
        var branchId = GetResolvedBranchId();
        if (!branchId.HasValue)
            return Forbid();

        var job = await _context.JobCards
            .AsNoTracking()
            .Include(j => j.Services.Where(s => !s.IsDeleted))
            .Include(j => j.Products.Where(p => !p.IsDeleted))
            .Include(j => j.Payments.Where(p => !p.IsDeleted))
            .FirstOrDefaultAsync(j => j.Id == id && j.BranchId == branchId.Value && !j.IsDeleted);

        if (job == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل غير موجود." });

        return Ok(new SingleObjectResponseModel<JobCardDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات أمر الشغل بنجاح",
            SingleObject = MapToDto(job)
        });
    }

    [HttpPut("{id}/customer-details")]
    [PostingGate]
    public async Task<IActionResult> UpdateCustomerDetails(
        [FromRoute] int id,
        [FromBody] JobCardCustomerDetailsUpdateDto dto)
    {
        var resolvedBranchId = GetResolvedBranchId();
        if (!resolvedBranchId.HasValue)
            return Forbid();
        var branchId = resolvedBranchId.Value;
        if (string.IsNullOrWhiteSpace(dto.CustomerName))
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "اسم العميل مطلوب."
            });
        }

        if (string.IsNullOrWhiteSpace(dto.Reason) ||
            dto.CustomerName.Trim().Length > 150 ||
            (dto.CustomerPhone?.Trim().Length ?? 0) > 50 ||
            (dto.CarPlate?.Trim().Length ?? 0) > 50 ||
            (dto.CarModel?.Trim().Length ?? 0) > 100 ||
            dto.Reason.Trim().Length > 500 ||
            dto.Odometer < 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "تحقق من بيانات العميل والسيارة وسبب التعديل؛ الحقول المطلوبة أو أطوالها غير صحيحة."
            });
        }

        var job = await _context.JobCards.FirstOrDefaultAsync(
            j => j.Id == id && j.BranchId == branchId && !j.IsDeleted);
        if (job == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الفاتورة غير موجودة." });

        if (await IsBackdatedDrawerForAnotherInvoiceDayAsync(job))
            return Conflict(new { code = "INVOICE_BUSINESS_DATE_MISMATCH", message = "لا يمكن تعديل فاتورة تخص يوم عمل مختلف أثناء فتح يومية سابقة. افتح يوم الفاتورة أولاً." });

        var before = new
        {
            job.CustomerName,
            job.CustomerPhone,
            job.CarPlate,
            job.CarModel,
            job.Odometer
        };

        job.CustomerName = dto.CustomerName.Trim();
        job.CustomerPhone = dto.CustomerPhone?.Trim() ?? string.Empty;
        job.CarPlate = dto.CarPlate?.Trim() ?? "";
        job.CarModel = dto.CarModel?.Trim() ?? string.Empty;
        job.Odometer = dto.Odometer;
        job.LastUpdate = _clock.UtcNow;

        _auditTrail.Record(
            branchId,
            "JobCard.CustomerDetailsEdited",
            dto.Reason.Trim(),
            before,
            new
            {
                job.CustomerName,
                job.CustomerPhone,
                job.CarPlate,
                job.CarModel,
                job.Odometer
            },
            null,
            User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            User.Identity?.Name,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        await _context.SaveChangesAsync();
        return Ok(new SingleObjectResponseModel<JobCardDto>
        {
            IsDone = true,
            ReturnMessage = "تم تعديل بيانات العميل الظاهرة في الفاتورة وتسجيل التعديل.",
            SingleObject = MapToDto(job)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] JobCardCreateDto dto)
    {
        var currentBranchId = GetBranchId();

        if (string.IsNullOrWhiteSpace(dto.CustomerName))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم العميل مطلوب." });

        try
        {
            // Salon walk-in: most customers arrive without an appointment. When no booking is
            // given, create a "walk-in" booking behind the scenes so every report that links
            // job cards to bookings keeps working.
            if (dto.BookingId <= 0)
            {
                var gate = await _operations.CheckPostingGateAsync(currentBranchId, requiresDrawer: true, cancellationToken: HttpContext.RequestAborted);
                if (gate != null)
                    return Conflict(new { code = gate.Code, message = gate.Message, redirectTo = gate.RedirectTo });

                dto.BookingId = await CreateWalkInBookingAsync(currentBranchId, dto);
            }

            var booking = await _context.Bookings.FirstOrDefaultAsync(
                b => b.Id == dto.BookingId && b.BranchId == currentBranchId && !b.IsDeleted);
        if (booking == null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "بيانات الحجز المرجعي غير موجودة في النظام."
            });
        }

        var alreadyLinked = await _context.JobCards.AnyAsync(j => j.BookingId == dto.BookingId && !j.IsDeleted);
        if (alreadyLinked || booking.ConvertedJobCardId.HasValue)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "هذا الحجز مرتبط مسبقاً بأمر شغل آخر."
            });
        }

        var assignedTechnicians = dto.Services?.Where(x => x.TechnicianId.HasValue).Select(x => x.TechnicianId!.Value).Distinct().ToList() ?? new();
        if (booking.TechnicianEmployeeId.HasValue) assignedTechnicians.Add(booking.TechnicianEmployeeId.Value);
        var unavailable = await GetUnavailableTechnicianMessage(currentBranchId, booking.BookingDate, assignedTechnicians);
        if (unavailable != null) return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = unavailable });

        var createGate = await _operations.CheckPostingGateAsync(currentBranchId, requiresDrawer: true, cancellationToken: HttpContext.RequestAborted);
        if (createGate != null)
            return Conflict(new { code = createGate.Code, message = createGate.Message, redirectTo = createGate.RedirectTo });

        var userName = User.Identity?.Name ?? "Admin";
        var (effectiveBusinessUtc, _, _, _) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(
            _context,
            _clock,
            currentBranchId,
            HttpContext.RequestAborted);
        long? userId = null;
        var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

        // Generate Job Number: JOB-YYMM-XXXX
        var localNow = await _clock.GetLocalNowAsync(booking.BranchId > 0 ? booking.BranchId : GetBranchId());
        var datePrefix = $"JOB-{localNow:yyMM}";
        var jobBranchId = booking.BranchId > 0 ? booking.BranchId : currentBranchId;
        var countThisMonth = await _context.JobCards.IgnoreQueryFilters()
            .CountAsync(j => j.BranchId == jobBranchId && j.JobNumber.StartsWith(datePrefix));
        var jobNumber = $"{datePrefix}-{(countThisMonth + 1):D4}";

        var job = new JobCard
        {
            BranchId = jobBranchId,
            BusinessDate = effectiveBusinessUtc,
            JobNumber = jobNumber,
            BookingId = booking.Id,
            ClientId = dto.ClientId,
            VehicleId = dto.VehicleId,
            CustomerName = dto.CustomerName.Trim(),
            CustomerPhone = dto.CustomerPhone?.Trim() ?? "",
            CarPlate = dto.CarPlate?.Trim() ?? "",
            CarModel = dto.CarModel?.Trim() ?? "",
            Odometer = dto.Odometer,
            Notes = dto.Notes,
            Status = JobCardStatus.Open,
            Discount = dto.Discount,
            Tax = dto.Tax,
            UserId = userId,
            UserName = userName,
            InsertDate = _clock.UtcNow
        };

        decimal subTotal = 0;

        // 1. Add Services (with TechnicianId & auto Commission)
        if (dto.Services != null && dto.Services.Any())
        {
            var techIds = dto.Services.Where(x => x.TechnicianId.HasValue).Select(x => x.TechnicianId!.Value)
                .Concat(booking.TechnicianEmployeeId.HasValue ? new[] { booking.TechnicianEmployeeId.Value } : Array.Empty<int>())
                .Distinct().ToList();
            var empRates = techIds.Any()
                ? await _context.Employees.Where(e => techIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.CommissionRate)
                : new Dictionary<int, decimal>();

            foreach (var s in dto.Services.Where(x => !string.IsNullOrWhiteSpace(x.ServiceName)))
            {
                int? techId = s.TechnicianId ?? booking.TechnicianEmployeeId;
                decimal comm = s.CommissionAmount ?? (techId.HasValue && empRates.TryGetValue(techId.Value, out var rate) ? Math.Round(s.Price * (rate / 100m), 2) : 0m);
                job.Services.Add(new JobCardService
                {
                    WorkshopServiceId = s.WorkshopServiceId,
                    ServiceName = s.ServiceName.Trim(),
                    Category = s.Category ?? "ميكانيكا",
                    Price = s.Price,
                    TechnicianId = techId,
                    CommissionAmount = comm,
                    Notes = s.Notes,
                    InsertDate = _clock.UtcNow
                });
                subTotal += s.Price;
            }
        }

        // 2. Add Products (supports both inventory-linked and manual free-text spare parts)
        if (dto.Products != null && dto.Products.Any())
        {
            var builtProducts = await BuildJobCardProductsAsync(job.BranchId, dto.Products);
            foreach (var jp in builtProducts)
            {
                job.Products.Add(jp);
                subTotal += jp.TotalPrice;
            }
        }

        job.SubTotal = subTotal;
        job.TotalAmount = Math.Max(0, subTotal - dto.Discount + dto.Tax);

        // 3. Optional Initial Payment
        if (dto.InitialPaidAmount.HasValue && dto.InitialPaidAmount.Value > 0)
        {
            var paid = Math.Min(dto.InitialPaidAmount.Value, job.TotalAmount);
            job.PaidAmount = paid;
            job.RemainingBalance = job.TotalAmount - paid;
            job.PaymentMethod = dto.PaymentMethod ?? PaymentMethod.Cash;

            job.Payments.Add(new JobCardPayment
            {
                Amount = paid,
                PaymentMethod = job.PaymentMethod.Value,
                PaymentDate = effectiveBusinessUtc,
                Reference = "دفعة أولى عند فتح أمر الشغل",
                UserId = userId,
                UserName = userName,
                InsertDate = _clock.UtcNow
            });

            // Fully paid at the counter: completed below, after saving, so stock is deducted first.
        }
        else
        {
            job.PaidAmount = 0;
            job.RemainingBalance = job.TotalAmount;
        }

        // Link with Client entity
        var branchId = job.BranchId > 0 ? job.BranchId : GetBranchId();
        Client? client = null;
        if (dto.ClientId.HasValue && dto.ClientId.Value > 0)
        {
            client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == dto.ClientId.Value && c.BranchId == branchId && !c.IsDeleted);
        }
        else if (!string.IsNullOrWhiteSpace(dto.CustomerPhone))
        {
            client = await _context.Clients.FirstOrDefaultAsync(c => c.Phone == dto.CustomerPhone.Trim() && c.BranchId == branchId && !c.IsDeleted);
        }

        if (client == null && !string.IsNullOrWhiteSpace(dto.CustomerName))
        {
            client = new Client
            {
                BranchId = branchId,
                Name = dto.CustomerName.Trim(),
                Phone = dto.CustomerPhone?.Trim() ?? "",
                CarPlate = dto.CarPlate?.Trim(),
                CarModel = dto.CarModel?.Trim(),
                CurrentBalance = 0,
                InsertDate = _clock.UtcNow
            };
            await _context.Clients.AddAsync(client);
            await _context.SaveChangesAsync();
        }

        if (client != null)
        {
            job.ClientId = client.Id;
            await _context.SaveChangesAsync();
            await ClientsController.RecalculateClientBalanceInternalAsync(_context, client.Id, branchId);
        }

        // Link or update Vehicle and Odometer
        Vehicle? vehicle = null;
        if (dto.VehicleId.HasValue && dto.VehicleId.Value > 0)
        {
            vehicle = await _context.Vehicles.FirstOrDefaultAsync(v => v.Id == dto.VehicleId.Value && v.BranchId == branchId && !v.IsDeleted);
        }
        if (vehicle == null && !string.IsNullOrWhiteSpace(dto.CarPlate))
        {
            string cleanPlate = dto.CarPlate.Trim();
            string normPlate = HistoricalCashbookParser.NormalizePlate(cleanPlate);
            vehicle = await _context.Vehicles.FirstOrDefaultAsync(v => v.BranchId == branchId && !v.IsDeleted &&
                (v.PlateNumber == cleanPlate || (v.NormalizedPlate != null && v.NormalizedPlate == normPlate)));
        }

        if (vehicle != null)
        {
            job.VehicleId = vehicle.Id;
            if (dto.Odometer.HasValue && dto.Odometer.Value > 0)
            {
                if (vehicle.CurrentMileage.HasValue && dto.Odometer.Value < vehicle.CurrentMileage.Value && !dto.ConfirmLowerMileage)
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = $"تنبيه: قراءة العداد المدخلة ({dto.Odometer.Value:N0} كم) أقل من آخر قراءة مسجلة للسيارة ({vehicle.CurrentMileage.Value:N0} كم). يرجى التأكيد للمتابعة."
                    });
                }
                vehicle.CurrentMileage = Math.Max(vehicle.CurrentMileage ?? 0, dto.Odometer.Value);
                vehicle.LastUpdate = _clock.UtcNow;
            }
        }

        // Handle financial income if initial payment made
        if (job.PaidAmount > 0)
        {
            var initialSplits = (dto.Splits != null && dto.Splits.Any(s => s.Amount > 0))
                ? dto.Splits.Where(s => s.Amount > 0).ToList()
                : new List<Contracts.DTOs.Finance.PaymentSplitDto>
                {
                    new Contracts.DTOs.Finance.PaymentSplitDto
                    {
                        Method = job.PaymentMethod ?? PaymentMethod.Cash,
                        Amount = job.PaidAmount
                    }
                };

            var activeDrawer = await _context.DailyClosings
                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

            foreach (var split in initialSplits)
            {
                var targetAccountType = (split.Method == PaymentMethod.BankTransfer || split.Method == PaymentMethod.Card)
                    ? FinancialAccountType.BankAccount
                    : (split.Method == PaymentMethod.InstaPay
                        ? FinancialAccountType.InstaPay
                        : FinancialAccountType.CashBox);

                var account = await PaymentAccountResolver.ResolveAsync(_context, branchId, split.Method);

                if (account != null)
                {
                    var balanceBefore = account.CurrentBalance;
                    account.CurrentBalance += split.Amount;
                    account.LastUpdate = _clock.UtcNow;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = branchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Income,
                        Amount = split.Amount,
                        BalanceBefore = balanceBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = effectiveBusinessUtc,
                        Reference = $"تحصيل دفعة أولى لأمر الشغل #{job.JobNumber}",
                        // job is not saved yet (Id == 0); link through the navigation so EF fills the FK.
                        JobCard = job,
                        Notes = $"طريقة الدفع: {split.Method} - العميل: {job.CustomerName}",
                        UserName = userName,
                        InsertDate = _clock.UtcNow
                    };
                    await _context.FinancialTransactions.AddAsync(finTx);
                }

                if (activeDrawer != null)
                {
                    if (split.Method == PaymentMethod.Cash)
                    {
                        activeDrawer.TotalCashIn += split.Amount;
                        activeDrawer.ExpectedCash += split.Amount;
                    }
                    else if (split.Method == PaymentMethod.Card || split.Method == PaymentMethod.BankTransfer)
                    {
                        activeDrawer.TotalVisaIn += split.Amount;
                        activeDrawer.ExpectedVisa += split.Amount;
                    }
                    else if (split.Method == PaymentMethod.InstaPay)
                    {
                        activeDrawer.TotalInstaPayIn += split.Amount;
                        activeDrawer.ExpectedInstaPay += split.Amount;
                    }
                    activeDrawer.LastUpdate = _clock.UtcNow;
                }
            }
        }

        await _context.JobCards.AddAsync(job);
        await _context.SaveChangesAsync();

        booking.ConvertedJobCardId = job.Id;
        booking.Status = BookingStatus.InProgress;
        await _context.SaveChangesAsync();

        // Paid in full when opened (normal salon flow: the customer pays and leaves): finish the job now.
        // Jumping straight to "Paid" without this used to skip the stock deduction, so sold products and the
        // supplies a service uses never left the stock and the month profit was overstated.
        string? stockWarning = null;
        if (job.TotalAmount > 0 && job.RemainingBalance == 0)
        {
            var alloc = await DeductStockForJobCardAsync(job);
            if (alloc.Success)
            {
                job.IsStockDeducted = true;
                job.ClosedDate = _clock.UtcNow;
                job.Status = JobCardStatus.Paid;
                booking.Status = BookingStatus.Completed;
                await CreateServiceRemindersForJobCardAsync(job);
            }
            else
            {
                stockWarning = alloc.ErrorMessage ?? "تعذر صرف المنتجات من المخزون.";
            }
            await _context.SaveChangesAsync();
        }

        return Ok(new SingleObjectResponseModel<JobCardDto>
        {
            IsDone = true,
            ReturnMessage = stockWarning == null
                ? $"تم إنشاء أمر الشغل بنجاح برقم {job.JobNumber}"
                : $"تم إنشاء أمر الشغل برقم {job.JobNumber} لكنه بقي مفتوحاً: {stockWarning}",
            SingleObject = MapToDto(job)
        });
    }
    catch (DbUpdateException dbEx)
    {
        var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
        return BadRequest(new SingleObjectResponseModel
        {
            IsDone = false,
            ReturnMessage = $"تعذر حفظ أمر الشغل في قاعدة البيانات: {innerMsg}"
        });
    }
    catch (Exception ex)
    {
        return BadRequest(new SingleObjectResponseModel
        {
            IsDone = false,
            ReturnMessage = $"حدث خطأ أثناء إنشاء أمر الشغل: {ex.Message}"
        });
    }
}

    [HttpPut("{id}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] JobCardUpdateDto dto)
    {
        var updateGate = await _operations.CheckPostingGateAsync(GetBranchId(), requiresDrawer: true, cancellationToken: HttpContext.RequestAborted);
        if (updateGate != null)
            return Conflict(new { code = updateGate.Code, message = updateGate.Message, redirectTo = updateGate.RedirectTo });

        try
        {
            var job = await _context.JobCards
                .Include(j => j.Services)
                .Include(j => j.Products)
                .Include(j => j.Payments)
                .FirstOrDefaultAsync(j => j.Id == id && !j.IsDeleted);
            // Not Include(): BookingId = 0 on imported jobs would turn it into an INNER JOIN.
            if (job != null && job.BookingId > 0)
                await _context.Entry(job).Reference(j => j.Booking).LoadAsync();

            if (job == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل غير موجود." });

            if (await IsBackdatedDrawerForAnotherInvoiceDayAsync(job))
                return Conflict(new { code = "INVOICE_BUSINESS_DATE_MISMATCH", message = "لا يمكن تعديل فاتورة تخص يوم عمل مختلف أثناء فتح يومية سابقة. افتح يوم الفاتورة أولاً." });

            if (job.IsStockDeducted
                || job.Status == JobCardStatus.Done
                || job.Status == JobCardStatus.Paid
                || job.Payments.Any(payment => !payment.IsDeleted))
            {
                return await UpdatePostedRevisionAsync(job, dto);
            }

            job.CustomerName = dto.CustomerName.Trim();
            job.CustomerPhone = dto.CustomerPhone?.Trim() ?? "";
            job.CarPlate = dto.CarPlate?.Trim() ?? "";
            job.CarModel = dto.CarModel?.Trim() ?? "";
            job.Odometer = dto.Odometer;
            job.Notes = dto.Notes;
            job.Discount = dto.Discount;
            job.Tax = dto.Tax;
            job.LastUpdate = _clock.UtcNow;

            if (dto.Odometer.HasValue && dto.Odometer.Value > 0)
            {
                var vId = job.VehicleId ?? dto.VehicleId;
                var vehicle = vId.HasValue ? await _context.Vehicles.FirstOrDefaultAsync(v => v.Id == vId.Value && !v.IsDeleted) : null;
                if (vehicle == null && !string.IsNullOrWhiteSpace(job.CarPlate))
                {
                    string cleanPlate = job.CarPlate.Trim();
                    string normPlate = HistoricalCashbookParser.NormalizePlate(cleanPlate);
                    vehicle = await _context.Vehicles.FirstOrDefaultAsync(v => v.BranchId == job.BranchId && !v.IsDeleted &&
                        (v.PlateNumber == cleanPlate || (v.NormalizedPlate != null && v.NormalizedPlate == normPlate)));
                }

                if (vehicle != null)
                {
                    job.VehicleId = vehicle.Id;
                    if (vehicle.CurrentMileage.HasValue && dto.Odometer.Value < vehicle.CurrentMileage.Value && !dto.ConfirmLowerMileage)
                    {
                        return BadRequest(new SingleObjectResponseModel
                        {
                            IsDone = false,
                            ReturnMessage = $"تنبيه: قراءة العداد المدخلة ({dto.Odometer.Value:N0} كم) أقل من آخر قراءة مسجلة للسيارة ({vehicle.CurrentMileage.Value:N0} كم). يرجى التأكيد للمتابعة."
                        });
                    }
                    vehicle.CurrentMileage = Math.Max(vehicle.CurrentMileage ?? 0, dto.Odometer.Value);
                    vehicle.LastUpdate = _clock.UtcNow;
                }
            }

            // Replace Services
            if (dto.Services != null)
            {
                var bookingForDate = await _context.Bookings.FirstOrDefaultAsync(x => x.Id == job.BookingId && !x.IsDeleted);
                var assignedTechnicians = dto.Services.Where(x => x.TechnicianId.HasValue).Select(x => x.TechnicianId!.Value).Distinct().ToList();
                var unavailable = await GetUnavailableTechnicianMessage(job.BranchId, bookingForDate?.BookingDate ?? job.BusinessDate ?? _clock.UtcNow, assignedTechnicians);
                if (unavailable != null) return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = unavailable });
                foreach (var s in job.Services.Where(x => !x.IsDeleted))
                {
                    s.IsDeleted = true;
                    s.DeleteDate = _clock.UtcNow;
                }
                foreach (var s in dto.Services.Where(x => !string.IsNullOrWhiteSpace(x.ServiceName)))
                {
                    job.Services.Add(new JobCardService
                    {
                        JobCardId = job.Id,
                        WorkshopServiceId = s.WorkshopServiceId,
                        ServiceName = s.ServiceName.Trim(),
                        Category = s.Category ?? "ميكانيكا",
                        Price = s.Price,
                        TechnicianId = s.TechnicianId,
                        CommissionAmount = s.CommissionAmount ?? 0m,
                        Notes = s.Notes,
                        InsertDate = _clock.UtcNow
                    });
                }
            }

            // Replace Products (supports both inventory-linked and manual free-text spare parts)
            if (dto.Products != null)
            {
                foreach (var p in job.Products.Where(x => !x.IsDeleted))
                {
                    p.IsDeleted = true;
                    p.DeleteDate = _clock.UtcNow;
                }

                var builtProducts = await BuildJobCardProductsAsync(job.BranchId, dto.Products, job.Id);
                foreach (var jp in builtProducts)
                {
                    job.Products.Add(jp);
                }
            }

            decimal subTotal = job.Services.Where(s => !s.IsDeleted).Sum(s => s.Price) +
                               job.Products.Where(p => !p.IsDeleted).Sum(p => p.TotalPrice);

            job.SubTotal = subTotal;
            job.TotalAmount = Math.Max(0, subTotal - job.Discount + job.Tax);
            job.PaidAmount = job.Payments.Where(p => !p.IsDeleted).Sum(p => p.Amount);
            job.RemainingBalance = Math.Max(0, job.TotalAmount - job.PaidAmount);

            if (job.RemainingBalance == 0 && job.Status == JobCardStatus.Done)
            {
                job.Status = JobCardStatus.Paid;
            }

            await _context.SaveChangesAsync();

            if (job.ClientId.HasValue && job.ClientId.Value > 0)
            {
                await ClientsController.RecalculateClientBalanceInternalAsync(_context, job.ClientId.Value, job.BranchId);
            }

            return Ok(new SingleObjectResponseModel<JobCardDto>
            {
                IsDone = true,
                ReturnMessage = "تم تحديث أمر الشغل بنجاح",
                SingleObject = MapToDto(job)
            });
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر تحديث أمر الشغل في قاعدة البيانات: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء تحديث أمر الشغل: {ex.Message}"
            });
        }
    }

    private async Task<IActionResult> UpdatePostedRevisionAsync(JobCard job, JobCardUpdateDto dto)
    {
        if (!User.IsInRole("Admin") && !User.IsInRole("SuperAdmin") && !User.IsInRole("Manager"))
            return Forbid();

        var gateFailure = await _operations.CheckPostingGateAsync(
            job.BranchId,
            requiresDrawer: true,
            HttpContext.RequestAborted);
        if (gateFailure != null)
        {
            return Conflict(new
            {
                code = gateFailure.Code,
                message = gateFailure.Message,
                redirectTo = gateFailure.RedirectTo
            });
        }

        if (string.IsNullOrWhiteSpace(dto.RevisionReason))
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "سبب تعديل الفاتورة مطلوب."
            });
        }

        if (dto.Discount != job.Discount || dto.Tax != job.Tax)
        {
            return Conflict(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "تغيير الخصم أو الضريبة يحتاج مسار اعتماد تعديل السعر."
            });
        }

        var localToday = await _clock.GetLocalTodayAsync(job.BranchId, HttpContext.RequestAborted);
        var openPeriod = await _context.Periods
            .AsNoTracking()
            .FirstOrDefaultAsync(period =>
                period.BranchId == job.BranchId &&
                period.Status == AccountingPeriodStatus.Open &&
                !period.IsDeleted,
                HttpContext.RequestAborted);
        var invoiceDate = await _clock.ToLocalAsync(
            job.BranchId,
            job.ClosedDate ?? job.InsertDate ?? _clock.UtcNow,
            HttpContext.RequestAborted);

        if (openPeriod == null ||
            localToday < openPeriod.StartDate.Date ||
            localToday > openPeriod.EndDate.Date ||
            invoiceDate.Date < openPeriod.StartDate.Date ||
            invoiceDate.Date > openPeriod.EndDate.Date)
        {
            return Conflict(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن تعديل فاتورة من شهر مغلق. يجب أن يكون تاريخ الفاتورة ضمن الشهر المفتوح."
            });
        }

        var activeServices = job.Services.Where(service => !service.IsDeleted).ToList();
        var activeProducts = job.Products.Where(product => !product.IsDeleted).ToList();
        var requestedServices = (dto.Services ?? []).Where(service => !string.IsNullOrWhiteSpace(service.ServiceName)).ToList();
        var requestedProducts = (dto.Products ?? []).Where(product => product.Quantity > 0).ToList();
        var addedServices = new List<JobCardServiceItemDto>();
        var addedProducts = new List<JobCardProductItemDto>();

        foreach (var requested in requestedServices)
        {
            var existingIndex = activeServices.FindIndex(existing =>
                existing.WorkshopServiceId == requested.WorkshopServiceId &&
                string.Equals(existing.ServiceName, requested.ServiceName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.Category ?? "", requested.Category ?? "", StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                var existing = activeServices[existingIndex];
                if (requested.Price < existing.Price)
                {
                    return Conflict(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = "لا يمكن تخفيض قيمة بند مرحّل من شاشة التعديل؛ استخدم مرتجع الفاتورة لتسوية المبلغ."
                    });
                }
                if (requested.Price > existing.Price)
                {
                    addedServices.Add(new JobCardServiceItemDto
                    {
                        ServiceName = $"تعديل سعر خدمة: {existing.ServiceName}",
                        Category = "تعديل فاتورة",
                        Price = requested.Price - existing.Price,
                        TechnicianId = existing.TechnicianId,
                        CommissionAmount = Math.Max(0, (requested.CommissionAmount ?? existing.CommissionAmount) - existing.CommissionAmount),
                        Notes = $"تعديل على الفاتورة #{job.JobNumber}"
                    });
                }
                activeServices.RemoveAt(existingIndex);
            }
            else
                addedServices.Add(requested);
        }

        foreach (var requested in requestedProducts)
        {
            var requestedSerials = (requested.SerialNumbers ?? [])
                .Where(serial => !string.IsNullOrWhiteSpace(serial))
                .Select(serial => serial.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var existingIndex = activeProducts.FindIndex(existing =>
                existing.ProductId == requested.ProductId &&
                string.Equals(existing.ProductName, requested.ProductName?.Trim() ?? "", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.Unit, requested.Unit ?? "", StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                var existing = activeProducts[existingIndex];
                var existingSerials = (existing.SerialNumbersCsv ?? "")
                    .Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (requested.Quantity < existing.Quantity ||
                    requested.UnitPrice < existing.UnitPrice ||
                    existingSerials.Except(requestedSerials, StringComparer.OrdinalIgnoreCase).Any())
                {
                    return Conflict(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = "لا يمكن تخفيض كمية أو سعر بند مرحّل أو إزالة سيريال منه مباشرة؛ استخدم مرتجع الفاتورة لتسوية التخفيض."
                    });
                }

                var extraQuantity = requested.Quantity - existing.Quantity;
                var extraSerials = requestedSerials
                    .Except(existingSerials, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (requested.UnitPrice > existing.UnitPrice)
                {
                    addedServices.Add(new JobCardServiceItemDto
                    {
                        ServiceName = $"تعديل سعر قطعة: {existing.ProductName}",
                        Category = "تعديل فاتورة",
                        Price = (requested.UnitPrice - existing.UnitPrice) * existing.Quantity,
                        Notes = $"تعديل على الفاتورة #{job.JobNumber}"
                    });
                }
                if (extraQuantity > 0)
                {
                    addedProducts.Add(new JobCardProductItemDto
                    {
                        ProductId = requested.ProductId,
                        ProductName = requested.ProductName,
                        Unit = requested.Unit,
                        Quantity = extraQuantity,
                        UnitPrice = requested.UnitPrice,
                        SerialNumbers = extraSerials,
                        Notes = requested.Notes
                    });
                }
                activeProducts.RemoveAt(existingIndex);
            }
            else
                addedProducts.Add(new JobCardProductItemDto
                {
                    ProductId = requested.ProductId,
                    ProductName = requested.ProductName,
                    Unit = requested.Unit,
                    Quantity = requested.Quantity,
                    UnitPrice = requested.UnitPrice,
                    SerialNumbers = requestedSerials,
                    Notes = requested.Notes
                });
        }

        if (activeServices.Count > 0 || activeProducts.Count > 0)
        {
            return Conflict(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "التعديل المرحّل يسمح بإضافة بنود فقط. تخفيض أو حذف بند يجب أن يتم كمرتجع من الفاتورة الأصلية."
            });
        }

        if (addedServices.Count == 0 && addedProducts.Count == 0)
        {
            return Conflict(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لم يتم تغيير أي بند في الفاتورة."
            });
        }

        var beforeServices = job.Services
            .Where(service => !service.IsDeleted)
            .Select(service => new { service.Id, service.ServiceName, service.Price, service.CommissionAmount })
            .ToList();
        var beforeProducts = job.Products
            .Where(product => !product.IsDeleted)
            .Select(product => new { product.Id, product.ProductName, product.Quantity, product.UnitPrice, product.TotalPrice })
            .ToList();
        await using var transaction = await _context.Database.BeginTransactionAsync(HttpContext.RequestAborted);
        var before = new
        {
            job.TotalAmount,
            job.PaidAmount,
            job.RemainingBalance,
            Services = beforeServices,
            Products = beforeProducts
        };
        var revisionDate = _clock.UtcNow;

        job.CustomerName = dto.CustomerName.Trim();
        job.CustomerPhone = dto.CustomerPhone?.Trim() ?? "";
        job.CarPlate = dto.CarPlate?.Trim() ?? "";
        job.CarModel = dto.CarModel?.Trim() ?? "";
        job.Odometer = dto.Odometer;
        job.Notes = dto.Notes;

        foreach (var service in addedServices)
        {
            job.Services.Add(new JobCardService
            {
                BranchId = job.BranchId,
                JobCardId = job.Id,
                WorkshopServiceId = service.WorkshopServiceId,
                ServiceName = service.ServiceName.Trim(),
                Category = service.Category ?? "ميكانيكا",
                Price = service.Price,
                TechnicianId = service.TechnicianId,
                CommissionAmount = service.CommissionAmount ?? 0m,
                Notes = service.Notes,
                InsertDate = revisionDate
            });
        }

        var newProductEntities = await BuildJobCardProductsAsync(job.BranchId, addedProducts, job.Id);
        foreach (var product in newProductEntities)
            job.Products.Add(product);

        var allocationRequests = addedProducts
            .Where(product => product.ProductId.HasValue && product.ProductId.Value > 0)
            .Select(product => new Contracts.DTOs.Inventory.SalePostingItemRequest
            {
                ProductId = product.ProductId!.Value,
                Quantity = product.Quantity,
                PackageMultiplier = 1m,
                SerialNumbers = product.SerialNumbers
            })
            .ToList();

        var addedWorkshopServiceIds = addedServices
            .Where(service => service.WorkshopServiceId.HasValue)
            .Select(service => service.WorkshopServiceId!.Value)
            .Distinct()
            .ToList();
        if (addedWorkshopServiceIds.Count > 0)
        {
            var consumptions = await _context.WorkshopServiceConsumptions
                .Where(consumption => addedWorkshopServiceIds.Contains(consumption.WorkshopServiceId) && !consumption.IsDeleted)
                .ToListAsync(HttpContext.RequestAborted);
            allocationRequests.AddRange(consumptions.Select(consumption =>
                new Contracts.DTOs.Inventory.SalePostingItemRequest
                {
                    ProductId = consumption.ProductId,
                    Quantity = consumption.Quantity,
                    PackageMultiplier = 1m
                }));
        }

        if (allocationRequests.Count > 0)
        {
            var allocation = await _allocationService.AllocateAndDeductSaleAsync(
                job.BranchId,
                allocationRequests,
                "JobCard",
                job.Id,
                $"أمر شغل #{job.JobNumber} - تعديل",
                $"تعديل فاتورة #{job.JobNumber}",
                User.Identity?.Name ?? "Admin");
            if (!allocation.Success)
            {
                await transaction.RollbackAsync(HttpContext.RequestAborted);
                return Conflict(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = allocation.ErrorMessage ?? "تعذر صرف البنود الجديدة من المخزون."
                });
            }
        }

        var subTotal = job.Services.Where(service => !service.IsDeleted).Sum(service => service.Price) +
                       job.Products.Where(product => !product.IsDeleted).Sum(product => product.TotalPrice);
        job.SubTotal = subTotal;
        job.TotalAmount = Math.Max(0, subTotal - job.Discount + job.Tax);
        job.PaidAmount = Math.Max(
            job.PaidAmount,
            job.Payments.Where(payment => !payment.IsDeleted).Sum(payment => payment.Amount));
        job.RemainingBalance = Math.Max(0, job.TotalAmount - job.PaidAmount);
        if (job.TotalAmount < before.TotalAmount)
        {
            await transaction.RollbackAsync(HttpContext.RequestAborted);
            return Conflict(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "التعديل سيخفض إجمالي الفاتورة؛ استخدم مسار المرتجعات وتعديل السعر المعتمد."
            });
        }
        job.Status = job.RemainingBalance == 0 ? JobCardStatus.Paid : JobCardStatus.Done;
        job.LastUpdate = revisionDate;
        if (job.Booking != null)
        {
            job.Booking.Status = BookingStatus.Completed;
            job.Booking.LastUpdate = revisionDate;
        }

        await _context.SaveChangesAsync(HttpContext.RequestAborted);

        foreach (var addedProduct in newProductEntities.Where(product => !string.IsNullOrWhiteSpace(product.SerialNumbersCsv)))
        {
            var serials = addedProduct.SerialNumbersCsv!
                .Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var serializedItems = await _context.ProductItems
                .Where(item => item.BranchId == job.BranchId && serials.Contains(item.SerialNumber) && !item.IsDeleted)
                .ToListAsync(HttpContext.RequestAborted);
            foreach (var item in serializedItems)
                item.JobCardProductId = addedProduct.Id;
        }

        _auditTrail.Record(
            job.BranchId,
            "JobCard.Revised",
            dto.RevisionReason.Trim(),
            before,
            new
            {
                job.TotalAmount,
                job.PaidAmount,
                job.RemainingBalance,
                Services = job.Services
                    .Where(service => !service.IsDeleted)
                    .Select(service => new { service.Id, service.ServiceName, service.Price, service.CommissionAmount })
                    .ToList(),
                Products = job.Products
                    .Where(product => !product.IsDeleted)
                    .Select(product => new { product.Id, product.ProductName, product.Quantity, product.UnitPrice, product.TotalPrice })
                    .ToList(),
                job.Status
            },
            "Approved by Manager/Admin",
            User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            User.Identity?.Name,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        await _context.SaveChangesAsync(HttpContext.RequestAborted);
        if (job.ClientId.HasValue)
            await ClientsController.RecalculateClientBalanceInternalAsync(_context, job.ClientId.Value, job.BranchId);
        await transaction.CommitAsync(HttpContext.RequestAborted);

        return Ok(new SingleObjectResponseModel<JobCardDto>
        {
            IsDone = true,
            ReturnMessage = $"تمت إضافة التعديل إلى الفاتورة نفسها. الإجمالي الجديد {job.TotalAmount:N2} ج.م، والمتبقي {job.RemainingBalance:N2} ج.م.",
            SingleObject = MapToDto(job)
        });
    }

    private async Task<bool> IsInvoiceInOpenPeriodAsync(JobCard job, CancellationToken cancellationToken)
    {
        var localToday = await _clock.GetLocalTodayAsync(job.BranchId, cancellationToken);
        var period = await _context.Periods
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate =>
                candidate.BranchId == job.BranchId &&
                candidate.Status == AccountingPeriodStatus.Open &&
                !candidate.IsDeleted,
                cancellationToken);
        if (period == null || localToday < period.StartDate.Date || localToday > period.EndDate.Date)
            return false;

        var invoiceDate = await _clock.ToLocalAsync(
            job.BranchId,
            job.ClosedDate ?? job.InsertDate ?? _clock.UtcNow,
            cancellationToken);
        return invoiceDate.Date >= period.StartDate.Date && invoiceDate.Date <= period.EndDate.Date;
    }

    [HttpPost("status")]
    [PostingGate]
    public async Task<IActionResult> UpdateStatus([FromBody] JobCardStatusUpdateDto dto)
    {
        try
        {
            var job = await _context.JobCards
                .Include(j => j.Services.Where(s => !s.IsDeleted))
                .Include(j => j.Products.Where(p => !p.IsDeleted))
                .Include(j => j.Payments.Where(p => !p.IsDeleted))
                .FirstOrDefaultAsync(j => j.Id == dto.Id && !j.IsDeleted);
            // Not Include(): BookingId = 0 on imported jobs would turn it into an INNER JOIN.
            if (job != null && job.BookingId > 0)
                await _context.Entry(job).Reference(j => j.Booking).LoadAsync();

            if (job == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل غير موجود." });

            if (await IsBackdatedDrawerForAnotherInvoiceDayAsync(job))
                return Conflict(new { code = "INVOICE_BUSINESS_DATE_MISMATCH", message = "لا يمكن تعديل فاتورة تخص يوم عمل مختلف أثناء فتح يومية سابقة. افتح يوم الفاتورة أولاً." });

            var previousStatus = job.Status;
            var stockWasDeducted = job.IsStockDeducted;
            var isReopeningPostedJob =
                (previousStatus == JobCardStatus.Done || previousStatus == JobCardStatus.Paid) &&
                dto.Status == JobCardStatus.Open;
            var isAllowedTransition =
                (previousStatus == JobCardStatus.Open && dto.Status == JobCardStatus.Done) ||
                (previousStatus == JobCardStatus.Done &&
                 dto.Status == JobCardStatus.Paid &&
                 job.RemainingBalance <= 0) ||
                isReopeningPostedJob;

            if (isReopeningPostedJob &&
                (!User.IsInRole("Admin") && !User.IsInRole("SuperAdmin") && !User.IsInRole("Manager")))
            {
                return Forbid();
            }

            if (isReopeningPostedJob &&
                (string.IsNullOrWhiteSpace(dto.Reason) || !await IsInvoiceInOpenPeriodAsync(job, HttpContext.RequestAborted)))
            {
                return Conflict(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = string.IsNullOrWhiteSpace(dto.Reason)
                        ? "سبب إعادة فتح الفاتورة مطلوب."
                        : "لا يمكن إعادة فتح فاتورة من شهر مغلق. يجب أن يكون تاريخها ضمن الشهر المفتوح."
                });
            }

            if (!Enum.IsDefined(typeof(JobCardStatus), dto.Status) ||
                (previousStatus != dto.Status && !isAllowedTransition))
            {
                return Conflict(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = "تغيير الحالة غير مسموح. استخدم إعادة الفتح المعتمدة للفواتير المكتملة، وسجّل السداد من شاشة الدفعات."
                });
            }

            if (previousStatus == dto.Status)
            {
                return Ok(new SingleObjectResponseModel<JobCardDto>
                {
                    IsDone = true,
                    ReturnMessage = "الحالة لم تتغير.",
                    SingleObject = MapToDto(job)
                });
            }

            job.Status = dto.Status;
            job.LastUpdate = _clock.UtcNow;
            if (isReopeningPostedJob && job.Booking != null)
            {
                job.Booking.Status = BookingStatus.InProgress;
                job.Booking.LastUpdate = _clock.UtcNow;
            }
            else if (dto.Status == JobCardStatus.Done && job.Booking != null)
            {
                job.Booking.Status = BookingStatus.Completed;
                job.Booking.LastUpdate = _clock.UtcNow;
                if (job.RemainingBalance <= 0)
                    job.Status = JobCardStatus.Paid;
            }

            // Stock Deduction Trigger: When status moves to Done or Paid
            if (dto.Status == JobCardStatus.Done || dto.Status == JobCardStatus.Paid)
            {
                if (!job.IsStockDeducted)
                {
                    var allocResult = await DeductStockForJobCardAsync(job);
                    if (!allocResult.Success)
                    {
                        return BadRequest(new SingleObjectResponseModel
                        {
                            IsDone = false,
                            ReturnMessage = allocResult.ErrorMessage ?? "فشل صرف قطع الغيار للمخزون."
                        });
                    }
                    job.IsStockDeducted = true;
                    job.ClosedDate = _clock.UtcNow;
                }
                await CreateServiceRemindersForJobCardAsync(job);
            }

            _auditTrail.Record(
                job.BranchId,
                "JobCard.StatusChanged",
                isReopeningPostedJob ? dto.Reason?.Trim() : null,
                new { status = previousStatus.ToString(), stockDeducted = stockWasDeducted },
                new { status = job.Status.ToString(), stockDeducted = job.IsStockDeducted },
                null,
                User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString());

            await _context.SaveChangesAsync();

            // Automatic WhatsApp Notifications:
            // 1. Car Ready notification when status is set to Done
            if (dto.Status == JobCardStatus.Done)
            {
                try
                {
                    await _whatsAppService.SendCarReadyNotificationAsync(job.Id, job.BranchId);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[WhatsApp Car Ready Error]: {ex.Message}");
                }
            }
            // 2. Invoice notification when status is set to Paid
            else if (dto.Status == JobCardStatus.Paid)
            {
                try
                {
                    var baseUrl = $"{Request.Scheme}://{Request.Host}";
                    await _whatsAppService.SendInvoiceNotificationAsync(job.Id, job.BranchId, baseUrl);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[WhatsApp Invoice Error]: {ex.Message}");
                }
            }

            return Ok(new SingleObjectResponseModel<JobCardDto>
            {
                IsDone = true,
                ReturnMessage = $"تم تحديث حالة أمر الشغل إلى: {MapStatusText(job.Status)}",
                SingleObject = MapToDto(job)
            });
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر تحديث حالة أمر الشغل: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء تحديث حالة أمر الشغل: {ex.Message}"
            });
        }
    }

    [HttpPost("payment")]
    [PostingGate]
    public async Task<IActionResult> AddPayment([FromBody] JobCardAddPaymentDto dto)
    {
        if (dto.Amount <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المبلغ المدفوع يجب أن يكون أكبر من صفر." });

        try
        {
            var job = await _context.JobCards
                .Include(j => j.Services.Where(s => !s.IsDeleted))
                .Include(j => j.Products.Where(p => !p.IsDeleted))
                .Include(j => j.Payments.Where(p => !p.IsDeleted))
                .FirstOrDefaultAsync(j => j.Id == dto.JobCardId && !j.IsDeleted);

            if (job == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل غير موجود." });

            var userName = User.Identity?.Name ?? "Admin";
            long? userId = null;
            var subClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (long.TryParse(subClaim, out var parsedUid)) userId = parsedUid;

            var splitList = (dto.Splits != null && dto.Splits.Any(s => s.Amount > 0))
                ? dto.Splits.Where(s => s.Amount > 0).ToList()
                : new List<Contracts.DTOs.Finance.PaymentSplitDto> { new Contracts.DTOs.Finance.PaymentSplitDto { Method = dto.PaymentMethod, Amount = dto.Amount } };

            decimal totalPaidThisBatch = splitList.Sum(s => s.Amount);
            var (effectiveBusinessUtc, _, _, _) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(
                _context,
                _clock,
                job.BranchId,
                HttpContext.RequestAborted);

            // Money rule: a payment cannot be dated before its invoice. The payment takes the date of
            // the open drawer day; if an earlier day is open, the money would land in a day in which
            // the invoice did not exist yet (that is how a payment was once dated before its job card).
            // Imported historical job cards are excluded: their dates come from the import file.
            if (!job.IsHistorical)
            {
                var invoiceUtc = job.BusinessDate ?? job.InsertDate;
                if (invoiceUtc.HasValue)
                {
                    var invoiceLocalDate = (await _clock.ToLocalAsync(job.BranchId, invoiceUtc.Value, HttpContext.RequestAborted)).Date;
                    var paymentLocalDate = (await _clock.ToLocalAsync(job.BranchId, effectiveBusinessUtc, HttpContext.RequestAborted)).Date;
                    if (paymentLocalDate < invoiceLocalDate)
                    {
                        return BadRequest(new SingleObjectResponseModel
                        {
                            IsDone = false,
                            ReturnMessage = $"لا يمكن تسجيل دفعة بتاريخ {paymentLocalDate:yyyy-MM-dd} على فاتورة تاريخها {invoiceLocalDate:yyyy-MM-dd}. اليومية المفتوحة حالياً أقدم من الفاتورة؛ أغلقها وافتح يوم الفاتورة أو اليوم الحالي ثم سجّل الدفعة."
                        });
                    }
                }
            }

            var activeDrawer = await _context.DailyClosings
                .FirstOrDefaultAsync(d => d.BranchId == job.BranchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

            foreach (var split in splitList)
            {
                var payment = new JobCardPayment
                {
                    JobCardId = job.Id,
                    Amount = split.Amount,
                    PaymentMethod = split.Method,
                    PaymentDate = effectiveBusinessUtc,
                    Reference = dto.Reference ?? split.Reference,
                    Notes = dto.Notes,
                    UserId = userId,
                    UserName = userName,
                    InsertDate = _clock.UtcNow
                };
                job.Payments.Add(payment);

                var targetAccountType = (split.Method == PaymentMethod.BankTransfer || split.Method == PaymentMethod.Card)
                    ? FinancialAccountType.BankAccount
                    : (split.Method == PaymentMethod.InstaPay
                        ? FinancialAccountType.InstaPay
                        : FinancialAccountType.CashBox);

                var account = await PaymentAccountResolver.ResolveAsync(_context, job.BranchId, split.Method);

                if (account != null)
                {
                    var balanceBefore = account.CurrentBalance;
                    account.CurrentBalance += split.Amount;
                    account.LastUpdate = _clock.UtcNow;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = job.BranchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Income,
                        Amount = split.Amount,
                        BalanceBefore = balanceBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = effectiveBusinessUtc,
                        Reference = $"تحصيل دفعة لأمر الشغل #{job.JobNumber}",
                        JobCardId = job.Id,
                        Notes = $"طريقة الدفع: {split.Method} - العميل: {job.CustomerName}",
                        UserName = userName,
                        InsertDate = _clock.UtcNow
                    };
                    await _context.FinancialTransactions.AddAsync(finTx);
                }

                if (activeDrawer != null)
                {
                    if (split.Method == PaymentMethod.Cash)
                    {
                        activeDrawer.TotalCashIn += split.Amount;
                        activeDrawer.ExpectedCash += split.Amount;
                    }
                    else if (split.Method == PaymentMethod.Card || split.Method == PaymentMethod.BankTransfer)
                    {
                        activeDrawer.TotalVisaIn += split.Amount;
                        activeDrawer.ExpectedVisa += split.Amount;
                    }
                    else if (split.Method == PaymentMethod.InstaPay)
                    {
                        activeDrawer.TotalInstaPayIn += split.Amount;
                        activeDrawer.ExpectedInstaPay += split.Amount;
                    }
                    activeDrawer.LastUpdate = _clock.UtcNow;
                }
            }

            var paidBefore = job.PaidAmount;
            var remainingBefore = job.RemainingBalance;
            var statusBefore = job.Status;
            job.PaidAmount += totalPaidThisBatch;
            job.RemainingBalance = Math.Max(0, job.TotalAmount - job.PaidAmount);
            job.PaymentMethod = splitList.Count == 1 ? splitList[0].Method : PaymentMethod.Other;

            // Auto transition status: if paid in full and finished work
            if (job.RemainingBalance == 0)
            {
                job.Status = JobCardStatus.Paid;
                if (!job.IsStockDeducted)
                {
                    var allocResult = await DeductStockForJobCardAsync(job);
                    if (!allocResult.Success)
                    {
                        return BadRequest(new SingleObjectResponseModel
                        {
                            IsDone = false,
                            ReturnMessage = allocResult.ErrorMessage ?? "فشل صرف قطع الغيار للمخزون."
                        });
                    }
                    job.IsStockDeducted = true;
                    job.ClosedDate = _clock.UtcNow;
                }
                await CreateServiceRemindersForJobCardAsync(job);
            }

            // Reconcile client balance accurately
            if (job.ClientId.HasValue)
            {
                await _context.SaveChangesAsync();
                await ClientsController.RecalculateClientBalanceInternalAsync(_context, job.ClientId.Value, job.BranchId);
            }

            job.LastUpdate = _clock.UtcNow;
            _auditTrail.Record(
                job.BranchId,
                "JobCard.PaymentCollected",
                dto.Notes,
                new { paidAmount = paidBefore, remainingBalance = remainingBefore, status = statusBefore.ToString() },
                new { paidAmount = job.PaidAmount, remainingBalance = job.RemainingBalance, status = job.Status.ToString(), amount = totalPaidThisBatch },
                null,
                User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString());
            await _context.SaveChangesAsync();

            // Auto-send WhatsApp Invoice when paid in full
            if (job.RemainingBalance == 0)
            {
                try
                {
                    var baseUrl = $"{Request.Scheme}://{Request.Host}";
                    await _whatsAppService.SendInvoiceNotificationAsync(job.Id, job.BranchId, baseUrl);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[WhatsApp Auto Invoice Error]: {ex.Message}");
                }
            }

            return Ok(new SingleObjectResponseModel<JobCardDto>
            {
                IsDone = true,
                ReturnMessage = $"تم تسجيل دفعة بقيمة {dto.Amount} ج.م بنجاح. المتبقي: {job.RemainingBalance} ج.م",
                SingleObject = MapToDto(job)
            });
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر تسجيل الدفعة بقاعدة البيانات: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء تسجيل الدفعة: {ex.Message}"
            });
        }
    }

    private async Task<List<JobCardProduct>> BuildJobCardProductsAsync(int branchId, List<JobCardProductItemDto> dtoProducts, int jobCardId = 0)
    {
        var result = new List<JobCardProduct>();
        var productIds = dtoProducts
            .Where(p => p.ProductId.HasValue && p.ProductId.Value > 0)
            .Select(p => p.ProductId!.Value)
            .Distinct()
            .ToList();

        var productsDb = productIds.Any()
            ? await _context.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id)
            : new Dictionary<int, Product>();

        foreach (var p in dtoProducts.Where(x => x.Quantity > 0))
        {
            bool isInventoryItem = p.ProductId.HasValue && p.ProductId.Value > 0;
            if (!isInventoryItem && string.IsNullOrWhiteSpace(p.ProductName))
            {
                continue;
            }

            Product? prod = null;
            if (isInventoryItem)
            {
                productsDb.TryGetValue(p.ProductId!.Value, out prod);
            }

            var unitPrice = isInventoryItem
                ? (p.UnitPrice > 0 ? p.UnitPrice : (prod?.UnitPrice ?? 0))
                : Math.Max(0, p.UnitPrice);
            var costPrice = prod?.PurchasePrice ?? 0;
            var total = p.Quantity * unitPrice;

            var entity = new JobCardProduct
            {
                BranchId = branchId,
                ProductId = isInventoryItem ? p.ProductId : null,
                ProductName = isInventoryItem ? (prod?.Name ?? p.ProductName?.Trim() ?? "صنف") : p.ProductName!.Trim(),
                ProductSKU = isInventoryItem ? (prod?.SKU ?? "") : "MANUAL",
                Unit = isInventoryItem ? (prod?.Unit ?? p.Unit ?? "قطعة") : (string.IsNullOrWhiteSpace(p.Unit) ? "قطعة" : p.Unit.Trim()),
                Quantity = p.Quantity,
                UnitPrice = unitPrice,
                CostPrice = costPrice,
                TotalPrice = total,
                SerialNumbersCsv = isInventoryItem && p.SerialNumbers != null && p.SerialNumbers.Any()
                    ? string.Join(",", p.SerialNumbers.Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)))
                    : null,
                Notes = p.Notes,
                InsertDate = _clock.UtcNow
            };
            if (jobCardId > 0)
            {
                entity.JobCardId = jobCardId;
            }
            result.Add(entity);
        }

        return result;
    }

    private async Task<Contracts.DTOs.Inventory.SalePostingResult> DeductStockForJobCardAsync(JobCard job)
    {
        var userName = User.Identity?.Name ?? "Admin";
        var itemsToDeduct = new List<Contracts.DTOs.Inventory.SalePostingItemRequest>();

        // 1. Deduct directly added spare parts (passing SerialNumbers if recorded)
        foreach (var item in job.Products.Where(p => !p.IsDeleted && p.ProductId.HasValue && p.ProductId.Value > 0))
        {
            var serials = string.IsNullOrWhiteSpace(item.SerialNumbersCsv)
                ? null
                : item.SerialNumbersCsv.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            itemsToDeduct.Add(new Contracts.DTOs.Inventory.SalePostingItemRequest
            {
                ProductId = item.ProductId.Value,
                Quantity = item.Quantity,
                PackageMultiplier = 1m,
                SerialNumbers = serials
            });
        }

        // 2. Deduct items linked to workshop services (e.g. oil change consumes 4L oil + 1 filter)
        var serviceIds = job.Services.Where(s => s.WorkshopServiceId.HasValue && !s.IsDeleted).Select(s => s.WorkshopServiceId!.Value).ToList();
        if (serviceIds.Any())
        {
            var consumptions = await _context.WorkshopServiceConsumptions
                .Where(c => serviceIds.Contains(c.WorkshopServiceId) && !c.IsDeleted)
                .ToListAsync();

            foreach (var cons in consumptions)
            {
                itemsToDeduct.Add(new Contracts.DTOs.Inventory.SalePostingItemRequest
                {
                    ProductId = cons.ProductId,
                    Quantity = cons.Quantity,
                    PackageMultiplier = 1m
                });
            }
        }

        if (!itemsToDeduct.Any())
        {
            return new Contracts.DTOs.Inventory.SalePostingResult { Success = true };
        }

        return await _allocationService.AllocateAndDeductSaleAsync(
            job.BranchId,
            itemsToDeduct,
            "JobCard",
            job.Id,
            $"أمر شغل #{job.JobNumber}",
            $"سيارة: {job.CarPlate} ({job.CarModel})",
            userName
        );
    }

    private async Task<bool> IsBackdatedDrawerForAnotherInvoiceDayAsync(JobCard job)
    {
        var localToday = await _clock.GetLocalTodayAsync(job.BranchId, HttpContext.RequestAborted);
        var activeDrawer = await _context.DailyClosings
            .Where(drawer => drawer.BranchId == job.BranchId && !drawer.IsDeleted && drawer.Status == CashDrawerStatus.Open)
            .OrderByDescending(drawer => drawer.IsBackdatedWorkingDay)
            .ThenByDescending(drawer => drawer.ClosingDate)
            .FirstOrDefaultAsync(HttpContext.RequestAborted);
        if (activeDrawer == null || activeDrawer.ClosingDate.Date >= localToday)
            return false;

        var invoiceTimestamp = job.BusinessDate ?? job.InsertDate;
        if (!invoiceTimestamp.HasValue)
            return true;
        var invoiceBusinessDay = await _clock.ToLocalAsync(job.BranchId, invoiceTimestamp.Value, HttpContext.RequestAborted);
        return invoiceBusinessDay.Date != activeDrawer.ClosingDate.Date;
    }

    private JobCardDto MapToDto(JobCard j)
    {
        var normPhone = _whatsAppService.NormalizePhone(j.CustomerPhone);
        return new JobCardDto
        {
            Id = j.Id,
            JobNumber = j.JobNumber,
            BookingId = j.BookingId,
            BookingNumber = j.Booking?.BookingNumber,
            ClientId = j.ClientId,
            VehicleId = j.VehicleId,
            CustomerName = j.CustomerName,
            CustomerPhone = j.CustomerPhone,
            CarPlate = j.CarPlate,
            CarModel = j.CarModel,
            Odometer = j.Odometer,
            Notes = j.Notes,
            Status = j.Status,
            SubTotal = j.SubTotal,
            Discount = j.Discount,
            Tax = j.Tax,
            TotalAmount = j.TotalAmount,
            PaidAmount = j.PaidAmount,
            RemainingBalance = j.RemainingBalance,
            ReturnedAmount = j.ReturnedAmount,
            PaymentMethod = j.PaymentMethod,
            DocumentToken = j.DocumentToken,
            WhatsAppCarReadyUrl = string.IsNullOrWhiteSpace(normPhone) ? null : _whatsAppService.BuildWhatsAppUrl(normPhone, $"عزيزنا العميل {j.CustomerName} ✨\nتم الانتهاء من صيانة وفحص سيارتكم ({j.CarPlate} - {j.CarModel}) بنجاح بأمر شغل #{j.JobNumber}، وسيارتكم جاهزة للاستلام الآن.\nإجمالي الحساب: {j.TotalAmount:0.00} ج.م\nالمتبقي: {j.RemainingBalance:0.00} ج.م\nنسعد بزيارتكم!"),
            WhatsAppInvoiceUrl = string.IsNullOrWhiteSpace(normPhone) ? null : _whatsAppService.BuildWhatsAppUrl(normPhone, $"عزيزنا العميل {j.CustomerName} 🧾\nفاتورة صيانة سيارتكم ({j.CarPlate} - {j.CarModel})\nرقم الفاتورة: #{j.JobNumber}\nالإجمالي: {j.TotalAmount:0.00} ج.م\nالمدفوع: {j.PaidAmount:0.00} ج.م\nالمتبقي: {j.RemainingBalance:0.00} ج.م\nشكراً لاختياركم مركزنا!"),
            IsStockDeducted = j.IsStockDeducted,
            IsHistorical = j.IsHistorical,
            Source = j.Source,
            RawImportedText = j.RawImportedText,
            ClosedDate = j.ClosedDate,
            InsertDate = j.BusinessDate ?? j.InsertDate,
            UserId = j.UserId,
            UserName = j.UserName,
            Services = j.Services.Where(s => !s.IsDeleted).Select(s => new JobCardServiceDto
            {
                Id = s.Id,
                WorkshopServiceId = s.WorkshopServiceId,
                ServiceName = s.ServiceName,
                Category = s.Category,
                Price = s.Price,
                TechnicianId = s.TechnicianId,
                CommissionAmount = s.CommissionAmount,
                Notes = s.Notes
            }).ToList(),
            Products = j.Products.Where(p => !p.IsDeleted).Select(p => new JobCardProductDto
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
                SerialNumbers = string.IsNullOrWhiteSpace(p.SerialNumbersCsv)
                    ? new List<string>()
                    : p.SerialNumbersCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                Notes = p.Notes
            }).ToList(),
            Payments = j.Payments.Where(p => !p.IsDeleted).Select(p => new JobCardPaymentDto
            {
                Id = p.Id,
                Amount = p.Amount,
                PaymentMethod = p.PaymentMethod,
                PaymentDate = p.PaymentDate,
                Reference = p.Reference,
                Notes = p.Notes,
                UserName = p.UserName
            }).ToList()
        };
    }

    private static string MapStatusText(JobCardStatus s) => s switch
    {
        JobCardStatus.Open => "قيد العمل",
        JobCardStatus.Done => "مكتمل (جاهز للدفع)",
        JobCardStatus.Paid => "مدفوع ومغلق",
        JobCardStatus.Cancelled => "ملغي",
        _ => "غير محدد"
    };

    private async Task CreateServiceRemindersForJobCardAsync(JobCard job)
    {
        try
        {
            if (job.Services == null || !job.Services.Any())
            {
                await _context.Entry(job).Collection(j => j.Services).Query().Where(s => !s.IsDeleted).LoadAsync();
            }

            var serviceIds = job.Services
                .Where(s => s.WorkshopServiceId.HasValue)
                .Select(s => s.WorkshopServiceId!.Value)
                .Distinct()
                .ToList();

            if (!serviceIds.Any()) return;

            var servicesWithIntervals = await _context.WorkshopServices
                .Where(ws => serviceIds.Contains(ws.Id) && ((ws.RepeatIntervalMonths != null && ws.RepeatIntervalMonths > 0) || (ws.RepeatIntervalKm != null && ws.RepeatIntervalKm > 0)))
                .ToListAsync();

            if (!servicesWithIntervals.Any()) return;

            int? vehicleId = job.VehicleId;
            if (!vehicleId.HasValue && job.ClientId.HasValue)
            {
                var vehicle = await _context.Vehicles
                    .FirstOrDefaultAsync(v => v.ClientId == job.ClientId.Value && v.PlateNumber == job.CarPlate && !v.IsDeleted)
                    ?? await _context.Vehicles.FirstOrDefaultAsync(v => v.ClientId == job.ClientId.Value && !v.IsDeleted);

                if (vehicle != null)
                {
                    vehicleId = vehicle.Id;
                    job.VehicleId = vehicle.Id;
                }
            }

            if (!vehicleId.HasValue || !job.ClientId.HasValue) return;

            var baseDate = job.ClosedDate ?? _clock.UtcNow;

            foreach (var ws in servicesWithIntervals)
            {
                var existingReminder = await _context.ServiceReminders
                    .FirstOrDefaultAsync(r => r.VehicleId == vehicleId.Value &&
                                              r.WorkshopServiceId == ws.Id &&
                                              r.Status == ReminderStatus.Pending &&
                                              !r.IsDeleted);

                var dueDate = ws.RepeatIntervalMonths.HasValue && ws.RepeatIntervalMonths > 0
                    ? baseDate.AddMonths(ws.RepeatIntervalMonths.Value)
                    : baseDate.AddMonths(6);

                int? dueMileage = (ws.RepeatIntervalKm.HasValue && ws.RepeatIntervalKm > 0 && job.Odometer.HasValue)
                    ? job.Odometer.Value + ws.RepeatIntervalKm.Value
                    : null;

                if (existingReminder != null)
                {
                    existingReminder.DueDate = dueDate;
                    existingReminder.DueMileage = dueMileage;
                    existingReminder.SourceJobCardId = job.Id;
                    existingReminder.LastUpdate = _clock.UtcNow;
                }
                else
                {
                    _context.ServiceReminders.Add(new ServiceReminder
                    {
                        VehicleId = vehicleId.Value,
                        ClientId = job.ClientId.Value,
                        WorkshopServiceId = ws.Id,
                        SourceJobCardId = job.Id,
                        DueDate = dueDate,
                        DueMileage = dueMileage,
                        Status = ReminderStatus.Pending,
                        InsertDate = _clock.UtcNow
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ServiceReminders] Auto-creation failed for JobCard {job.Id}: {ex.Message}");
        }
    }
}
