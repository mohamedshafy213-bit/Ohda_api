using Contracts.DTOs.HR;
using Contracts.Interfaces.Services;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.Filters;
using Service_API.Services;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class EmployeeController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IBranchClock _clock;

    public EmployeeController(RepositoryContext context, IBranchClock? clock = null)
    {
        _context = context;
        _clock = clock ?? new BranchClock(context);
    }

    // ==========================================
    // 1. Employees Management
    // ==========================================

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] bool onlyActive = false)
    {
        var query = _context.Employees.Include(e => e.User).Where(e => !e.IsDeleted);
        if (onlyActive)
        {
            query = query.Where(e => e.IsActive);
        }

        var list = await query
            .OrderBy(e => e.Name)
            .Select(e => new EmployeeDto
            {
                Id = e.Id,
                Name = e.Name,
                Phone = e.Phone,
                JobTitle = e.JobTitle,
                HireDate = e.HireDate,
                BaseSalary = e.BaseSalary,
                CommissionRate = e.CommissionRate,
                AnnualPaidLeaveDays = e.AnnualPaidLeaveDays,
                IsActive = e.IsActive,
                NationalId = e.NationalId,
                Notes = e.Notes,
                BranchId = e.BranchId,
                SalaryType = e.SalaryType,
                UserId = e.UserId,
                UserName = e.User != null ? e.User.Username : null,
                UserPersonName = e.User != null ? e.User.PersonName : null,
                InsertDate = e.InsertDate ?? DateTime.UtcNow
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<EmployeeDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب قائمة الموظفين بنجاح",
            Objects = list
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById([FromRoute] int id)
    {
        var emp = await _context.Employees
            .Include(e => e.User)
            .FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (emp == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الموظف غير موجود." });

        return Ok(new SingleObjectResponseModel<EmployeeDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات الموظف بنجاح",
            SingleObject = new EmployeeDto
            {
                Id = emp.Id,
                Name = emp.Name,
                Phone = emp.Phone,
                JobTitle = emp.JobTitle,
                HireDate = emp.HireDate,
                BaseSalary = emp.BaseSalary,
                CommissionRate = emp.CommissionRate,
                AnnualPaidLeaveDays = emp.AnnualPaidLeaveDays,
                IsActive = emp.IsActive,
                NationalId = emp.NationalId,
                Notes = emp.Notes,
                BranchId = emp.BranchId,
                SalaryType = emp.SalaryType,
                UserId = emp.UserId,
                UserName = emp.User?.Username,
                UserPersonName = emp.User?.PersonName,
                InsertDate = emp.InsertDate ?? DateTime.UtcNow
            }
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] EmployeeCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم الموظف مطلوب." });

        if (!string.IsNullOrWhiteSpace(dto.Phone))
        {
            var p = dto.Phone.Trim();
            var checkDigits = p.StartsWith("+") ? p[1..] : p;
            if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
        }

        if (!string.IsNullOrWhiteSpace(dto.NationalId))
        {
            var nid = dto.NationalId.Trim();
            if (nid.Length != 14 || !nid.All(char.IsDigit))
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الرقم القومي غير صالح. يجب أن يتكون من 14 رقماً بالضبط وبدون حروف أو رموز." });
        }

        bool isSuperAdmin = User.IsInRole("SuperAdmin") || string.Equals(User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value, "SuperAdmin", StringComparison.OrdinalIgnoreCase);
        int targetBranch = (isSuperAdmin && dto.BranchId.HasValue && dto.BranchId.Value > 0) ? dto.BranchId.Value : GetCurrentBranchId();

        var emp = new Employee
        {
            Name = dto.Name.Trim(),
            Phone = dto.Phone?.Trim(),
            JobTitle = string.IsNullOrWhiteSpace(dto.JobTitle) ? "فني صيانة" : dto.JobTitle.Trim(),
            HireDate = dto.HireDate ?? DateTime.UtcNow,
            BaseSalary = dto.BaseSalary,
            CommissionRate = dto.CommissionRate,
            AnnualPaidLeaveDays = Math.Clamp(dto.AnnualPaidLeaveDays, 0, 365),
            IsActive = dto.IsActive,
            NationalId = dto.NationalId?.Trim(),
            Notes = dto.Notes?.Trim(),
            BranchId = targetBranch,
            SalaryType = dto.SalaryType,
            UserId = dto.UserId > 0 ? dto.UserId : null,
            InsertDate = DateTime.UtcNow
        };

        await _context.Employees.AddAsync(emp);
        await _context.SaveChangesAsync();

        if (emp.UserId.HasValue)
        {
            await _context.Entry(emp).Reference(e => e.User).LoadAsync();
        }

        return Ok(new SingleObjectResponseModel<EmployeeDto>
        {
            IsDone = true,
            ReturnMessage = "تم إضافة الموظف بنجاح",
            SingleObject = new EmployeeDto
            {
                Id = emp.Id,
                Name = emp.Name,
                Phone = emp.Phone,
                JobTitle = emp.JobTitle,
                HireDate = emp.HireDate,
                BaseSalary = emp.BaseSalary,
                CommissionRate = emp.CommissionRate,
                AnnualPaidLeaveDays = emp.AnnualPaidLeaveDays,
                IsActive = emp.IsActive,
                NationalId = emp.NationalId,
                Notes = emp.Notes,
                BranchId = emp.BranchId,
                SalaryType = emp.SalaryType,
                UserId = emp.UserId,
                UserName = emp.User?.Username,
                UserPersonName = emp.User?.PersonName,
                InsertDate = emp.InsertDate ?? DateTime.UtcNow
            }
        });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] EmployeeUpdateDto dto)
    {
        var emp = await _context.Employees.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (emp == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الموظف غير موجود." });

        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم الموظف مطلوب." });

        if (!string.IsNullOrWhiteSpace(dto.Phone))
        {
            var p = dto.Phone.Trim();
            var checkDigits = p.StartsWith("+") ? p[1..] : p;
            if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
        }

        if (!string.IsNullOrWhiteSpace(dto.NationalId))
        {
            var nid = dto.NationalId.Trim();
            if (nid.Length != 14 || !nid.All(char.IsDigit))
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الرقم القومي غير صالح. يجب أن يتكون من 14 رقماً بالضبط وبدون حروف أو رموز." });
        }

        emp.Name = dto.Name.Trim();
        emp.Phone = dto.Phone?.Trim();
        emp.JobTitle = dto.JobTitle.Trim();
        if (dto.HireDate.HasValue) emp.HireDate = dto.HireDate.Value;
        emp.BaseSalary = dto.BaseSalary;
        emp.CommissionRate = dto.CommissionRate;
        emp.AnnualPaidLeaveDays = Math.Clamp(dto.AnnualPaidLeaveDays, 0, 365);
        emp.IsActive = dto.IsActive;
        emp.NationalId = dto.NationalId?.Trim();
        emp.Notes = dto.Notes?.Trim();
        emp.SalaryType = dto.SalaryType;
        emp.UserId = dto.UserId > 0 ? dto.UserId : null;
        emp.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم تحديث بيانات الموظف بنجاح" });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        var emp = await _context.Employees.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (emp == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الموظف غير موجود." });

        emp.IsDeleted = true;
        emp.LastUpdate = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم حذف الموظف بنجاح" });
    }

    // ==========================================
    // 2. Attendance
    // ==========================================

    [HttpGet("attendance")]
    public async Task<IActionResult> GetAttendance([FromQuery] DateTime? date = null)
    {
        var branchId = GetCurrentBranchId();
        var targetDate = date?.Date ?? await _clock.GetLocalTodayAsync(branchId);

        var employees = await _context.Employees
            .Where(e => !e.IsDeleted && e.IsActive)
            .OrderBy(e => e.Name)
            .ToListAsync();

        var records = await _context.EmployeeAttendances
            .Where(a => a.AttendanceDate == targetDate && !a.IsDeleted)
            .ToDictionaryAsync(a => a.EmployeeId);

        var result = employees.Select(e =>
        {
            records.TryGetValue(e.Id, out var att);
            return new AttendanceRecordDto
            {
                Id = att?.Id ?? 0,
                EmployeeId = e.Id,
                EmployeeName = e.Name,
                JobTitle = e.JobTitle,
                AttendanceDate = targetDate,
                Status = att?.Status ?? AttendanceStatus.Present,
                CheckInTime = att == null ? "09:00" : att.CheckInTime,
                CheckOutTime = att == null ? "18:00" : att.CheckOutTime,
                Notes = att?.Notes,
                LateMinutes = att?.LateMinutes ?? 0,
                EarlyLeaveMinutes = att?.EarlyLeaveMinutes ?? 0,
                WorkedHours = att?.WorkedHours ?? 9,
                OvertimeHours = att?.OvertimeHours ?? 0,
                EnteredBy = att?.EnteredBy
            };
        }).ToList();

        return Ok(new ListOfObjectsResponseModel<AttendanceRecordDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب كشف الحضور بنجاح",
            Objects = result
        });
    }

    [HttpPost("attendance/scan")]
    public async Task<IActionResult> ScanAttendance([FromBody] AttendanceScanDto dto)
    {
        if (dto.Type != "ohda-person" || dto.Version != 1 ||
            (dto.Kind != "employee" && dto.Kind != "user") ||
            !long.TryParse(dto.Id, out var personId) || personId <= 0 ||
            (dto.Action != "checkIn" && dto.Action != "checkOut"))
            return BadRequest(new { isDone = false, returnMessage = "رمز QR أو نوع الحركة غير صالح" });

        // Use the resolved tenant, not an unverified branch supplied by a scan.
        var branchId = _context.CurrentBranchId;
        if (!branchId.HasValue || branchId.Value <= 0) return Forbid();
        var matches = await _context.Employees.Where(e => e.BranchId == branchId.Value &&
            !e.IsDeleted && e.IsActive && (dto.Kind == "employee" ? e.Id == personId : e.UserId == personId))
            .Take(2).ToListAsync();
        if (matches.Count != 1)
            return BadRequest(new { isDone = false, returnMessage = "البطاقة غير مرتبطة بموظف نشط واحد في الفرع الحالي" });
        var employee = matches[0];
        var now = await _clock.GetLocalNowAsync(branchId.Value);
        var day = now.Date;

        return await _context.Database.CreateExecutionStrategy().ExecuteAsync<IActionResult>(async () =>
        {
            _context.ChangeTracker.Clear();
            // Serializable isolation prevents concurrent scans from inserting or
            // updating the same daily attendance independently.
            await using var transaction = _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
                : null;
            var attendance = await _context.EmployeeAttendances.FirstOrDefaultAsync(a =>
                a.BranchId == branchId.Value && a.EmployeeId == employee.Id && a.AttendanceDate == day && !a.IsDeleted);
            if (attendance != null && attendance.Status is not (AttendanceStatus.Present or AttendanceStatus.Late))
                return Conflict(new { isDone = false, returnMessage = "يوجد غياب أو إجازة مسجلة. راجع مسؤول الحضور أولاً" });
            var duplicate = dto.Action == "checkIn"
                ? !string.IsNullOrWhiteSpace(attendance?.CheckInTime)
                : !string.IsNullOrWhiteSpace(attendance?.CheckOutTime);
            if (!duplicate)
            {
                if (dto.Action == "checkOut" &&
                    (attendance == null || !TimeSpan.TryParse(attendance.CheckInTime, out var start) || now.TimeOfDay <= start))
                    return Conflict(new { isDone = false, returnMessage = "يجب تسجيل الحضور أولاً قبل الانصراف في نفس اليوم" });
                if (attendance == null)
                {
                    attendance = new EmployeeAttendance { EmployeeId = employee.Id, BranchId = branchId.Value, AttendanceDate = day };
                    _context.EmployeeAttendances.Add(attendance);
                }
                if (dto.Action == "checkIn") attendance.CheckInTime = now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                else attendance.CheckOutTime = now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                attendance.EnteredBy = User.Identity?.Name;
                attendance.LastUpdate = _clock.UtcNow;
                ApplyAttendanceMetrics(attendance);
                attendance.Status = attendance.LateMinutes > 0 ? AttendanceStatus.Late : AttendanceStatus.Present;
                await _context.SaveChangesAsync();
            }
            if (transaction != null) await transaction.CommitAsync();
            return Ok(new {
                isDone = true,
                returnMessage = duplicate ? "تم تسجيل هذه الحركة من قبل" : "تم تسجيل الحركة بنجاح",
                singleObject = new { employeeId = employee.Id, employeeName = employee.Name,
                    date = day.ToString("yyyy-MM-dd"), duplicate, action = dto.Action,
                    checkInTime = attendance!.CheckInTime, checkOutTime = attendance.CheckOutTime }
            });
        });
    }

    [HttpPost("attendance")]
    public async Task<IActionResult> SaveAttendanceBatch([FromBody] AttendanceBatchDto dto)
    {
        var targetDate = dto.Date.Date;

        foreach (var item in dto.Records)
        {
            if (item.Status is AttendanceStatus.Absent or AttendanceStatus.OnLeave or AttendanceStatus.PaidLeave or AttendanceStatus.UnpaidLeave)
            {
                var hasBooking = await _context.Bookings.AnyAsync(b => b.BranchId == GetCurrentBranchId() && !b.IsDeleted &&
                    b.TechnicianEmployeeId == item.EmployeeId && b.BookingDate.Date == targetDate && b.Status != BookingStatus.Cancelled);
                var hasJobCard = await _context.JobCardServices.AnyAsync(s => s.TechnicianId == item.EmployeeId && !s.IsDeleted &&
                    s.JobCard != null && !s.JobCard.IsDeleted && s.JobCard.Booking != null && s.JobCard.Booking.BookingDate.Date == targetDate &&
                    s.JobCard.Status != JobCardStatus.Cancelled);
                if (hasBooking || hasJobCard)
                    return Conflict(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "هذا الموظف لديه حجز أو أمر شغل في هذا اليوم. أعد إسناد العمل أولاً ثم سجّل الغياب أو الإجازة." });
            }

            var existing = await _context.EmployeeAttendances
                .FirstOrDefaultAsync(a => a.EmployeeId == item.EmployeeId && a.AttendanceDate == targetDate && !a.IsDeleted);

            if (existing != null)
            {
                existing.Status = item.Status;
                existing.CheckInTime = item.CheckInTime;
                existing.CheckOutTime = item.CheckOutTime;
                existing.Notes = item.Notes;
                existing.EnteredBy = User.Identity?.Name;
                ApplyAttendanceMetrics(existing);
                existing.LastUpdate = DateTime.UtcNow;
            }
            else
            {
                var att = new EmployeeAttendance
                {
                    EmployeeId = item.EmployeeId,
                    BranchId = GetCurrentBranchId(),
                    AttendanceDate = targetDate,
                    Status = item.Status,
                    CheckInTime = item.CheckInTime,
                    CheckOutTime = item.CheckOutTime,
                    EnteredBy = User.Identity?.Name,
                    Notes = item.Notes,
                    InsertDate = DateTime.UtcNow
                };
                ApplyAttendanceMetrics(att);
                await _context.EmployeeAttendances.AddAsync(att);
            }
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم حفظ كشف الحضور والانصراف بنجاح" });
    }

    private static void ApplyAttendanceMetrics(EmployeeAttendance attendance)
    {
        if (attendance.Status is AttendanceStatus.Absent or AttendanceStatus.OnLeave or AttendanceStatus.PaidLeave or AttendanceStatus.UnpaidLeave)
        {
            attendance.LateMinutes = 0;
            attendance.EarlyLeaveMinutes = 0;
            attendance.WorkedHours = 0;
            attendance.OvertimeHours = 0;
            return;
        }
        var shiftStart = new TimeSpan(9, 0, 0);
        var shiftEnd = new TimeSpan(18, 0, 0);
        var hasIn = TimeSpan.TryParse(attendance.CheckInTime, out var checkIn);
        var hasOut = TimeSpan.TryParse(attendance.CheckOutTime, out var checkOut);
        attendance.LateMinutes = hasIn ? Math.Max(0, (int)(checkIn - shiftStart).TotalMinutes) : 0;
        attendance.EarlyLeaveMinutes = hasOut ? Math.Max(0, (int)(shiftEnd - checkOut).TotalMinutes) : 0;
        var hours = hasIn && hasOut && checkOut > checkIn ? (decimal)(checkOut - checkIn).TotalHours : 0;
        attendance.WorkedHours = Math.Round(hours, 2);
        attendance.OvertimeHours = Math.Round(Math.Max(0, hours - 9m), 2);
    }

    // ==========================================
    // 3. Payroll (مسير الرواتب)
    // ==========================================

    [HttpGet("payroll")]
    public async Task<IActionResult> GetPayroll([FromQuery] int? month = null, [FromQuery] int? year = null)
    {
        var now = DateTime.UtcNow;
        var m = month ?? now.Month;
        var y = year ?? now.Year;

        var list = await _context.Payrolls
            .Include(p => p.Employee)
            .Where(p => p.Month == m && p.Year == y && !p.IsDeleted)
            .OrderBy(p => p.Employee!.Name)
            .Select(p => new PayrollDto
            {
                Id = p.Id,
                EmployeeId = p.EmployeeId,
                EmployeeName = p.Employee!.Name,
                JobTitle = p.Employee!.JobTitle,
                Month = p.Month,
                Year = p.Year,
                SalaryType = p.SalaryType,
                DaysWorked = p.DaysWorked,
                DailyRate = p.DailyRate,
                BaseSalary = p.BaseSalary,
                BonusAmount = p.BonusAmount,
                CommissionAmount = p.CommissionAmount,
                DeductionsAmount = p.DeductionsAmount,
                AdvancesAmount = p.AdvancesAmount,
                NetSalary = p.NetSalary,
                PaidAmount = p.PaidAmount,
                IsPaid = p.IsPaid,
                PaymentDate = p.PaymentDate,
                PaymentMethod = p.PaymentMethod,
                ExpenseId = p.ExpenseId,
                Notes = p.Notes
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<PayrollDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب مسير الرواتب بنجاح",
            Objects = list
        });
    }

    [HttpPost("payroll/generate")]
    public async Task<IActionResult> GeneratePayroll([FromBody] PayrollGenerateDto dto)
    {
        var employees = await _context.Employees
            .Where(e => !e.IsDeleted && e.IsActive)
            .ToListAsync();
        var openLoansList = await _context.EmployeeLoans
            .Where(x => x.Status == "Active" && !x.IsDeleted && employees.Select(e => e.Id).Contains(x.EmployeeId))
            .ToListAsync();
        var openLoans = openLoansList.GroupBy(x => x.EmployeeId).ToDictionary(x => x.Key, x => x.First());

        var existingPayrolls = await _context.Payrolls
            .Where(p => p.Month == dto.Month && p.Year == dto.Year && !p.IsDeleted)
            .ToDictionaryAsync(p => p.EmployeeId);

        var startDate = new DateTime(dto.Year, dto.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var endDate = startDate.AddMonths(1);

        var createdCount = 0;
        foreach (var emp in employees)
        {
            if (!existingPayrolls.ContainsKey(emp.Id))
            {
                decimal baseSalary;
                int daysWorked = 0;
                decimal dailyRate = 0;
                decimal loanInstallment = 0;
                string notes;

                if (emp.SalaryType == SalaryType.Daily)
                {
                    dailyRate = emp.BaseSalary;
                    daysWorked = await _context.EmployeeAttendances
                        .CountAsync(a => a.EmployeeId == emp.Id && !a.IsDeleted &&
                                         a.AttendanceDate >= startDate && a.AttendanceDate < endDate &&
                                         (a.Status == AttendanceStatus.Present || a.Status == AttendanceStatus.Late || a.Status == AttendanceStatus.PaidLeave));
                    baseSalary = daysWorked * dailyRate;
                    notes = $"أجر يومي: {daysWorked} يوم عمل × {dailyRate:N0} ج.م";
                }
                else
                {
                    baseSalary = emp.BaseSalary;
                    notes = $"مسير راتب شهري {dto.Month}/{dto.Year}";
                }

                var unpaidDays = emp.SalaryType == SalaryType.Monthly
                    ? await _context.EmployeeAttendances.CountAsync(a => a.EmployeeId == emp.Id && !a.IsDeleted &&
                        a.AttendanceDate >= startDate && a.AttendanceDate < endDate &&
                        (a.Status == AttendanceStatus.UnpaidLeave || a.Status == AttendanceStatus.Absent))
                    : 0;
                var unpaidLeaveDeduction = emp.SalaryType == SalaryType.Monthly ? Math.Round(baseSalary / 30m * unpaidDays, 2) : 0m;

                if (openLoans.TryGetValue(emp.Id, out var activeLoan))
                    loanInstallment = PayrollMath.ProposeLoanInstallment(activeLoan.MonthlyInstallment, activeLoan.RemainingBalance, Math.Max(0m, baseSalary - unpaidLeaveDeduction));

                var payroll = new Payroll
                {
                    EmployeeId = emp.Id,
                    Month = dto.Month,
                    Year = dto.Year,
                    SalaryType = emp.SalaryType,
                    DaysWorked = daysWorked,
                    DailyRate = dailyRate,
                    BaseSalary = baseSalary,
                    BonusAmount = 0,
                    CommissionAmount = 0,
                    DeductionsAmount = unpaidLeaveDeduction,
                    AdvancesAmount = loanInstallment,
                    NetSalary = baseSalary - unpaidLeaveDeduction - loanInstallment,
                    IsPaid = false,
                    Notes = notes,
                    InsertDate = DateTime.UtcNow
                };
                await _context.Payrolls.AddAsync(payroll);
                createdCount++;
            }
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم توليد مسير الرواتب لعدد {createdCount} موظف لشهر {dto.Month}/{dto.Year}"
        });
    }

    [HttpPut("payroll/{id}")]
    public async Task<IActionResult> UpdatePayroll([FromRoute] int id, [FromBody] PayrollDto dto)
    {
        var payroll = await _context.Payrolls.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted);
        if (payroll == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سجل الراتب غير موجود." });

        if (payroll.IsPaid)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن تعديل راتب تم صرفه وتسجيله في المصروفات." });

        if (dto.BonusAmount < 0 || dto.CommissionAmount < 0 || dto.DeductionsAmount < 0 || dto.AdvancesAmount < 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يجب أن تكون بنود الراتب غير سالبة." });

        if (dto.AdvancesAmount > 0)
        {
            var loanBalance = await _context.EmployeeLoans.Where(x => x.EmployeeId == payroll.EmployeeId && x.Status == "Active" && !x.IsDeleted)
                .Select(x => (decimal?)x.RemainingBalance).FirstOrDefaultAsync() ?? 0;
            if (dto.AdvancesAmount > loanBalance)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "قسط السلفة لا يمكن أن يتجاوز رصيد سلفة نشطة." });
        }

        if (!PayrollMath.TryCalculateNet(payroll.BaseSalary, dto.BonusAmount, dto.CommissionAmount, dto.DeductionsAmount, dto.AdvancesAmount, out var calculatedNet))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن أن يكون صافي الراتب سالباً. قلل الخصومات أو قسط السلفة." });

        payroll.BonusAmount = dto.BonusAmount;
        payroll.CommissionAmount = dto.CommissionAmount;
        payroll.DeductionsAmount = dto.DeductionsAmount;
        payroll.AdvancesAmount = dto.AdvancesAmount;
        payroll.NetSalary = calculatedNet;
        payroll.Notes = dto.Notes;
        payroll.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم تحديث بنود الراتب وصافي المبلغ بنجاح" });
    }

    [HttpPost("payroll/pay")]
    [PostingGate]
    public async Task<IActionResult> PaySalary([FromBody] PayrollPayDto dto)
    {
        await using var postingTransaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var payroll = await _context.Payrolls
            .Include(p => p.Employee)
            .FirstOrDefaultAsync(p => p.Id == dto.PayrollId && !p.IsDeleted);

        if (payroll == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "سجل الراتب غير موجود." });

        if (payroll.IsPaid)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "هذا الراتب مسجل كمدفوع بالفعل." });

        var userName = User.Identity?.Name ?? "Admin";
        var branchId = payroll.BranchId > 0 ? payroll.BranchId : GetCurrentBranchId();
        var (effectiveBusinessUtc, _, _, businessDayDrawer) =
            await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId);
        var payDate = businessDayDrawer?.IsBackdatedWorkingDay == true
            ? effectiveBusinessUtc
            : dto.PaymentDate ?? _clock.UtcNow;

        if (payroll.NetSalary < 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن صرف راتب بصافي سالب؛ صحح بنود الخصم أولاً." });

        var amountToPay = dto.Amount is > 0 ? dto.Amount.Value : payroll.NetSalary - payroll.PaidAmount;
        var remainingDue = payroll.NetSalary - payroll.PaidAmount;
        if (amountToPay <= 0 || amountToPay > remainingDue)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"مبلغ الصرف يجب أن يكون بين 0.01 و{remainingDue:N2} ج.م." });
        var salarySplits = (dto.Splits ?? new()).Where(s => s.Amount > 0).ToList();
        if (salarySplits.Count == 0) salarySplits.Add(new Contracts.DTOs.Finance.PaymentSplitDto { Method = dto.PaymentMethod, Amount = amountToPay });
        if (Math.Abs(salarySplits.Sum(s => s.Amount) - amountToPay) > 0.01m)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مجموع طرق الدفع يجب أن يساوي مبلغ الصرف." });

        // Partial payments keep the remaining due on this payroll row.
        payroll.PaidAmount += amountToPay;
        payroll.IsPaid = payroll.PaidAmount >= payroll.NetSalary;
        payroll.PaymentDate = payDate;
        payroll.PaymentMethod = salarySplits[0].Method;
        payroll.LastUpdate = DateTime.UtcNow;

        // 2. Automatically record this Salary as an Expense in the Expense table!
        var expense = new Expense
        {
            BranchId = branchId,
            ExpenseType = ExpenseType.Salaries,
            Amount = amountToPay,
            ExpenseDate = payDate,
            PaymentMethod = salarySplits[0].Method,
            SupplierName = payroll.Employee?.Name ?? "موظف",
            InvoiceNumber = $"PAY-{payroll.Year}{payroll.Month:D2}-EMP{payroll.EmployeeId}-P{payroll.PaidAmount:0.00}",
            Notes = $"صرف راتب شهر {payroll.Month}/{payroll.Year} للموظف: {payroll.Employee?.Name} ({payroll.Employee?.JobTitle})",
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };
        await _context.Expenses.AddAsync(expense);

        // 3. Financial account deduction & transaction
        if (amountToPay > 0)
        {
            var activeDrawer = await _context.DailyClosings.FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
            foreach (var split in salarySplits)
            {
                var targetAccountType = split.Method is PaymentMethod.BankTransfer or PaymentMethod.Card ? FinancialAccountType.BankAccount
                    : split.Method == PaymentMethod.InstaPay ? FinancialAccountType.InstaPay : FinancialAccountType.CashBox;
                var account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetAccountType && !a.IsDeleted);
                if (account == null) return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يوجد حساب نشط لطريقة الدفع المحددة." });
                if (account.AccountType == FinancialAccountType.CashBox && account.CurrentBalance < split.Amount)
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = $"رصيد درج الكاش والخزينة غير كافٍ. الرصيد المتاح: {account.CurrentBalance:N2} ج.م والمطلوب: {split.Amount:N2} ج.م"
                    });
                }

                var balBefore = account.CurrentBalance;
                account.CurrentBalance -= split.Amount;

                var finTx = new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = account.Id,
                    Expense = expense,
                    TransactionType = FinancialTransactionType.Expense,
                    Amount = split.Amount,
                    BalanceBefore = balBefore,
                    BalanceAfter = account.CurrentBalance,
                    TransactionDate = payDate,
                    Reference = $"صرف راتب شهر {payroll.Month}/{payroll.Year} - {payroll.Employee?.Name}",
                    Notes = $"طريقة الصرف: {split.Method}",
                    UserName = userName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.FinancialTransactions.AddAsync(finTx);
                if (targetAccountType == FinancialAccountType.CashBox && activeDrawer != null)
                {
                    activeDrawer.TotalCashOut += split.Amount;
                    activeDrawer.ExpectedCash -= split.Amount;
                    activeDrawer.LastUpdate = DateTime.UtcNow;
                }
            }
        }

        await _context.SaveChangesAsync();

        // 5. Link ExpenseId to Payroll
        payroll.ExpenseId = expense.Id;
        if (payroll.IsPaid && payroll.AdvancesAmount > 0)
        {
            var loan = await _context.EmployeeLoans.FirstOrDefaultAsync(x => x.EmployeeId == payroll.EmployeeId && x.Status == "Active" && !x.IsDeleted);
            if (loan == null || loan.RemainingBalance < payroll.AdvancesAmount)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تعذر تسوية قسط السلفة بسبب عدم تطابق رصيد السلفة." });
            loan.RemainingBalance -= payroll.AdvancesAmount;
            if (loan.RemainingBalance == 0) loan.Status = "FullyRepaid";
            _context.EmployeeLoanInstallments.Add(new EmployeeLoanInstallment { BranchId = branchId, EmployeeLoanId = loan.Id,
                Amount = payroll.AdvancesAmount, InstallmentDate = payDate, PaymentMethod = dto.PaymentMethod, Type = "PayrollDeduction",
                Notes = $"قسط سلفة من راتب {payroll.Month}/{payroll.Year}", InsertDate = DateTime.UtcNow });
        }
        await _context.SaveChangesAsync();
        await postingTransaction.CommitAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم صرف {amountToPay:N2} ج.م من الراتب بنجاح. المتبقي: {Math.Max(0, payroll.NetSalary - payroll.PaidAmount):N2} ج.م."
        });
    }

    [HttpPost("quick-pay")]
    [PostingGate]
    public async Task<IActionResult> QuickPayEmployee([FromBody] EmployeeQuickPayDto dto)
    {
        await using var postingTransaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var emp = await _context.Employees.FirstOrDefaultAsync(e => e.Id == dto.EmployeeId && !e.IsDeleted);
        if (emp == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الموظف غير موجود." });

        int branchId = emp.BranchId > 0 ? emp.BranchId : GetCurrentBranchId();
        var now = _clock.UtcNow;
        int m = dto.Month > 0 ? dto.Month : now.Month;
        int y = dto.Year > 0 ? dto.Year : now.Year;
        var (effectiveBusinessUtc, _, _, businessDayDrawer) =
            await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId);
        var payDate = businessDayDrawer?.IsBackdatedWorkingDay == true
            ? effectiveBusinessUtc
            : dto.PaymentDate ?? now;
        var userName = User.Identity?.Name ?? "Admin";

        // Find or create payroll record for this employee and month
        var payroll = await _context.Payrolls
            .FirstOrDefaultAsync(p => p.EmployeeId == emp.Id && p.Month == m && p.Year == y && !p.IsDeleted);

        if (payroll != null && payroll.IsPaid)
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"تم صرف راتب شهر {m}/{y} لهذا الموظف بالفعل مسبقاً." });
        }

        // Calculate commissions earned on job cards in this month
        var jobServices = await _context.JobCardServices
            .Include(s => s.JobCard)
            .Where(s => s.TechnicianId == emp.Id && !s.IsDeleted &&
                        s.JobCard != null && !s.JobCard.IsDeleted && s.JobCard.Status != JobCardStatus.Cancelled &&
                        s.JobCard.InsertDate.HasValue && s.JobCard.InsertDate.Value.Month == m && s.JobCard.InsertDate.Value.Year == y)
            .ToListAsync();
        decimal totalCommissions = jobServices.Sum(s => s.CommissionAmount);

        decimal baseSalary = emp.BaseSalary;
        int daysWorked = 0;
        decimal dailyRate = 0;

        if (emp.SalaryType == SalaryType.Daily)
        {
            dailyRate = emp.BaseSalary;
            var startDate = new DateTime(y, m, 1, 0, 0, 0, DateTimeKind.Utc);
            var endDate = startDate.AddMonths(1);
            daysWorked = await _context.EmployeeAttendances
                .CountAsync(a => a.EmployeeId == emp.Id && !a.IsDeleted &&
                                 a.AttendanceDate >= startDate && a.AttendanceDate < endDate &&
                                 (a.Status == AttendanceStatus.Present || a.Status == AttendanceStatus.Late));
            baseSalary = daysWorked * dailyRate;
        }

        decimal dueTotal = baseSalary + totalCommissions;
        decimal payAmount = dto.Amount > 0 ? dto.Amount : dueTotal;
        if (payAmount < 0 || payAmount > dueTotal)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مبلغ الصرف غير صالح؛ يجب ألا يتجاوز صافي مستحقات الموظف وألا يكون سالباً." });
        var requestedSplits = (dto.Splits ?? new()).Where(s => s.Amount > 0).ToList();
        if (requestedSplits.Count > 0 && Math.Abs(requestedSplits.Sum(s => s.Amount) - payAmount) > 0.01m)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مجموع طرق الدفع يجب أن يساوي مبلغ الراتب المطلوب صرفه." });

        if (payroll == null)
        {
            payroll = new Payroll
            {
                BranchId = branchId,
                EmployeeId = emp.Id,
                Month = m,
                Year = y,
                SalaryType = emp.SalaryType,
                DaysWorked = daysWorked,
                DailyRate = dailyRate,
                BaseSalary = baseSalary,
                CommissionAmount = totalCommissions,
                NetSalary = payAmount,
                IsPaid = true,
                PaymentDate = payDate,
                PaymentMethod = requestedSplits.FirstOrDefault()?.Method ?? dto.PaymentMethod,
                Notes = dto.Notes ?? (emp.SalaryType == SalaryType.Daily ? $"أجر باليومية: {daysWorked} يوم عمل × {dailyRate:N0} ج.م" : $"راتب شهر {m}/{y}"),
                InsertDate = DateTime.UtcNow
            };
            await _context.Payrolls.AddAsync(payroll);
        }
        else
        {
            payroll.IsPaid = true;
            payroll.PaymentDate = payDate;
            payroll.PaymentMethod = requestedSplits.FirstOrDefault()?.Method ?? dto.PaymentMethod;
            payroll.CommissionAmount = totalCommissions;
            payroll.NetSalary = payAmount;
            if (emp.SalaryType == SalaryType.Daily && payroll.DaysWorked == 0)
            {
                payroll.DaysWorked = daysWorked;
                payroll.DailyRate = dailyRate;
                payroll.BaseSalary = baseSalary;
            }
            payroll.Notes = dto.Notes ?? payroll.Notes;
            payroll.LastUpdate = DateTime.UtcNow;
        }

        // Create Expense of type Salaries
        var expense = new Expense
        {
            BranchId = branchId,
            ExpenseType = ExpenseType.Salaries,
            Amount = payAmount,
            ExpenseDate = payDate,
            PaymentMethod = dto.PaymentMethod,
            SupplierName = emp.Name,
            InvoiceNumber = $"PAY-{y}{m:D2}-EMP{emp.Id}",
            Notes = string.IsNullOrWhiteSpace(dto.Notes)
                ? $"صرف راتب ومستحقات شهر {m}/{y} للموظف: {emp.Name} ({emp.JobTitle})"
                : dto.Notes,
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };
        await _context.Expenses.AddAsync(expense);

        // Financial account deduction supporting Splits
        if (payAmount > 0)
        {
            var salarySplits = (dto.Splits != null && dto.Splits.Any(s => s.Amount > 0))
                ? dto.Splits.Where(s => s.Amount > 0).ToList()
                : new List<Contracts.DTOs.Finance.PaymentSplitDto>
                {
                    new Contracts.DTOs.Finance.PaymentSplitDto
                    {
                        Method = dto.PaymentMethod,
                        Amount = payAmount
                    }
                };

            var activeDrawer = await _context.DailyClosings
                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

            foreach (var split in salarySplits)
            {
                var targetAccountType = (split.Method == PaymentMethod.BankTransfer || split.Method == PaymentMethod.Card)
                    ? FinancialAccountType.BankAccount
                    : (split.Method == PaymentMethod.InstaPay)
                        ? FinancialAccountType.InstaPay
                        : FinancialAccountType.CashBox;

                var account = await _context.FinancialAccounts
                    .FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetAccountType && !a.IsDeleted);

                if (account == null)
                    return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يوجد حساب نشط لطريقة دفع الراتب المحددة." });

                if (account != null)
                {
                    if (account.AccountType == FinancialAccountType.CashBox && account.CurrentBalance < split.Amount)
                    {
                        return BadRequest(new SingleObjectResponseModel
                        {
                            IsDone = false,
                            ReturnMessage = $"رصيد درج الكاش والخزينة غير كافٍ لصرف جزء الراتب نقداً. الرصيد المتاح: {account.CurrentBalance:N2} ج.م والمطلوب: {split.Amount:N2} ج.م"
                        });
                    }

                    var balBefore = account.CurrentBalance;
                    account.CurrentBalance -= split.Amount;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = branchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Expense,
                        Amount = split.Amount,
                        BalanceBefore = balBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = payDate,
                        Reference = $"صرف راتب {emp.Name} - {m}/{y}",
                        Notes = $"طريقة الدفع: {split.Method}",
                        UserName = userName,
                        InsertDate = DateTime.UtcNow
                    };
                    await _context.FinancialTransactions.AddAsync(finTx);
                }

                if ((split.Method == PaymentMethod.Cash || targetAccountType == FinancialAccountType.CashBox) && activeDrawer != null)
                {
                    activeDrawer.TotalCashOut += split.Amount;
                    activeDrawer.ExpectedCash -= split.Amount;
                    activeDrawer.LastUpdate = DateTime.UtcNow;
                }
            }
        }

        await _context.SaveChangesAsync();
        payroll.ExpenseId = expense.Id;
        await _context.SaveChangesAsync();
        await postingTransaction.CommitAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم صرف راتب الموظف ({emp.Name}) بمبلغ {payAmount:0.00} ج.م بنجاح وتوثيقه في الخزينة والمصروفات."
        });
    }

    [HttpGet("leaves")]
    public async Task<IActionResult> GetLeaveRequests([FromQuery] string? status = null)
    {
        var branchId = GetCurrentBranchId();
        var query = _context.EmployeeLeaveRequests.Include(x => x.Employee)
            .Where(x => x.BranchId == branchId && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var rows = await query.OrderByDescending(x => x.FromDate).Select(x => new EmployeeLeaveRequestDto
        {
            Id = x.Id, EmployeeId = x.EmployeeId, EmployeeName = x.Employee!.Name,
            FromDate = x.FromDate, ToDate = x.ToDate, IsPaid = x.IsPaid, Reason = x.Reason,
            Status = x.Status, DecidedBy = x.DecidedBy, DecisionDate = x.DecisionDate
        }).ToListAsync();
        return Ok(new ListOfObjectsResponseModel<EmployeeLeaveRequestDto> { IsDone = true, Objects = rows });
    }

    [HttpPost("{id}/leaves")]
    public async Task<IActionResult> CreateLeaveRequest([FromRoute] int id, [FromBody] EmployeeLeaveRequestCreateDto dto)
    {
        var from = dto.FromDate.Date; var to = dto.ToDate.Date;
        if (to < from || (to - from).TotalDays > 90)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تحقق من تاريخي بداية ونهاية الإجازة (الحد الأقصى 90 يوماً)." });
        var employee = await _context.Employees.FirstOrDefaultAsync(e => e.Id == id && e.IsActive && !e.IsDeleted);
        if (employee == null) return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الموظف غير موجود أو غير نشط." });
        var branchId = employee.BranchId > 0 ? employee.BranchId : GetCurrentBranchId();
        var overlap = await _context.EmployeeLeaveRequests.AnyAsync(x => x.BranchId == branchId && x.EmployeeId == id && !x.IsDeleted && x.Status != "Rejected" && x.Status != "Cancelled" && x.FromDate <= to && x.ToDate >= from);
        if (overlap) return Conflict(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تتداخل هذه الفترة مع طلب إجازة آخر للموظف." });
        var request = new EmployeeLeaveRequest { BranchId = branchId, EmployeeId = id, FromDate = from, ToDate = to, IsPaid = true, Reason = dto.Reason?.Trim(), Status = "Pending", InsertDate = _clock.UtcNow };
        _context.EmployeeLeaveRequests.Add(request);
        await _context.SaveChangesAsync();
        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم تسجيل طلب الإجازة للمراجعة." });
    }

    [HttpPost("leaves/{leaveId}/decision")]
    [Authorize(Roles = "Admin,Manager,SuperAdmin")]
    public async Task<IActionResult> DecideLeaveRequest([FromRoute] int leaveId, [FromBody] EmployeeLeaveDecisionDto dto)
    {
        var branchId = GetCurrentBranchId();
        var request = await _context.EmployeeLeaveRequests.Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == leaveId && x.BranchId == branchId && !x.IsDeleted);
        if (request == null) return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "طلب الإجازة غير موجود." });
        if (request.Status != "Pending") return Conflict(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تم اتخاذ قرار بشأن هذا الطلب مسبقاً." });
        if (dto.Approve)
        {
            var daysToCheck = Enumerable.Range(0, (request.ToDate.Date - request.FromDate.Date).Days + 1)
                .Select(offset => request.FromDate.Date.AddDays(offset)).ToArray();
            foreach (var day in daysToCheck)
            {
                var assignedBooking = await _context.Bookings.AnyAsync(b => b.BranchId == branchId && !b.IsDeleted &&
                    b.TechnicianEmployeeId == request.EmployeeId && b.BookingDate.Date == day && b.Status != BookingStatus.Cancelled);
                var assignedJob = await _context.JobCardServices.AnyAsync(s => s.TechnicianId == request.EmployeeId && !s.IsDeleted &&
                    s.JobCard != null && !s.JobCard.IsDeleted && s.JobCard.Booking != null && s.JobCard.Booking.BookingDate.Date == day &&
                    s.JobCard.Status != JobCardStatus.Cancelled);
                if (assignedBooking || assignedJob)
                    return Conflict(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"يوجد عمل مسند للموظف بتاريخ {day:yyyy-MM-dd}. أعد إسناده قبل اعتماد الإجازة." });
            }
        }
        request.IsPaid = true;
        request.Status = dto.Approve ? "Approved" : "Rejected";
        request.DecidedBy = User.Identity?.Name;
        request.DecisionDate = _clock.UtcNow;
        if (dto.Approve)
        {
            var days = Enumerable.Range(0, (request.ToDate.Date - request.FromDate.Date).Days + 1).Select(offset => request.FromDate.Date.AddDays(offset)).ToArray();
            foreach (var day in days)
            {
                var attendance = await _context.EmployeeAttendances.FirstOrDefaultAsync(a => a.BranchId == branchId && a.EmployeeId == request.EmployeeId && a.AttendanceDate.Date == day && !a.IsDeleted);
                if (attendance == null)
                    _context.EmployeeAttendances.Add(new EmployeeAttendance { BranchId = branchId, EmployeeId = request.EmployeeId, AttendanceDate = day, Status = AttendanceStatus.PaidLeave, EnteredBy = User.Identity?.Name, Notes = $"إجازة معتمدة #{request.Id}" });
                else { attendance.Status = AttendanceStatus.PaidLeave; attendance.EnteredBy = User.Identity?.Name; attendance.Notes = $"إجازة معتمدة #{request.Id}"; }
            }
        }
        await _context.SaveChangesAsync();
        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = dto.Approve ? "تم اعتماد الإجازة وتسجيلها في الحضور." : "تم رفض طلب الإجازة." });
    }

    [HttpPost("leaves/{leaveId}/return")]
    public async Task<IActionResult> ReturnFromLeaveEarly([FromRoute] int leaveId, [FromBody] EmployeeLeaveReturnDto dto)
    {
        var branchId = GetCurrentBranchId();
        var request = await _context.EmployeeLeaveRequests.FirstOrDefaultAsync(x => x.Id == leaveId && x.BranchId == branchId && !x.IsDeleted && x.Status == "Approved");
        if (request == null) return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الإجازة المعتمدة غير موجودة." });
        var returnDate = dto.ReturnDate.Date;
        if (returnDate <= request.FromDate.Date || returnDate > request.ToDate.Date)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يجب أن يكون تاريخ العودة بعد بداية الإجازة وضمن مدتها." });
        var oldEnd = request.ToDate.Date;
        var remainingLeaveAttendance = await _context.EmployeeAttendances.Where(a => a.BranchId == branchId && a.EmployeeId == request.EmployeeId &&
            a.AttendanceDate >= returnDate && a.AttendanceDate <= oldEnd && !a.IsDeleted && a.Notes == $"إجازة معتمدة #{request.Id}").ToListAsync();
        _context.EmployeeAttendances.RemoveRange(remainingLeaveAttendance);
        request.ToDate = returnDate.AddDays(-1);
        request.LastUpdate = _clock.UtcNow;
        request.UpdateUserCode = User.Identity?.Name;
        await _context.SaveChangesAsync();
        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم تقصير الإجازة وتسجيل العودة للعمل." });
    }

    [HttpGet("{id}/loans")]
    public async Task<IActionResult> GetEmployeeLoans([FromRoute] int id)
    {
        var loans = await _context.EmployeeLoans.Include(x => x.Employee).Include(x => x.Installments)
            .Where(x => x.EmployeeId == id && !x.IsDeleted).OrderByDescending(x => x.LoanDate)
            .Select(x => new EmployeeLoanDto
            {
                Id = x.Id, EmployeeId = x.EmployeeId, EmployeeName = x.Employee!.Name,
                Amount = x.Amount, RemainingBalance = x.RemainingBalance, MonthlyInstallment = x.MonthlyInstallment,
                LoanDate = x.LoanDate, PaymentMethod = x.PaymentMethod, Reason = x.Reason, Status = x.Status,
                Installments = x.Installments.Where(i => !i.IsDeleted).OrderBy(i => i.InstallmentDate)
                    .Select(i => new EmployeeLoanInstallmentDto { Amount = i.Amount, InstallmentDate = i.InstallmentDate, PaymentMethod = i.PaymentMethod, Type = i.Type, Notes = i.Notes }).ToList()
            }).ToListAsync();
        return Ok(new ListOfObjectsResponseModel<EmployeeLoanDto> { IsDone = true, Objects = loans });
    }

    [HttpPost("{id}/loans")]
    [Authorize(Roles = "Admin,Manager,SuperAdmin")]
    [PostingGate]
    public async Task<IActionResult> GiveEmployeeLoan([FromRoute] int id, [FromBody] EmployeeLoanCreateDto dto)
    {
        await using var tx = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if (dto.Amount <= 0 || dto.MonthlyInstallment <= 0 || dto.MonthlyInstallment > dto.Amount)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أدخل مبلغ سلفة وقسطاً شهرياً صحيحين." });
        if (dto.PaymentMethod is not (PaymentMethod.Cash or PaymentMethod.InstaPay))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "طريقة صرف السلفة يجب أن تكون نقداً أو إنستاباي." });

        var employee = await _context.Employees.FirstOrDefaultAsync(x => x.Id == id && x.IsActive && !x.IsDeleted);
        if (employee == null) return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الموظف غير موجود أو غير نشط." });
        var branchId = employee.BranchId > 0 ? employee.BranchId : GetCurrentBranchId();
        if (await _context.EmployeeLoans.AnyAsync(x => x.EmployeeId == id && x.BranchId == branchId && x.Status == "Active" && !x.IsDeleted))
            return Conflict(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لدى الموظف سلفة نشطة بالفعل. يجب سدادها قبل إنشاء سلفة جديدة." });

        var accountType = dto.PaymentMethod == PaymentMethod.InstaPay ? FinancialAccountType.InstaPay : FinancialAccountType.CashBox;
        var account = await _context.FinancialAccounts.FirstOrDefaultAsync(x => x.BranchId == branchId && x.AccountType == accountType && x.IsActive && !x.IsDeleted);
        if (account == null) return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يوجد حساب نشط لطريقة الدفع المحددة." });
        if (accountType == FinancialAccountType.CashBox && account.CurrentBalance < dto.Amount)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رصيد الخزينة النقدية غير كافٍ لصرف السلفة." });

        var (businessDate, _, _, drawer) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, branchId);
        var when = drawer?.IsBackdatedWorkingDay == true ? businessDate : _clock.UtcNow;
        var before = account.CurrentBalance;
        account.CurrentBalance -= dto.Amount;
        var loan = new EmployeeLoan { BranchId = branchId, EmployeeId = id, Amount = dto.Amount, RemainingBalance = dto.Amount,
            MonthlyInstallment = dto.MonthlyInstallment, LoanDate = when, PaymentMethod = dto.PaymentMethod,
            Reason = dto.Reason?.Trim(), CreatedBy = User.Identity?.Name, Status = "Active", InsertDate = _clock.UtcNow };
        _context.EmployeeLoans.Add(loan);
        _context.FinancialTransactions.Add(new FinancialTransaction { BranchId = branchId, AccountId = account.Id,
            TransactionType = FinancialTransactionType.Expense, Amount = dto.Amount, BalanceBefore = before, BalanceAfter = account.CurrentBalance,
            TransactionDate = when, Reference = $"سلفة موظف #{id}", Notes = "سلفة موظف (ذمم موظفين - ليست مصروفاً)", UserName = User.Identity?.Name, InsertDate = _clock.UtcNow });
        _context.Expenses.Add(new Expense { BranchId = branchId, ExpenseType = ExpenseType.Other, Amount = dto.Amount,
            ExpenseDate = when, PaymentMethod = dto.PaymentMethod, UserName = User.Identity?.Name,
            Notes = $"EMPLOYEE_LOAN_ADVANCE | Employee loan #{id} - {dto.Reason?.Trim()}" });
        if (accountType == FinancialAccountType.CashBox && drawer != null) { drawer.TotalCashOut += dto.Amount; drawer.ExpectedCash -= dto.Amount; }
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم صرف السلفة وتسجيلها كذمة على الموظف." });
    }

    [HttpPost("loans/{loanId:int}/repay")]
    [Authorize(Roles = "Admin,Manager,SuperAdmin")]
    [PostingGate]
    public async Task<IActionResult> RepayEmployeeLoan([FromRoute] int loanId, [FromBody] EmployeeLoanRepaymentDto dto)
    {
        await using var tx = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if (dto.Amount <= 0) return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أدخل مبلغ سداد أكبر من صفر." });
        if (dto.PaymentMethod is not (PaymentMethod.Cash or PaymentMethod.InstaPay))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "طريقة السداد يجب أن تكون نقداً أو إنستاباي." });
        var loan = await _context.EmployeeLoans.FirstOrDefaultAsync(x => x.Id == loanId && x.Status == "Active" && !x.IsDeleted);
        if (loan == null) return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "السلفة غير نشطة أو غير موجودة." });
        if (dto.Amount > loan.RemainingBalance) return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "مبلغ السداد أكبر من الرصيد المتبقي." });
        var type = dto.PaymentMethod == PaymentMethod.InstaPay ? FinancialAccountType.InstaPay : FinancialAccountType.CashBox;
        var account = await _context.FinancialAccounts.FirstOrDefaultAsync(x => x.BranchId == loan.BranchId && x.AccountType == type && x.IsActive && !x.IsDeleted);
        if (account == null) return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يوجد حساب نشط لطريقة السداد المحددة." });
        var (businessDate, _, _, drawer) = await BusinessDateHelper.ResolveActiveBusinessDateAsync(_context, _clock, loan.BranchId);
        var when = drawer?.IsBackdatedWorkingDay == true ? businessDate : dto.PaymentDate ?? _clock.UtcNow;
        var before = account.CurrentBalance;
        account.CurrentBalance += dto.Amount;
        loan.RemainingBalance -= dto.Amount;
        if (loan.RemainingBalance == 0) loan.Status = "FullyRepaid";
        _context.EmployeeLoanInstallments.Add(new EmployeeLoanInstallment { BranchId = loan.BranchId, EmployeeLoanId = loan.Id,
            Amount = dto.Amount, InstallmentDate = when, PaymentMethod = dto.PaymentMethod, Type = "Repayment", Notes = dto.Notes, InsertDate = _clock.UtcNow });
        _context.FinancialTransactions.Add(new FinancialTransaction { BranchId = loan.BranchId, AccountId = account.Id,
            TransactionType = FinancialTransactionType.Income, Amount = dto.Amount, BalanceBefore = before, BalanceAfter = account.CurrentBalance,
            TransactionDate = when, Reference = $"سداد سلفة #{loan.Id}", Notes = dto.Notes, UserName = User.Identity?.Name, InsertDate = _clock.UtcNow });
        if (type == FinancialAccountType.CashBox && drawer != null) { drawer.TotalCashIn += dto.Amount; drawer.ExpectedCash += dto.Amount; }
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = loan.Status == "FullyRepaid" ? "تم سداد السلفة بالكامل." : "تم تسجيل سداد جزء من السلفة." });
    }

    [HttpGet("{id}/jobcards-history")]
    public async Task<IActionResult> GetEmployeeJobCardsHistory([FromRoute] int id, [FromQuery] int? month = null, [FromQuery] int? year = null)
    {
        var emp = await _context.Employees.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
        if (emp == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الموظف غير موجود." });

        var query = _context.JobCardServices
            .Include(s => s.JobCard)
            .Where(s => s.TechnicianId == id && !s.IsDeleted && s.JobCard != null && !s.JobCard.IsDeleted && s.JobCard.Status != JobCardStatus.Cancelled);

        if (month.HasValue && year.HasValue)
        {
            query = query.Where(s => s.JobCard!.InsertDate.HasValue &&
                                     s.JobCard.InsertDate.Value.Month == month.Value &&
                                     s.JobCard.InsertDate.Value.Year == year.Value);
        }

        var services = await query
            .OrderByDescending(s => s.JobCard!.InsertDate)
            .ToListAsync();

        var grouped = services.GroupBy(s => s.JobCardId).ToList();
        var cardDetails = new List<EmployeeJobCardDetailDto>();

        foreach (var g in grouped)
        {
            var first = g.First();
            var jc = first.JobCard!;
            cardDetails.Add(new EmployeeJobCardDetailDto
            {
                JobCardId = jc.Id,
                JobNumber = jc.JobNumber,
                JobDate = jc.InsertDate ?? DateTime.UtcNow,
                CustomerName = jc.CustomerName,
                CustomerPhone = jc.CustomerPhone,
                CarPlate = jc.CarPlate,
                CarModel = jc.CarModel,
                TotalLaborAmount = g.Sum(s => s.Price),
                TotalCommissionAmount = g.Sum(s => s.CommissionAmount),
                StatusName = jc.Status switch
                {
                    JobCardStatus.Open => "قيد الصيانة",
                    JobCardStatus.Done => "جاهزة للتسليم",
                    JobCardStatus.Paid => "مكتملة ومسددة",
                    _ => "أخرى"
                },
                Services = g.Select(s => new EmployeeJobCardServiceDto
                {
                    ServiceId = s.Id,
                    ServiceName = s.ServiceName,
                    Price = s.Price,
                    CommissionRate = s.Price > 0 ? Math.Round((s.CommissionAmount / s.Price) * 100, 2) : 0,
                    CommissionAmount = s.CommissionAmount
                }).ToList()
            });
        }

        var attendanceQuery = _context.EmployeeAttendances.Where(a => a.EmployeeId == id && !a.IsDeleted);
        if (month.HasValue && year.HasValue)
            attendanceQuery = attendanceQuery.Where(a => a.AttendanceDate.Month == month && a.AttendanceDate.Year == year);
        var lateDays = await attendanceQuery.CountAsync(a => a.Status == AttendanceStatus.Late || a.LateMinutes > 0);
        var lateMinutes = await attendanceQuery.SumAsync(a => (int?)a.LateMinutes) ?? 0;
        var absenceDays = await attendanceQuery.CountAsync(a => a.Status == AttendanceStatus.Absent);
        var totalPaidSalary = await _context.Payrolls.Where(p => p.EmployeeId == id && !p.IsDeleted && (!month.HasValue || p.Month == month) && (!year.HasValue || p.Year == year)).SumAsync(p => (decimal?)p.PaidAmount) ?? 0m;
        var loans = await _context.EmployeeLoans.Include(x => x.Installments).Where(x => x.EmployeeId == id && !x.IsDeleted)
            .OrderByDescending(x => x.LoanDate).Select(x => new EmployeeLoanDto { Id = x.Id, EmployeeId = x.EmployeeId, EmployeeName = emp.Name,
                Amount = x.Amount, RemainingBalance = x.RemainingBalance, MonthlyInstallment = x.MonthlyInstallment, LoanDate = x.LoanDate,
                PaymentMethod = x.PaymentMethod, Reason = x.Reason, Status = x.Status,
                Installments = x.Installments.Where(i => !i.IsDeleted).OrderBy(i => i.InstallmentDate)
                    .Select(i => new EmployeeLoanInstallmentDto { Amount = i.Amount, InstallmentDate = i.InstallmentDate, PaymentMethod = i.PaymentMethod, Type = i.Type, Notes = i.Notes }).ToList() }).ToListAsync();

        var result = new EmployeeJobCardsHistoryDto
        {
            EmployeeId = emp.Id,
            EmployeeName = emp.Name,
            JobTitle = emp.JobTitle,
            Phone = emp.Phone,
            BaseSalary = emp.BaseSalary,
            SelectedMonth = month,
            SelectedYear = year,
            TotalJobsCount = cardDetails.Count,
            TotalLaborRevenue = cardDetails.Sum(c => c.TotalLaborAmount),
            TotalCommissionEarned = cardDetails.Sum(c => c.TotalCommissionAmount),
            LateDays = lateDays, LateMinutes = lateMinutes, AbsenceDays = absenceDays, TotalPaidSalary = totalPaidSalary,
            TotalLoanAmount = loans.Sum(l => l.Amount), TotalLoanRepaid = loans.Sum(l => l.Amount - l.RemainingBalance),
            OutstandingLoanBalance = loans.Sum(l => l.RemainingBalance), Loans = loans,
            JobCards = cardDetails
        };

        return Ok(new SingleObjectResponseModel<EmployeeJobCardsHistoryDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب ملف أوامر الشغل للموظف بنجاح",
            SingleObject = result
        });
    }

    private int GetCurrentBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            return _context.CurrentBranchId.Value;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }
}
