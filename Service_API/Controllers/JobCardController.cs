using Contracts.DTOs.JobCard;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.Services;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class JobCardController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly Contracts.Interfaces.Services.IInventoryAllocationService _allocationService;
    private readonly IWhatsAppService _whatsAppService;

    public JobCardController(
        RepositoryContext context, 
        Contracts.Interfaces.Services.IInventoryAllocationService allocationService,
        IWhatsAppService whatsAppService)
    {
        _context = context;
        _allocationService = allocationService;
        _whatsAppService = whatsAppService;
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

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] JobCardStatus? status = null)
    {
        var query = _context.JobCards
            .Include(j => j.Booking)
            .Include(j => j.Services.Where(s => !s.IsDeleted))
            .Include(j => j.Products.Where(p => !p.IsDeleted))
            .Include(j => j.Payments.Where(p => !p.IsDeleted))
            .Where(j => !j.IsDeleted);

        if (status.HasValue)
        {
            query = query.Where(j => j.Status == status.Value);
        }

        var entities = await query
            .OrderByDescending(j => j.InsertDate)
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
        var job = await _context.JobCards
            .Include(j => j.Booking)
            .Include(j => j.Services.Where(s => !s.IsDeleted))
            .Include(j => j.Products.Where(p => !p.IsDeleted))
            .Include(j => j.Payments.Where(p => !p.IsDeleted))
            .FirstOrDefaultAsync(j => j.Id == id && !j.IsDeleted);

        if (job == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل غير موجود." });

        return Ok(new SingleObjectResponseModel<JobCardDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات أمر الشغل بنجاح",
            SingleObject = MapToDto(job)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] JobCardCreateDto dto)
    {
        if (dto.BookingId <= 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "لا يمكن إنشاء أمر عمل إلا عبر 'بدء أمر العمل' من حجز مسبق في النظام."
            });
        }

        try
        {
            var booking = await _context.Bookings.FirstOrDefaultAsync(b => b.Id == dto.BookingId && !b.IsDeleted);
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

        if (string.IsNullOrWhiteSpace(dto.CustomerName) || string.IsNullOrWhiteSpace(dto.CarPlate))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم العميل ورقم اللوحة مطلوبان." });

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
            BranchId = booking.BranchId > 0 ? booking.BranchId : GetBranchId(),
            JobNumber = jobNumber,
            BookingId = booking.Id,
            ClientId = dto.ClientId,
            VehicleId = dto.VehicleId,
            CustomerName = dto.CustomerName.Trim(),
            CustomerPhone = dto.CustomerPhone?.Trim() ?? "",
            CarPlate = dto.CarPlate.Trim(),
            CarModel = dto.CarModel?.Trim() ?? "",
            Odometer = dto.Odometer,
            Notes = dto.Notes,
            Status = JobCardStatus.Open,
            Discount = dto.Discount,
            Tax = dto.Tax,
            UserId = userId,
            UserName = userName,
            InsertDate = DateTime.UtcNow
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

            foreach (var p in dto.Products.Where(x => x.ProductId > 0 && x.Quantity > 0))
            {
                productsDb.TryGetValue(p.ProductId, out var prod);
                var unitPrice = p.UnitPrice > 0 ? p.UnitPrice : (prod?.UnitPrice ?? 0);
                var costPrice = prod?.PurchasePrice ?? 0;
                var total = p.Quantity * unitPrice;

                job.Products.Add(new JobCardProduct
                {
                    ProductId = p.ProductId,
                    ProductName = prod?.Name ?? p.ProductName ?? "صنف",
                    ProductSKU = prod?.SKU ?? "",
                    Unit = prod?.Unit ?? "قطعة",
                    Quantity = p.Quantity,
                    UnitPrice = unitPrice,
                    CostPrice = costPrice,
                    TotalPrice = total,
                    SerialNumbersCsv = p.SerialNumbers != null && p.SerialNumbers.Any() ? string.Join(",", p.SerialNumbers.Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s))) : null,
                    Notes = p.Notes,
                    InsertDate = DateTime.UtcNow
                });
                subTotal += total;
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
                PaymentDate = DateTime.UtcNow,
                Reference = "دفعة أولى عند فتح أمر الشغل",
                UserId = userId,
                UserName = userName,
                InsertDate = DateTime.UtcNow
            });

            if (job.RemainingBalance == 0)
            {
                job.Status = JobCardStatus.Paid;
            }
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
                InsertDate = DateTime.UtcNow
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

                var account = await _context.FinancialAccounts
                    .FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetAccountType && a.IsActive && !a.IsDeleted)
                    ?? await _context.FinancialAccounts
                    .FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive && !a.IsDeleted);

                if (account != null)
                {
                    var balanceBefore = account.CurrentBalance;
                    account.CurrentBalance += split.Amount;
                    account.LastUpdate = DateTime.UtcNow;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = branchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Income,
                        Amount = split.Amount,
                        BalanceBefore = balanceBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = DateTime.UtcNow,
                        Reference = $"تحصيل دفعة أولى لأمر الشغل #{job.JobNumber}",
                        JobCardId = job.Id,
                        Notes = $"طريقة الدفع: {split.Method} - العميل: {job.CustomerName}",
                        UserName = userName,
                        InsertDate = DateTime.UtcNow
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
                    activeDrawer.LastUpdate = DateTime.UtcNow;
                }
            }
        }

        await _context.JobCards.AddAsync(job);
        await _context.SaveChangesAsync();

        booking.ConvertedJobCardId = job.Id;
        booking.Status = BookingStatus.InProgress;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<JobCardDto>
        {
            IsDone = true,
            ReturnMessage = $"تم إنشاء أمر الشغل بنجاح برقم {job.JobNumber}",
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
        try
        {
            var job = await _context.JobCards
                .Include(j => j.Services)
                .Include(j => j.Products)
                .Include(j => j.Payments)
                .FirstOrDefaultAsync(j => j.Id == id && !j.IsDeleted);

            if (job == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل غير موجود." });

            if (job.Status == JobCardStatus.Paid && job.IsStockDeducted)
            {
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "لا يمكن تعديل بنود أمر شغل مغلق ومدفوع بالكامل." });
            }

            job.CustomerName = dto.CustomerName.Trim();
            job.CustomerPhone = dto.CustomerPhone?.Trim() ?? "";
            job.CarPlate = dto.CarPlate.Trim();
            job.CarModel = dto.CarModel?.Trim() ?? "";
            job.Odometer = dto.Odometer;
            job.Notes = dto.Notes;
            job.Discount = dto.Discount;
            job.Tax = dto.Tax;
            job.LastUpdate = DateTime.UtcNow;

            // Replace Services
            if (dto.Services != null)
            {
                foreach (var s in job.Services.Where(x => !x.IsDeleted))
                {
                    s.IsDeleted = true;
                    s.DeleteDate = DateTime.UtcNow;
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
                        InsertDate = DateTime.UtcNow
                    });
                }
            }

            // Replace Products
            if (dto.Products != null)
            {
                foreach (var p in job.Products.Where(x => !x.IsDeleted))
                {
                    p.IsDeleted = true;
                    p.DeleteDate = DateTime.UtcNow;
                }

                var productIds = dto.Products.Select(p => p.ProductId).Distinct().ToList();
                var productsDb = await _context.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

                foreach (var p in dto.Products.Where(x => x.ProductId > 0 && x.Quantity > 0))
                {
                    productsDb.TryGetValue(p.ProductId, out var prod);
                    var unitPrice = p.UnitPrice > 0 ? p.UnitPrice : (prod?.UnitPrice ?? 0);
                    var costPrice = prod?.PurchasePrice ?? 0;

                    job.Products.Add(new JobCardProduct
                    {
                        JobCardId = job.Id,
                        ProductId = p.ProductId,
                        ProductName = prod?.Name ?? p.ProductName ?? "صنف",
                        ProductSKU = prod?.SKU ?? "",
                        Unit = prod?.Unit ?? "قطعة",
                        Quantity = p.Quantity,
                        UnitPrice = unitPrice,
                        CostPrice = costPrice,
                        TotalPrice = p.Quantity * unitPrice,
                        SerialNumbersCsv = p.SerialNumbers != null && p.SerialNumbers.Any() ? string.Join(",", p.SerialNumbers.Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s))) : null,
                        Notes = p.Notes,
                        InsertDate = DateTime.UtcNow
                    });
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

    [HttpPost("status")]
    public async Task<IActionResult> UpdateStatus([FromBody] JobCardStatusUpdateDto dto)
    {
        try
        {
            var job = await _context.JobCards
                .Include(j => j.Services.Where(s => !s.IsDeleted))
                .Include(j => j.Products.Where(p => !p.IsDeleted))
                .Include(j => j.Payments.Where(p => !p.IsDeleted))
                .FirstOrDefaultAsync(j => j.Id == dto.Id && !j.IsDeleted);

            if (job == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل غير موجود." });

            var previousStatus = job.Status;
            job.Status = dto.Status;
            job.LastUpdate = DateTime.UtcNow;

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
                    job.ClosedDate = DateTime.UtcNow;
                }
                await CreateServiceRemindersForJobCardAsync(job);
            }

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
                ReturnMessage = $"تم تحديث حالة أمر الشغل إلى: {MapStatusText(dto.Status)}",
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

            var activeDrawer = await _context.DailyClosings
                .FirstOrDefaultAsync(d => d.BranchId == job.BranchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

            foreach (var split in splitList)
            {
                var payment = new JobCardPayment
                {
                    JobCardId = job.Id,
                    Amount = split.Amount,
                    PaymentMethod = split.Method,
                    PaymentDate = DateTime.UtcNow,
                    Reference = dto.Reference ?? split.Reference,
                    Notes = dto.Notes,
                    UserId = userId,
                    UserName = userName,
                    InsertDate = DateTime.UtcNow
                };
                job.Payments.Add(payment);

                var targetAccountType = (split.Method == PaymentMethod.BankTransfer || split.Method == PaymentMethod.Card)
                    ? FinancialAccountType.BankAccount
                    : (split.Method == PaymentMethod.InstaPay
                        ? FinancialAccountType.InstaPay
                        : FinancialAccountType.CashBox);

                var account = await _context.FinancialAccounts
                    .FirstOrDefaultAsync(a => a.BranchId == job.BranchId && a.AccountType == targetAccountType && a.IsActive && !a.IsDeleted)
                    ?? await _context.FinancialAccounts
                    .FirstOrDefaultAsync(a => a.BranchId == job.BranchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive && !a.IsDeleted);

                if (account != null)
                {
                    var balanceBefore = account.CurrentBalance;
                    account.CurrentBalance += split.Amount;
                    account.LastUpdate = DateTime.UtcNow;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = job.BranchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Income,
                        Amount = split.Amount,
                        BalanceBefore = balanceBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = DateTime.UtcNow,
                        Reference = $"تحصيل دفعة لأمر الشغل #{job.JobNumber}",
                        JobCardId = job.Id,
                        Notes = $"طريقة الدفع: {split.Method} - العميل: {job.CustomerName}",
                        UserName = userName,
                        InsertDate = DateTime.UtcNow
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
                    activeDrawer.LastUpdate = DateTime.UtcNow;
                }
            }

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
                    job.ClosedDate = DateTime.UtcNow;
                }
                await CreateServiceRemindersForJobCardAsync(job);
            }

            // Reconcile client balance accurately
            if (job.ClientId.HasValue)
            {
                await _context.SaveChangesAsync();
                await ClientsController.RecalculateClientBalanceInternalAsync(_context, job.ClientId.Value, job.BranchId);
            }

            job.LastUpdate = DateTime.UtcNow;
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

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        try
        {
            var job = await _context.JobCards
                .Include(j => j.Services)
                .Include(j => j.Products)
                .Include(j => j.Payments)
                .FirstOrDefaultAsync(j => j.Id == id && !j.IsDeleted);

            if (job == null)
                return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "أمر الشغل غير موجود." });

            job.IsDeleted = true;
            job.DeleteDate = DateTime.UtcNow;
            job.Status = JobCardStatus.Cancelled;

            await _context.SaveChangesAsync();

            return Ok(new SingleObjectResponseModel
            {
                IsDone = true,
                ReturnMessage = "تم حذف / إلغاء أمر الشغل بنجاح."
            });
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر إلغاء أمر الشغل: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء إلغاء أمر الشغل: {ex.Message}"
            });
        }
    }

    private async Task<Contracts.DTOs.Inventory.SalePostingResult> DeductStockForJobCardAsync(JobCard job)
    {
        var userName = User.Identity?.Name ?? "Admin";
        var itemsToDeduct = new List<Contracts.DTOs.Inventory.SalePostingItemRequest>();

        // 1. Deduct directly added spare parts (passing SerialNumbers if recorded)
        foreach (var item in job.Products.Where(p => !p.IsDeleted))
        {
            var serials = string.IsNullOrWhiteSpace(item.SerialNumbersCsv)
                ? null
                : item.SerialNumbersCsv.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            itemsToDeduct.Add(new Contracts.DTOs.Inventory.SalePostingItemRequest
            {
                ProductId = item.ProductId,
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
            ClosedDate = j.ClosedDate,
            InsertDate = j.InsertDate,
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

            var baseDate = job.ClosedDate ?? DateTime.UtcNow;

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
                    existingReminder.LastUpdate = DateTime.UtcNow;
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
                        InsertDate = DateTime.UtcNow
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
