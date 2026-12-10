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
        var targetDate = (date ?? DateTime.UtcNow).Date;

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
                CheckInTime = att?.CheckInTime ?? "09:00",
                CheckOutTime = att?.CheckOutTime ?? "18:00",
                Notes = att?.Notes
            };
        }).ToList();

        return Ok(new ListOfObjectsResponseModel<AttendanceRecordDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب كشف الحضور بنجاح",
            Objects = result
        });
    }

    [HttpPost("attendance")]
    public async Task<IActionResult> SaveAttendanceBatch([FromBody] AttendanceBatchDto dto)
    {
        var targetDate = dto.Date.Date;

        foreach (var item in dto.Records)
        {
            var existing = await _context.EmployeeAttendances
                .FirstOrDefaultAsync(a => a.EmployeeId == item.EmployeeId && a.AttendanceDate == targetDate && !a.IsDeleted);

            if (existing != null)
            {
                existing.Status = item.Status;
                existing.CheckInTime = item.CheckInTime;
                existing.CheckOutTime = item.CheckOutTime;
                existing.Notes = item.Notes;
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
                    Notes = item.Notes,
                    InsertDate = DateTime.UtcNow
                };
                await _context.EmployeeAttendances.AddAsync(att);
            }
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم حفظ كشف الحضور والانصراف بنجاح" });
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
                string notes;

                if (emp.SalaryType == SalaryType.Daily)
                {
                    dailyRate = emp.BaseSalary;
                    daysWorked = await _context.EmployeeAttendances
                        .CountAsync(a => a.EmployeeId == emp.Id && !a.IsDeleted &&
                                         a.AttendanceDate >= startDate && a.AttendanceDate < endDate &&
                                         (a.Status == AttendanceStatus.Present || a.Status == AttendanceStatus.Late));
                    baseSalary = daysWorked * dailyRate;
                    notes = $"أجر يومي: {daysWorked} يوم عمل × {dailyRate:N0} ج.م";
                }
                else
                {
                    baseSalary = emp.BaseSalary;
                    notes = $"مسير راتب شهري {dto.Month}/{dto.Year}";
                }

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
                    DeductionsAmount = 0,
                    AdvancesAmount = 0,
                    NetSalary = baseSalary,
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

        payroll.BonusAmount = dto.BonusAmount;
        payroll.CommissionAmount = dto.CommissionAmount;
        payroll.DeductionsAmount = dto.DeductionsAmount;
        payroll.AdvancesAmount = dto.AdvancesAmount;
        payroll.NetSalary = payroll.BaseSalary + payroll.BonusAmount + payroll.CommissionAmount - payroll.DeductionsAmount - payroll.AdvancesAmount;
        payroll.Notes = dto.Notes;
        payroll.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم تحديث بنود الراتب وصافي المبلغ بنجاح" });
    }

    [HttpPost("payroll/pay")]
    [PostingGate]
    public async Task<IActionResult> PaySalary([FromBody] PayrollPayDto dto)
    {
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

        if (dto.Amount.HasValue && dto.Amount.Value > 0)
        {
            payroll.NetSalary = dto.Amount.Value;
        }

        // 1. Mark Payroll as Paid
        payroll.IsPaid = true;
        payroll.PaymentDate = payDate;
        payroll.PaymentMethod = dto.PaymentMethod;
        payroll.LastUpdate = DateTime.UtcNow;

        // 2. Automatically record this Salary as an Expense in the Expense table!
        var expense = new Expense
        {
            BranchId = branchId,
            ExpenseType = ExpenseType.Salaries,
            Amount = payroll.NetSalary,
            ExpenseDate = payDate,
            PaymentMethod = dto.PaymentMethod,
            SupplierName = payroll.Employee?.Name ?? "موظف",
            InvoiceNumber = $"PAY-{payroll.Year}{payroll.Month:D2}-EMP{payroll.EmployeeId}",
            Notes = $"صرف راتب شهر {payroll.Month}/{payroll.Year} للموظف: {payroll.Employee?.Name} ({payroll.Employee?.JobTitle})",
            UserName = userName,
            InsertDate = DateTime.UtcNow
        };
        await _context.Expenses.AddAsync(expense);

        // 3. Financial account deduction & transaction
        if (payroll.NetSalary > 0)
        {
            var targetAccountType = (dto.PaymentMethod == PaymentMethod.BankTransfer || dto.PaymentMethod == PaymentMethod.Card)
                ? FinancialAccountType.BankAccount
                : (dto.PaymentMethod == PaymentMethod.InstaPay)
                    ? FinancialAccountType.InstaPay
                    : FinancialAccountType.CashBox;

            var account = await _context.FinancialAccounts
                .FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetAccountType && !a.IsDeleted)
                ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);

            if (account != null)
            {
                if (account.AccountType == FinancialAccountType.CashBox && account.CurrentBalance < payroll.NetSalary)
                {
                    return BadRequest(new SingleObjectResponseModel
                    {
                        IsDone = false,
                        ReturnMessage = $"رصيد درج الكاش والخزينة غير كافٍ لصرف الراتب نقداً. الرصيد المتاح: {account.CurrentBalance:N2} ج.م والمطلوب: {payroll.NetSalary:N2} ج.م"
                    });
                }

                var balBefore = account.CurrentBalance;
                account.CurrentBalance -= payroll.NetSalary;

                var finTx = new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = account.Id,
                    TransactionType = FinancialTransactionType.Expense,
                    Amount = payroll.NetSalary,
                    BalanceBefore = balBefore,
                    BalanceAfter = account.CurrentBalance,
                    TransactionDate = payDate,
                    Reference = $"صرف راتب شهر {payroll.Month}/{payroll.Year} - {payroll.Employee?.Name}",
                    Notes = $"طريقة الصرف: {dto.PaymentMethod}",
                    UserName = userName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.FinancialTransactions.AddAsync(finTx);
            }

            // 4. Update active cash drawer if paid from cash
            if (dto.PaymentMethod == PaymentMethod.Cash || targetAccountType == FinancialAccountType.CashBox)
            {
                var activeDrawer = await _context.DailyClosings
                    .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);
                if (activeDrawer != null)
                {
                    activeDrawer.TotalCashOut += payroll.NetSalary;
                    activeDrawer.ExpectedCash -= payroll.NetSalary;
                    activeDrawer.LastUpdate = DateTime.UtcNow;
                }
            }
        }

        await _context.SaveChangesAsync();

        // 5. Link ExpenseId to Payroll
        payroll.ExpenseId = expense.Id;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم صرف الراتب بمبلغ {payroll.NetSalary} ج.م وتسجيله تلقائياً كمصروف في حساب الرواتب"
        });
    }

    [HttpPost("quick-pay")]
    [PostingGate]
    public async Task<IActionResult> QuickPayEmployee([FromBody] EmployeeQuickPayDto dto)
    {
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
                PaymentMethod = dto.PaymentMethod,
                Notes = dto.Notes ?? (emp.SalaryType == SalaryType.Daily ? $"أجر باليومية: {daysWorked} يوم عمل × {dailyRate:N0} ج.م" : $"راتب شهر {m}/{y}"),
                InsertDate = DateTime.UtcNow
            };
            await _context.Payrolls.AddAsync(payroll);
        }
        else
        {
            payroll.IsPaid = true;
            payroll.PaymentDate = payDate;
            payroll.PaymentMethod = dto.PaymentMethod;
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
                    .FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetAccountType && !a.IsDeleted)
                    ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && !a.IsDeleted);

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

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم صرف راتب الموظف ({emp.Name}) بمبلغ {payAmount:0.00} ج.م بنجاح وتوثيقه في الخزينة والمصروفات."
        });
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
