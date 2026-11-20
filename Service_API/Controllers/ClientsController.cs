using Contracts.DTOs.Client;
using Contracts.enums;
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
public class ClientsController : ControllerBase
{
    private readonly RepositoryContext _context;

    public ClientsController(RepositoryContext context)
    {
        _context = context;
    }

    private int GetUserBranchId()
    {
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? search = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.Clients
            .Where(c => c.BranchId == branchId && !c.IsDeleted);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(c => c.Name.ToLower().Contains(s) ||
                                     c.Phone.Contains(s) ||
                                     (c.CarPlate != null && c.CarPlate.ToLower().Contains(s)));
        }

        var clients = await query
            .OrderBy(c => c.Name)
            .Select(c => new ClientDto
            {
                Id = c.Id,
                Name = c.Name,
                Phone = c.Phone,
                Email = c.Email,
                NationalId = c.NationalId,
                CarPlate = c.CarPlate,
                CarModel = c.CarModel,
                Address = c.Address,
                Notes = c.Notes,
                CurrentBalance = c.CurrentBalance,
                InsertDate = c.InsertDate
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<ClientDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Clients loaded successfully",
            Objects = clients,
            TotalCount = clients.Count
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var branchId = GetUserBranchId();
        var client = await _context.Clients
            .FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);

        if (client == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });

        var dto = new ClientDto
        {
            Id = client.Id,
            Name = client.Name,
            Phone = client.Phone,
            Email = client.Email,
            NationalId = client.NationalId,
            CarPlate = client.CarPlate,
            CarModel = client.CarModel,
            Address = client.Address,
            Notes = client.Notes,
            CurrentBalance = client.CurrentBalance,
            InsertDate = client.InsertDate
        };

