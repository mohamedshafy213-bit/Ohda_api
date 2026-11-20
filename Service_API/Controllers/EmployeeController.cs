using Contracts.DTOs.HR;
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
public class EmployeeController : ControllerBase
{
    private readonly RepositoryContext _context;

    public EmployeeController(RepositoryContext context)
    {
        _context = context;
    }

    // ==========================================
    // 1. Employees Management
    // ==========================================

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] bool onlyActive = false)
    {
        var query = _context.Employees.Where(e => !e.IsDeleted);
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
        var emp = await _context.Employees.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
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
                InsertDate = emp.InsertDate ?? DateTime.UtcNow
            }
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] EmployeeCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم الموظف مطلوب." });

        var emp = new Employee
        {
            Name = dto.Name.Trim(),
            Phone = dto.Phone?.Trim(),
            JobTitle = string.IsNullOrWhiteSpace(dto.JobTitle) ? "فني صيانة" : dto.JobTitle.Trim(),
            HireDate = dto.HireDate ?? DateTime.UtcNow,
            BaseSalary = dto.BaseSalary,
            CommissionRate = dto.CommissionRate,
            IsActive = dto.IsActive,
            NationalId = dto.NationalId,
            Notes = dto.Notes,
            BranchId = dto.BranchId ?? 1,
            InsertDate = DateTime.UtcNow
        };

        await _context.Employees.AddAsync(emp);
        await _context.SaveChangesAsync();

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

        emp.Name = dto.Name.Trim();
        emp.Phone = dto.Phone?.Trim();
        emp.JobTitle = dto.JobTitle.Trim();
        if (dto.HireDate.HasValue) emp.HireDate = dto.HireDate.Value;
        emp.BaseSalary = dto.BaseSalary;
        emp.CommissionRate = dto.CommissionRate;
        emp.IsActive = dto.IsActive;
        emp.NationalId = dto.NationalId;
        emp.Notes = dto.Notes;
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

        var createdCount = 0;
        foreach (var emp in employees)
        {
            if (!existingPayrolls.ContainsKey(emp.Id))
            {
                var net = emp.BaseSalary;
                var payroll = new Payroll
                {
                    EmployeeId = emp.Id,
                    Month = dto.Month,
                    Year = dto.Year,
                    BaseSalary = emp.BaseSalary,
                    BonusAmount = 0,
                    CommissionAmount = 0,
                    DeductionsAmount = 0,
                    AdvancesAmount = 0,
                    NetSalary = net,
                    IsPaid = false,
                    Notes = $"مسير راتب شهر {dto.Month}/{dto.Year}",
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
        var payDate = dto.PaymentDate ?? DateTime.UtcNow;

        // 1. Mark Payroll as Paid
        payroll.IsPaid = true;
        payroll.PaymentDate = payDate;
        payroll.PaymentMethod = dto.PaymentMethod;
        payroll.LastUpdate = DateTime.UtcNow;

        // 2. Automatically record this Salary as an Expense in the Expense table!
        var expense = new Expense
        {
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
        await _context.SaveChangesAsync();

        // 3. Link ExpenseId to Payroll
        payroll.ExpenseId = expense.Id;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم صرف الراتب بمبلغ {payroll.NetSalary} ج.م وتسجيله تلقائياً كمصروف في حساب الرواتب"
        });
    }
}