        return Ok(new SingleObjectResponseModel<ClientDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Client retrieved successfully",
            SingleObject = dto
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ClientCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.Phone))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم العميل ورقم الهاتف مطلوبان." });

        var branchId = GetUserBranchId();

        var client = new Client
        {
            BranchId = branchId,
            Name = dto.Name.Trim(),
            Phone = dto.Phone.Trim(),
            Email = dto.Email?.Trim(),
            NationalId = dto.NationalId?.Trim(),
            CarPlate = dto.CarPlate?.Trim(),
            CarModel = dto.CarModel?.Trim(),
            Address = dto.Address?.Trim(),
            Notes = dto.Notes?.Trim(),
            CurrentBalance = dto.InitialBalance,
            InsertDate = DateTime.UtcNow
        };

        await _context.Clients.AddAsync(client);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<object>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تمت إضافة العميل بنجاح.",
            SingleObject = new { client.Id, client.Name }
        });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] ClientUpdateDto dto)
    {
        var branchId = GetUserBranchId();
        var client = await _context.Clients
            .FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);

        if (client == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });

        client.Name = dto.Name.Trim();
        client.Phone = dto.Phone.Trim();
        client.Email = dto.Email?.Trim();
        client.NationalId = dto.NationalId?.Trim();
        client.CarPlate = dto.CarPlate?.Trim();
        client.CarModel = dto.CarModel?.Trim();
        client.Address = dto.Address?.Trim();
        client.Notes = dto.Notes?.Trim();
        client.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تم تحديث بيانات العميل بنجاح."
        });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var branchId = GetUserBranchId();
        var client = await _context.Clients
            .FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);

        if (client == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });

        if (Math.Abs(client.CurrentBalance) > 0.01m)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"لا يمكن حذف العميل لوجود رصيد مالي قائم ({client.CurrentBalance:N2} ج.م). يجب تسوية الحساب أولاً."
            });
        }

        client.IsDeleted = true;
        client.DeleteDate = DateTime.UtcNow;
        client.LastUpdate = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تم حذف العميل بنجاح."
        });
    }

    [HttpGet("{id}/statement")]
    public async Task<IActionResult> GetStatement(int id)
    {
        var branchId = GetUserBranchId();
        var client = await _context.Clients
            .FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);

        if (client == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });

        var statement = new List<ClientStatementItemDto>();

        // 1. Invoices / JobCards
        var jobs = await _context.JobCards
            .Where(j => j.ClientId == id && j.BranchId == branchId && !j.IsDeleted)
            .OrderBy(j => j.InsertDate)
            .ToListAsync();

        foreach (var j in jobs)
        {
            statement.Add(new ClientStatementItemDto
            {
                Date = j.InsertDate ?? DateTime.UtcNow,
                Type = "فاتورة أمر شغل",
                Reference = $"أمر شغل #{j.JobNumber}",
                Debit = j.TotalAmount,
                Credit = j.PaidAmount,
                Notes = j.CarPlate != null ? $"سيارة: {j.CarPlate} ({j.CarModel})" : null
            });
        }

        // 2. Direct Client Payments
        var payments = await _context.ClientPayments
            .Where(p => p.ClientId == id && p.BranchId == branchId && !p.IsDeleted)
            .OrderBy(p => p.PaymentDate)
            .ToListAsync();

        foreach (var p in payments)
        {
            statement.Add(new ClientStatementItemDto
            {
                Date = p.PaymentDate,
                Type = "سداد دفعة نقدية",
                Reference = p.Reference ?? $"سند قبض #{p.Id}",
                Debit = 0,
                Credit = p.Amount,
                Notes = p.Notes
            });
        }

        // 3. Client Returns
        var returns = await _context.ProductReturns
            .Where(r => r.ClientId == id && r.ReturnType == ProductReturnType.ClientReturn && r.BranchId == branchId && !r.IsDeleted)
            .OrderBy(r => r.ReturnDate)
            .ToListAsync();

        foreach (var r in returns)
        {
            statement.Add(new ClientStatementItemDto
            {
                Date = r.ReturnDate,
                Type = "مرتجع مبيعات",
                Reference = $"إشعار مرتجع #{r.ReturnNumber}",
                Debit = 0,
                Credit = r.TotalAmount,
                Notes = r.Reason
            });
        }

        // Sort by Date and calculate running balance
        var ordered = statement.OrderBy(s => s.Date).ToList();
        decimal runningBalance = 0;
        foreach (var s in ordered)
        {
            runningBalance += (s.Debit - s.Credit);
            s.BalanceAfter = runningBalance;
        }

        return Ok(new ListOfObjectsResponseModel<ClientStatementItemDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "Statement loaded successfully",
            Objects = ordered,
            TotalCount = ordered.Count
        });
    }

    [HttpPost("record-payment")]
    public async Task<IActionResult> RecordPayment([FromBody] ClientPaymentCreateDto dto)
    {
        if (dto.ClientId <= 0 || dto.Amount <= 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى تحديد العميل وقيمة السداد الصالحة." });

        var branchId = GetUserBranchId();
        var currentUserName = User.Identity?.Name ?? "Cashier";

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var client = await _context.Clients
                .FirstOrDefaultAsync(c => c.Id == dto.ClientId && c.BranchId == branchId && !c.IsDeleted);

            if (client == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });

            // 1. Decrease client balance
            client.CurrentBalance -= dto.Amount;

            // 2. Create ClientPayment record
            var payment = new ClientPayment
            {
                BranchId = branchId,
                ClientId = client.Id,
                JobCardId = dto.JobCardId,
                Amount = dto.Amount,
                PaymentMethod = dto.PaymentMethod,
                FinancialAccountId = dto.FinancialAccountId,
                Reference = dto.Reference ?? $"سند قبض دفعة عميل",
                Notes = dto.Notes,
                CreatedByUserName = currentUserName,
                PaymentDate = DateTime.UtcNow,
                InsertDate = DateTime.UtcNow
            };
            await _context.ClientPayments.AddAsync(payment);

            // 3. Deposit money into Financial Account (CashBox / Bank / InstaPay)
            FinancialAccount? account = null;
            if (dto.FinancialAccountId.HasValue && dto.FinancialAccountId.Value > 0)
            {
                account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == dto.FinancialAccountId.Value && a.BranchId == branchId);
            }
            if (account == null)
            {
                account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive);
            }

            if (account != null)
            {
                var balanceBefore = account.CurrentBalance;
                account.CurrentBalance += dto.Amount;

                var finTx = new FinancialTransaction
                {
                    BranchId = branchId,
                    AccountId = account.Id,
                    TransactionType = FinancialTransactionType.Income,
                    Amount = dto.Amount,
                    BalanceBefore = balanceBefore,
                    BalanceAfter = account.CurrentBalance,
                    TransactionDate = DateTime.UtcNow,
                    Reference = $"تحصيل من العميل: {client.Name}",
                    JobCardId = dto.JobCardId,
                    Notes = dto.Notes ?? $"سداد دفعة لحساب العميل",
                    UserName = currentUserName,
                    InsertDate = DateTime.UtcNow
                };
                await _context.FinancialTransactions.AddAsync(finTx);
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new SingleObjectResponseModel<object>
            {
                ErrorCode = ErrorCatalog.noError,
                IsDone = true,
                ReturnMessage = $"تم تسجيل سداد {dto.Amount:N2} ج.م بنجاح. الرصيد الحالي للعميل: {client.CurrentBalance:N2} ج.م",
                SingleObject = new { client.Id, client.CurrentBalance }
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel
            {
                ErrorCode = ErrorCatalog.DataBaseFauiler,
                IsDone = false,
                ReturnMessage = $"فشل تسجيل السداد: {ex.Message}"
            });
        }
    }
}
