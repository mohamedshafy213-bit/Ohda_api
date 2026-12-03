using Contracts.DTOs.Client;
using Contracts.enums;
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
public class ClientsController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IBranchClock _clock;
    private readonly IAuditTrailService _auditTrail;

    public ClientsController(RepositoryContext context, IBranchClock clock, IAuditTrailService auditTrail)
    {
        _context = context;
        _clock = clock;
        _auditTrail = auditTrail;
    }

    private int GetUserBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            return _context.CurrentBranchId.Value;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        return int.TryParse(branchClaim, out var bId) && bId > 0 ? bId : 1;
    }

    private static string NormalizePhoneNumber(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return string.Empty;
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0") && digits.Length == 11)
        {
            return "+20" + digits.Substring(1);
        }
        if (digits.StartsWith("20") && digits.Length == 12)
        {
            return "+" + digits;
        }
        if (!phone.StartsWith("+") && digits.Length == 10)
        {
            return "+20" + digits;
        }
        return phone.Trim();
    }

    // ==========================================
    // 1. Clients List & Search (CRM Core)
    // ==========================================

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? search = null,
        [FromQuery] int? type = null,
        [FromQuery] int? tagId = null,
        [FromQuery] bool? hasBalance = null)
    {
        var branchId = GetUserBranchId();
        var query = _context.Clients
            .Include(c => c.Vehicles.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.BrandLookup)
            .Include(c => c.Vehicles.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.ColorLookup)
            .Include(c => c.Tags.Where(t => !t.IsDeleted))
                .ThenInclude(t => t.TagLookupValue)
            .Include(c => c.SourceLookup)
            .Where(c => c.BranchId == branchId && !c.IsDeleted);

        if (type.HasValue && type.Value > 0)
        {
            query = query.Where(c => (int)c.Type == type.Value);
        }

        if (tagId.HasValue && tagId.Value > 0)
        {
            query = query.Where(c => c.Tags.Any(t => !t.IsDeleted && t.TagLookupValueId == tagId.Value));
        }

        if (hasBalance == true)
        {
            query = query.Where(c => c.CurrentBalance > 0);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(c => c.Name.ToLower().Contains(s) ||
                                     c.Phone.Contains(s) ||
                                     (c.SecondPhone != null && c.SecondPhone.Contains(s)) ||
                                     (c.CarPlate != null && c.CarPlate.ToLower().Contains(s)) ||
                                     c.Vehicles.Any(v => !v.IsDeleted && v.PlateNumber.ToLower().Contains(s)));
        }

        var clientEntities = await query
            .OrderBy(c => c.Name)
            .ToListAsync();

        // Calculate statistics per client
        var clientIds = clientEntities.Select(c => c.Id).ToList();

        var jobStats = await _context.JobCards
            .Where(j => j.ClientId.HasValue && clientIds.Contains(j.ClientId.Value) && !j.IsDeleted)
            .GroupBy(j => j.ClientId!.Value)
            .Select(g => new
            {
                ClientId = g.Key,
                TotalSpent = g.Sum(j => j.PaidAmount),
                VisitsCount = g.Count(),
                LastVisitDate = g.Max(j => j.InsertDate)
            })
            .ToDictionaryAsync(x => x.ClientId);

        var list = clientEntities.Select(c =>
        {
            jobStats.TryGetValue(c.Id, out var stat);
            return new ClientDto
            {
                Id = c.Id,
                Name = c.Name,
                Phone = c.Phone,
                SecondPhone = c.SecondPhone,
                Email = c.Email,
                NationalId = c.NationalId,
                CarPlate = c.CarPlate,
                CarModel = c.CarModel,
                Address = c.Address,
                Notes = c.Notes,
                Type = c.Type,
                CreditLimit = c.CreditLimit,
                SourceLookupId = c.SourceLookupId,
                SourceName = c.SourceLookup?.LabelAr,
                PreferredContactMethod = c.PreferredContactMethod,
                AcceptsMessages = c.AcceptsMessages,
                CurrentBalance = c.CurrentBalance,
                TotalSpent = stat?.TotalSpent ?? 0,
                VisitsCount = stat?.VisitsCount ?? 0,
                LastVisitDate = stat?.LastVisitDate,
                VehiclesCount = c.Vehicles.Count,
                Vehicles = c.Vehicles.Select(v => new VehicleDto
                {
                    Id = v.Id,
                    ClientId = v.ClientId,
                    ClientName = c.Name,
                    PlateNumber = v.PlateNumber,
                    Brand = v.Brand,
                    BrandLookupId = v.BrandLookupId,
                    BrandName = v.BrandLookup?.LabelAr ?? v.Brand,
                    Model = v.Model,
                    Year = v.Year,
                    Color = v.Color,
                    ColorLookupId = v.ColorLookupId,
                    ColorName = v.ColorLookup?.LabelAr ?? v.Color,
                    ColorCode = v.ColorLookup?.ColorCode,
                    VIN = v.VIN,
                    CurrentMileage = v.CurrentMileage,
                    FuelType = v.FuelType,
                    FuelTypeLookupId = v.FuelTypeLookupId,
                    FuelTypeName = v.FuelTypeLookup?.LabelAr ?? v.FuelType,
                    Notes = v.Notes,
                    IsActive = v.IsActive
                }).ToList(),
                Tags = c.Tags.Where(t => t.TagLookupValue != null).Select(t => new ClientTagDto
                {
                    Id = t.Id,
                    TagLookupValueId = t.TagLookupValueId,
                    Value = t.TagLookupValue!.Value,
                    LabelAr = t.TagLookupValue.LabelAr,
                    ColorCode = t.TagLookupValue.ColorCode
                }).ToList(),
                InsertDate = c.InsertDate
            };
        }).ToList();

        return Ok(new ListOfObjectsResponseModel<ClientDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تم جلب بيانات العملاء بنجاح",
            Objects = list,
            TotalCount = list.Count
        });
    }

    [HttpGet("search-fast")]
    public async Task<IActionResult> FastSearch([FromQuery] string? q = null)
    {
        var branchId = GetUserBranchId();
        if (string.IsNullOrWhiteSpace(q))
            return Ok(new ListOfObjectsResponseModel<ClientQuickSearchResultDto> { IsDone = true, Objects = new List<ClientQuickSearchResultDto>() });

        var s = q.Trim().ToLower();
        var results = await _context.Clients
            .Include(c => c.Vehicles.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.BrandLookup)
            .Where(c => c.BranchId == branchId && !c.IsDeleted &&
                        (c.Name.ToLower().Contains(s) ||
                         c.Phone.Contains(s) ||
                         (c.SecondPhone != null && c.SecondPhone.Contains(s)) ||
                         (c.CarPlate != null && c.CarPlate.ToLower().Contains(s)) ||
                         c.Vehicles.Any(v => !v.IsDeleted && v.PlateNumber.ToLower().Contains(s))))
            .Take(20)
            .Select(c => new ClientQuickSearchResultDto
            {
                Id = c.Id,
                Name = c.Name,
                Phone = c.Phone,
                SecondPhone = c.SecondPhone,
                CurrentBalance = c.CurrentBalance,
                VehiclePlates = c.Vehicles.Select(v => v.PlateNumber).ToList(),
                Vehicles = c.Vehicles.Select(v => new VehicleDto
                {
                    Id = v.Id,
                    ClientId = v.ClientId,
                    ClientName = c.Name,
                    PlateNumber = v.PlateNumber,
                    Brand = v.Brand,
                    BrandName = v.BrandLookup != null ? v.BrandLookup.LabelAr : v.Brand,
                    Model = v.Model,
                    Year = v.Year,
                    CurrentMileage = v.CurrentMileage
                }).ToList()
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<ClientQuickSearchResultDto>
        {
            IsDone = true,
            ReturnMessage = "نتائج البحث السريع",
            Objects = results
        });
    }

    public static async Task<decimal> RecalculateClientBalanceInternalAsync(RepositoryContext context, int clientId, int branchId)
    {
        var client = await context.Clients.FirstOrDefaultAsync(c => c.Id == clientId && c.BranchId == branchId && !c.IsDeleted);
        if (client == null) return 0m;

        // 1. Unpaid JobCards
        var unpaidJobCards = await context.JobCards
            .Where(j => j.ClientId == clientId && j.BranchId == branchId && !j.IsDeleted)
            .SumAsync(j => (decimal?)j.RemainingBalance) ?? 0m;

        // 2. Unpaid POS Invoices (on credit)
        var unpaidPos = await context.PosInvoices
            .Where(p => p.ClientId == clientId && p.BranchId == branchId && !p.IsDeleted && p.NetAmount > p.PaidAmount)
            .SumAsync(p => (decimal?)(p.NetAmount - p.PaidAmount)) ?? 0m;

        // 3. Standalone Client Payments not assigned to a JobCard
        var unassignedPayments = await context.ClientPayments
            .Where(cp => cp.ClientId == clientId && cp.BranchId == branchId && !cp.IsDeleted && (cp.JobCardId == null || cp.JobCardId == 0))
            .SumAsync(cp => (decimal?)cp.Amount) ?? 0m;

        decimal trueBalance = client.OpeningBalance + unpaidJobCards + unpaidPos - unassignedPayments;

        client.CurrentBalance = trueBalance;
        client.LastUpdate = DateTime.UtcNow;
        await context.SaveChangesAsync();
        return trueBalance;
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var branchId = GetUserBranchId();
        var client = await _context.Clients
            .Include(c => c.Vehicles.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.BrandLookup)
            .Include(c => c.Vehicles.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.ColorLookup)
            .Include(c => c.Vehicles.Where(v => !v.IsDeleted))
                .ThenInclude(v => v.FuelTypeLookup)
            .Include(c => c.Tags.Where(t => !t.IsDeleted))
                .ThenInclude(t => t.TagLookupValue)
            .Include(c => c.SourceLookup)
            .FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);

        if (client == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });

        var reconciledBalance = await RecalculateClientBalanceInternalAsync(_context, client.Id, branchId);

        var stat = await _context.JobCards
            .Where(j => j.ClientId == id && !j.IsDeleted)
            .GroupBy(j => j.ClientId)
            .Select(g => new
            {
                TotalSpent = g.Sum(j => j.PaidAmount),
                VisitsCount = g.Count(),
                LastVisitDate = g.Max(j => j.InsertDate)
            })
            .FirstOrDefaultAsync();

        var dto = new ClientDto
        {
            Id = client.Id,
            Name = client.Name,
            Phone = client.Phone,
            SecondPhone = client.SecondPhone,
            Email = client.Email,
            NationalId = client.NationalId,
            CarPlate = client.CarPlate,
            CarModel = client.CarModel,
            Address = client.Address,
            Notes = client.Notes,
            Type = client.Type,
            CreditLimit = client.CreditLimit,
            SourceLookupId = client.SourceLookupId,
            SourceName = client.SourceLookup?.LabelAr,
            PreferredContactMethod = client.PreferredContactMethod,
            AcceptsMessages = client.AcceptsMessages,
            CurrentBalance = reconciledBalance,
            TotalSpent = stat?.TotalSpent ?? 0,
            VisitsCount = stat?.VisitsCount ?? 0,
            LastVisitDate = stat?.LastVisitDate,
            VehiclesCount = client.Vehicles.Count,
            Vehicles = client.Vehicles.Select(v => new VehicleDto
            {
                Id = v.Id,
                ClientId = v.ClientId,
                ClientName = client.Name,
                PlateNumber = v.PlateNumber,
                Brand = v.Brand,
                BrandLookupId = v.BrandLookupId,
                BrandName = v.BrandLookup?.LabelAr ?? v.Brand,
                Model = v.Model,
                Year = v.Year,
                Color = v.Color,
                ColorLookupId = v.ColorLookupId,
                ColorName = v.ColorLookup?.LabelAr ?? v.Color,
                ColorCode = v.ColorLookup?.ColorCode,
                VIN = v.VIN,
                CurrentMileage = v.CurrentMileage,
                FuelType = v.FuelType,
                FuelTypeLookupId = v.FuelTypeLookupId,
                FuelTypeName = v.FuelTypeLookup?.LabelAr ?? v.FuelType,
                Notes = v.Notes,
                IsActive = v.IsActive
            }).ToList(),
            Tags = client.Tags.Where(t => t.TagLookupValue != null).Select(t => new ClientTagDto
            {
                Id = t.Id,
                TagLookupValueId = t.TagLookupValueId,
                Value = t.TagLookupValue!.Value,
                LabelAr = t.TagLookupValue.LabelAr,
                ColorCode = t.TagLookupValue.ColorCode
            }).ToList(),
            InsertDate = client.InsertDate
        };

        return Ok(new SingleObjectResponseModel<ClientDto>
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تم جلب بيانات العميل بنجاح",
            SingleObject = dto
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ClientCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.Phone))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "اسم العميل ورقم الهاتف مطلوبان." });

        if (!string.IsNullOrWhiteSpace(dto.Phone))
        {
            var p = dto.Phone.Trim();
            var checkDigits = p.StartsWith("+") ? p[1..] : p;
            if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
        }
        if (!string.IsNullOrWhiteSpace(dto.SecondPhone))
        {
            var p = dto.SecondPhone.Trim();
            var checkDigits = p.StartsWith("+") ? p[1..] : p;
            if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف الثاني غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
        }
        if (!string.IsNullOrWhiteSpace(dto.NationalId))
        {
            var nid = dto.NationalId.Trim();
            if (nid.Length != 14 || !nid.All(char.IsDigit))
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الرقم القومي غير صالح. يجب أن يتكون من 14 رقماً بالضبط وبدون حروف أو رموز." });
        }

        var branchId = GetUserBranchId();
        var normalizedPhone = NormalizePhoneNumber(dto.Phone);

        try
        {
            var existingClient = await _context.Clients
                .FirstOrDefaultAsync(c => c.Phone == normalizedPhone && c.BranchId == branchId && !c.IsDeleted);

            if (existingClient != null)
            {
                return BadRequest(new SingleObjectResponseModel
                {
                    IsDone = false,
                    ReturnMessage = $"يوجد عميل مسجل بالفعل بهذا الهاتف ({existingClient.Name})."
                });
            }

            var client = new Client
            {
                BranchId = branchId,
                Name = dto.Name.Trim(),
                Phone = normalizedPhone,
                SecondPhone = !string.IsNullOrWhiteSpace(dto.SecondPhone) ? NormalizePhoneNumber(dto.SecondPhone) : null,
                Email = dto.Email?.Trim(),
                NationalId = dto.NationalId?.Trim(),
                Address = dto.Address?.Trim(),
                Notes = dto.Notes?.Trim(),
                Type = dto.Type,
                CreditLimit = dto.CreditLimit,
                SourceLookupId = dto.SourceLookupId > 0 ? dto.SourceLookupId : null,
                PreferredContactMethod = dto.PreferredContactMethod ?? "phone",
                AcceptsMessages = dto.AcceptsMessages,
                CurrentBalance = dto.InitialBalance,
                OpeningBalance = dto.InitialBalance,
                InsertDate = DateTime.UtcNow
            };

            await _context.Clients.AddAsync(client);
            await _context.SaveChangesAsync();

            // 1. Tags
            if (dto.TagIds != null && dto.TagIds.Count > 0)
            {
                var validTagIds = dto.TagIds.Where(t => t > 0).ToList();
                if (validTagIds.Any())
                {
                    var lookupLabels = await _context.LookupValues
                        .Where(lv => validTagIds.Contains(lv.Id))
                        .ToDictionaryAsync(lv => lv.Id, lv => lv.LabelAr ?? lv.Value ?? "وسم");

                    foreach (var tId in validTagIds)
                    {
                        var tagName = lookupLabels.TryGetValue(tId, out var lbl) ? lbl : "وسم";
                        await _context.ClientTags.AddAsync(new ClientTag
                        {
                            BranchId = branchId,
                            ClientId = client.Id,
                            TagName = tagName,
                            TagLookupValueId = tId,
                            InsertDate = DateTime.UtcNow
                        });
                    }
                    await _context.SaveChangesAsync();
                }
            }

            // 2. Initial Vehicle (if provided)
            if (dto.InitialVehicle != null && !string.IsNullOrWhiteSpace(dto.InitialVehicle.PlateNumber))
            {
                var vehicle = new Vehicle
                {
                    BranchId = branchId,
                    ClientId = client.Id,
                    PlateNumber = dto.InitialVehicle.PlateNumber.Trim(),
                    Brand = string.IsNullOrWhiteSpace(dto.InitialVehicle.Brand) ? "غير محدد" : dto.InitialVehicle.Brand.Trim(),
                    BrandLookupId = dto.InitialVehicle.BrandLookupId > 0 ? dto.InitialVehicle.BrandLookupId : null,
                    Model = dto.InitialVehicle.Model?.Trim() ?? "",
                    Year = dto.InitialVehicle.Year,
                    Color = dto.InitialVehicle.Color?.Trim(),
                    ColorLookupId = dto.InitialVehicle.ColorLookupId > 0 ? dto.InitialVehicle.ColorLookupId : null,
                    VIN = dto.InitialVehicle.VIN?.Trim(),
                    CurrentMileage = dto.InitialVehicle.CurrentMileage,
                    FuelType = dto.InitialVehicle.FuelType?.Trim(),
                    FuelTypeLookupId = dto.InitialVehicle.FuelTypeLookupId > 0 ? dto.InitialVehicle.FuelTypeLookupId : null,
                    Notes = dto.InitialVehicle.Notes?.Trim(),
                    IsActive = true,
                    InsertDate = DateTime.UtcNow
                };
                await _context.Vehicles.AddAsync(vehicle);

                // Also keep legacy fields synchronized
                client.CarPlate = vehicle.PlateNumber;
                client.CarModel = $"{vehicle.Brand} {vehicle.Model}".Trim();
                await _context.SaveChangesAsync();
            }

            return Ok(new SingleObjectResponseModel<object>
            {
                ErrorCode = ErrorCatalog.noError,
                IsDone = true,
                ReturnMessage = "تمت إضافة ملف العميل ومركبته بنجاح.",
                SingleObject = new { client.Id, client.Name }
            });
        }
        catch (DbUpdateException dbEx)
        {
            var innerMsg = dbEx.InnerException?.InnerException?.Message ?? dbEx.InnerException?.Message ?? dbEx.Message;
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"تعذر إضافة العميل في قاعدة البيانات: {innerMsg}"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"حدث خطأ أثناء إضافة العميل: {ex.Message}"
            });
        }
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] ClientUpdateDto dto)
    {
        if (!string.IsNullOrWhiteSpace(dto.Phone))
        {
            var p = dto.Phone.Trim();
            var checkDigits = p.StartsWith("+") ? p[1..] : p;
            if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
        }
        if (!string.IsNullOrWhiteSpace(dto.SecondPhone))
        {
            var p = dto.SecondPhone.Trim();
            var checkDigits = p.StartsWith("+") ? p[1..] : p;
            if (!checkDigits.All(char.IsDigit) || checkDigits.Length < 7 || checkDigits.Length > 15)
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف الثاني غير صالح. يجب أن يتكون من أرقام فقط (7 إلى 15 رقماً)." });
        }
        if (!string.IsNullOrWhiteSpace(dto.NationalId))
        {
            var nid = dto.NationalId.Trim();
            if (nid.Length != 14 || !nid.All(char.IsDigit))
                return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الرقم القومي غير صالح. يجب أن يتكون من 14 رقماً بالضبط وبدون حروف أو رموز." });
        }

        var branchId = GetUserBranchId();
        var client = await _context.Clients
            .Include(c => c.Tags)
            .FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);

        if (client == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });

        client.Name = dto.Name.Trim();
        client.Phone = NormalizePhoneNumber(dto.Phone);
        client.SecondPhone = !string.IsNullOrWhiteSpace(dto.SecondPhone) ? NormalizePhoneNumber(dto.SecondPhone) : null;
        client.Email = dto.Email?.Trim();
        client.NationalId = dto.NationalId?.Trim();
        client.Address = dto.Address?.Trim();
        client.Notes = dto.Notes?.Trim();
        client.Type = dto.Type;
        client.CreditLimit = dto.CreditLimit;
        client.SourceLookupId = dto.SourceLookupId;
        client.PreferredContactMethod = dto.PreferredContactMethod ?? client.PreferredContactMethod;
        client.AcceptsMessages = dto.AcceptsMessages;
        client.LastUpdate = DateTime.UtcNow;

        // Update tags
        if (dto.TagIds != null)
        {
            _context.ClientTags.RemoveRange(client.Tags);
            var lookupLabels = await _context.LookupValues
                .Where(lv => dto.TagIds.Contains(lv.Id))
                .ToDictionaryAsync(lv => lv.Id, lv => lv.LabelAr ?? lv.Value ?? "وسم");

            foreach (var tId in dto.TagIds)
            {
                var tagName = lookupLabels.TryGetValue(tId, out var lbl) ? lbl : "وسم";
                await _context.ClientTags.AddAsync(new ClientTag
                {
                    BranchId = branchId,
                    ClientId = client.Id,
                    TagName = tagName,
                    TagLookupValueId = tId,
                    InsertDate = DateTime.UtcNow
                });
            }
        }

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
        client.DeleteUserCode = User.Identity?.Name ?? "Admin";
        client.LastUpdate = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            ErrorCode = ErrorCatalog.noError,
            IsDone = true,
            ReturnMessage = "تم حذف العميل بنجاح."
        });
    }

    // ==========================================
    // 2. Client Vehicles Sub-resource
    // ==========================================

    [HttpGet("{id}/vehicles")]
    public async Task<IActionResult> GetClientVehicles(int id)
    {
        var branchId = GetUserBranchId();
        var vehicles = await _context.Vehicles
            .Include(v => v.BrandLookup)
            .Include(v => v.ColorLookup)
            .Include(v => v.FuelTypeLookup)
            .Where(v => v.ClientId == id && v.BranchId == branchId && !v.IsDeleted)
            .OrderBy(v => v.PlateNumber)
            .Select(v => new VehicleDto
            {
                Id = v.Id,
                ClientId = v.ClientId,
                PlateNumber = v.PlateNumber,
                Brand = v.Brand,
                BrandLookupId = v.BrandLookupId,
                BrandName = v.BrandLookup != null ? v.BrandLookup.LabelAr : v.Brand,
                Model = v.Model,
                Year = v.Year,
                Color = v.Color,
                ColorLookupId = v.ColorLookupId,
                ColorName = v.ColorLookup != null ? v.ColorLookup.LabelAr : v.Color,
                ColorCode = v.ColorLookup != null ? v.ColorLookup.ColorCode : null,
                VIN = v.VIN,
                CurrentMileage = v.CurrentMileage,
                FuelType = v.FuelType,
                FuelTypeLookupId = v.FuelTypeLookupId,
                FuelTypeName = v.FuelTypeLookup != null ? v.FuelTypeLookup.LabelAr : v.FuelType,
                Notes = v.Notes,
                IsActive = v.IsActive,
                ServiceJobsCount = v.JobCards.Count(j => !j.IsDeleted)
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<VehicleDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب مركبات العميل بنجاح",
            Objects = vehicles
        });
    }

    [HttpPost("{id}/vehicles")]
    public async Task<IActionResult> AddVehicle(int id, [FromBody] VehicleCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.PlateNumber))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم اللوحة مطلوب." });

        var branchId = GetUserBranchId();
        var client = await _context.Clients
            .FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);

        if (client == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل غير موجود." });

        var vehicle = new Vehicle
        {
            BranchId = branchId,
            ClientId = id,
            PlateNumber = dto.PlateNumber.Trim(),
            NormalizedPlate = HistoricalCashbookParser.NormalizePlate(dto.PlateNumber),
            Brand = string.IsNullOrWhiteSpace(dto.Brand) ? "غير محدد" : dto.Brand.Trim(),
            BrandLookupId = dto.BrandLookupId,
            Model = dto.Model?.Trim() ?? "",
            Year = dto.Year,
            Color = dto.Color?.Trim(),
            ColorLookupId = dto.ColorLookupId,
            VIN = dto.VIN?.Trim(),
            CurrentMileage = dto.CurrentMileage,
            FuelType = dto.FuelType?.Trim(),
            FuelTypeLookupId = dto.FuelTypeLookupId,
            Notes = dto.Notes?.Trim(),
            IsActive = true,
            InsertDate = DateTime.UtcNow
        };

        await _context.Vehicles.AddAsync(vehicle);

        // Update client's default car plate if not set
        if (string.IsNullOrWhiteSpace(client.CarPlate))
        {
            client.CarPlate = vehicle.PlateNumber;
            client.CarModel = $"{vehicle.Brand} {vehicle.Model}".Trim();
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تمت إضافة المركبة بنجاح",
            SingleObject = new { vehicle.Id, vehicle.PlateNumber }
        });
    }

    [HttpPut("vehicles/{vehicleId}")]
    public async Task<IActionResult> UpdateVehicle(int vehicleId, [FromBody] VehicleUpdateDto dto)
    {
        var branchId = GetUserBranchId();
        var vehicle = await _context.Vehicles
            .FirstOrDefaultAsync(v => v.Id == vehicleId && v.BranchId == branchId && !v.IsDeleted);

        if (vehicle == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المركبة غير موجودة." });

        vehicle.PlateNumber = dto.PlateNumber.Trim();
        vehicle.NormalizedPlate = HistoricalCashbookParser.NormalizePlate(dto.PlateNumber);
        vehicle.Brand = dto.Brand?.Trim();
        vehicle.BrandLookupId = dto.BrandLookupId;
        vehicle.Model = dto.Model?.Trim();
        vehicle.Year = dto.Year;
        vehicle.Color = dto.Color?.Trim();
        vehicle.ColorLookupId = dto.ColorLookupId;
        vehicle.VIN = dto.VIN?.Trim();
        vehicle.CurrentMileage = dto.CurrentMileage;
        vehicle.FuelType = dto.FuelType?.Trim();
        vehicle.FuelTypeLookupId = dto.FuelTypeLookupId;
        vehicle.Notes = dto.Notes?.Trim();
        vehicle.IsActive = dto.IsActive;
        vehicle.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم تحديث بيانات المركبة بنجاح" });
    }

    [HttpDelete("vehicles/{vehicleId}")]
    public async Task<IActionResult> DeleteVehicle(int vehicleId)
    {
        var branchId = GetUserBranchId();
        var vehicle = await _context.Vehicles
            .FirstOrDefaultAsync(v => v.Id == vehicleId && v.BranchId == branchId && !v.IsDeleted);

        if (vehicle == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المركبة غير موجودة." });

        vehicle.IsDeleted = true;
        vehicle.DeleteDate = DateTime.UtcNow;
        vehicle.DeleteUserCode = User.Identity?.Name ?? "Admin";
        vehicle.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم حذف المركبة بنجاح" });
    }

    [HttpGet("vehicles/{vehicleId}/history")]
    public async Task<IActionResult> GetVehicleHistory(int vehicleId)
    {
        var branchId = GetUserBranchId();
        var vehicle = await _context.Vehicles
            .Include(v => v.Client)
            .FirstOrDefaultAsync(v => v.Id == vehicleId && v.BranchId == branchId && !v.IsDeleted);

        if (vehicle == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المركبة غير موجودة." });

        var jobs = await _context.JobCards
            .Include(j => j.Services)
            .Include(j => j.Products)
            .Where(j => j.BranchId == branchId && !j.IsDeleted && 
                (j.VehicleId == vehicleId || 
                 (!string.IsNullOrEmpty(vehicle.NormalizedPlate) && j.CarPlate != null && j.CarPlate != "—" &&
                  (j.CarPlate == vehicle.PlateNumber || j.CarPlate.Replace(" ", "").ToLower() == vehicle.NormalizedPlate))))
            .OrderByDescending(j => j.ClosedDate ?? j.InsertDate)
            .ToListAsync();

        var historyItems = jobs.Select(j => new
        {
            j.Id,
            j.JobNumber,
            Date = j.ClosedDate ?? j.InsertDate,
            j.CustomerName,
            j.CustomerPhone,
            CarPlate = j.CarPlate,
            CarModel = j.CarModel,
            Odometer = j.Odometer,
            Status = j.Status.ToString(),
            StatusText = j.Status switch
            {
                JobCardStatus.Open => "قيد العمل",
                JobCardStatus.Done => "مكتمل",
                JobCardStatus.Paid => "مدفوع ومغلق",
                JobCardStatus.Cancelled => "ملغي",
                _ => "غير محدد"
            },
            Amount = j.TotalAmount,
            PaidAmount = j.PaidAmount,
            RemainingBalance = j.RemainingBalance,
            IsHistorical = j.IsHistorical,
            Source = j.Source ?? (j.IsHistorical ? "Imported" : "System"),
            RawImportedText = j.RawImportedText,
            Notes = j.Notes,
            Services = j.Services.Where(s => !s.IsDeleted).Select(s => new { s.Id, s.ServiceName, s.Price, s.Category }).ToList(),
            Products = j.Products.Where(p => !p.IsDeleted).Select(p => new { p.Id, p.ProductName, p.Quantity, p.UnitPrice, p.TotalPrice }).ToList()
        }).ToList();

        var result = new
        {
            vehicle = new
            {
                vehicle.Id,
                vehicle.PlateNumber,
                vehicle.NormalizedPlate,
                vehicle.Brand,
                vehicle.Model,
                vehicle.Year,
                vehicle.Color,
                vehicle.CurrentMileage,
                vehicle.ClientId,
                ClientName = vehicle.Client?.Name ?? "غير محدد",
                ClientPhone = vehicle.Client?.Phone ?? "—"
            },
            totalVisits = historyItems.Count,
            totalSpent = historyItems.Sum(h => h.Amount),
            lastRecordedMileage = historyItems.Where(h => h.Odometer.HasValue).Select(h => h.Odometer!.Value).DefaultIfEmpty(vehicle.CurrentMileage ?? 0).Max(),
            history = historyItems
        };

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم جلب سجل صيانة المركبة بنجاح",
            SingleObject = result
        });
    }

    [HttpGet("vehicles/by-plate/{plate}/lookup")]
    public async Task<IActionResult> LookupVehicleByPlate(string plate)
    {
        if (string.IsNullOrWhiteSpace(plate))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى إدخال رقم اللوحة للبحث." });

        var branchId = GetUserBranchId();
        string cleanPlate = plate.Trim();
        string normPlate = HistoricalCashbookParser.NormalizePlate(cleanPlate);

        var vehicle = await _context.Vehicles
            .Include(v => v.Client)
            .FirstOrDefaultAsync(v => v.BranchId == branchId && !v.IsDeleted &&
                (v.PlateNumber == cleanPlate || (v.NormalizedPlate != null && v.NormalizedPlate == normPlate) ||
                 v.PlateNumber.Replace(" ", "").ToLower() == normPlate));

        Client? client = vehicle?.Client;
        if (client == null)
        {
            client = await _context.Clients
                .FirstOrDefaultAsync(c => c.BranchId == branchId && !c.IsDeleted &&
                    (c.CarPlate == cleanPlate || (c.CarPlate != null && c.CarPlate.Replace(" ", "").ToLower() == normPlate)));
        }

        List<JobCard> lastJobs = new();
        if (vehicle != null || client != null)
        {
            int? vId = vehicle?.Id;
            int? cId = client?.Id;

            lastJobs = await _context.JobCards
                .Include(j => j.Services)
                .Include(j => j.Products)
                .Where(j => j.BranchId == branchId && !j.IsDeleted &&
                    ((vId.HasValue && j.VehicleId == vId.Value) ||
                     (cId.HasValue && j.ClientId == cId.Value) ||
                     j.CarPlate == cleanPlate ||
                     (normPlate != "" && j.CarPlate != null && j.CarPlate.Replace(" ", "").ToLower() == normPlate)))
                .OrderByDescending(j => j.ClosedDate ?? j.InsertDate)
                .Take(5)
                .ToListAsync();
        }

        var recentVisits = lastJobs.Select(j => new
        {
            j.Id,
            j.JobNumber,
            Date = j.ClosedDate ?? j.InsertDate,
            j.Odometer,
            Amount = j.TotalAmount,
            IsHistorical = j.IsHistorical,
            Services = j.Services.Where(s => !s.IsDeleted).Select(s => s.ServiceName).ToList(),
            Products = j.Products.Where(p => !p.IsDeleted).Select(p => p.ProductName).ToList(),
            Notes = j.Notes
        }).ToList();

        int? maxKm = recentVisits.Where(v => v.Odometer.HasValue).Select(v => v.Odometer!.Value).DefaultIfEmpty(vehicle?.CurrentMileage ?? 0).Max();
        if (maxKm == 0 && (vehicle?.CurrentMileage ?? 0) > 0) maxKm = vehicle?.CurrentMileage;

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = vehicle != null || client != null ? "تم العثور على بيانات المركبة" : "لم يتم العثور على مركبة بهذه اللوحة مسبقاً",
            SingleObject = new
            {
                found = vehicle != null || client != null,
                vehicle = vehicle != null ? new
                {
                    vehicle.Id,
                    vehicle.PlateNumber,
                    vehicle.Brand,
                    vehicle.Model,
                    vehicle.Color,
                    vehicle.CurrentMileage,
                    vehicle.ClientId
                } : null,
                client = client != null ? new
                {
                    client.Id,
                    client.Name,
                    client.Phone,
                    client.CarPlate,
                    client.CarModel
                } : null,
                lastOdometer = maxKm,
                lastVisits = recentVisits
            }
        });
    }

    public class ChangeVehicleOwnerDto
    {
        public int NewClientId { get; set; }
    }

    [HttpPut("vehicles/{vehicleId}/change-owner")]
    public async Task<IActionResult> ChangeVehicleOwner(int vehicleId, [FromBody] ChangeVehicleOwnerDto dto)
    {
        var branchId = GetUserBranchId();
        var vehicle = await _context.Vehicles
            .FirstOrDefaultAsync(v => v.Id == vehicleId && v.BranchId == branchId && !v.IsDeleted);

        if (vehicle == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "المركبة غير موجودة." });

        var newClient = await _context.Clients
            .FirstOrDefaultAsync(c => c.Id == dto.NewClientId && c.BranchId == branchId && !c.IsDeleted);

        if (newClient == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العميل الجديد غير موجود." });

        vehicle.ClientId = dto.NewClientId;
        vehicle.LastUpdate = DateTime.UtcNow;

        if (string.IsNullOrWhiteSpace(newClient.CarPlate))
        {
            newClient.CarPlate = vehicle.PlateNumber;
            newClient.CarModel = $"{vehicle.Brand} {vehicle.Model}".Trim();
        }

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = $"تم نقل ملكية المركبة {vehicle.PlateNumber} بنجاح إلى العميل {newClient.Name} مع الحفاظ على كامل سجل الصيانات السابق."
        });
    }

    // ==========================================
    // 3. Statement & Payments
    // ==========================================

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
            ReturnMessage = "تم جلب كشف الحساب بنجاح",
            Objects = ordered,
            TotalCount = ordered.Count
        });
    }

    [HttpPost("record-payment")]
    [PostingGate]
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
            var clientBalanceBefore = client.CurrentBalance;

            if (dto.JobCardId.HasValue && dto.JobCardId.Value > 0)
            {
                var jc = await _context.JobCards.FirstOrDefaultAsync(j => j.Id == dto.JobCardId.Value && !j.IsDeleted);
                if (jc != null)
                {
                    jc.PaidAmount += dto.Amount;
                    jc.RemainingBalance = Math.Max(0, jc.TotalAmount - jc.PaidAmount);
                    if (jc.RemainingBalance == 0) jc.Status = JobCardStatus.Paid;
                }
            }

            // 1. Create ClientPayment and Deposit into Accounts (supporting Splits)
            var clientSplits = (dto.Splits != null && dto.Splits.Any(s => s.Amount > 0))
                ? dto.Splits.Where(s => s.Amount > 0).ToList()
                : new List<Contracts.DTOs.Finance.PaymentSplitDto>
                {
                    new Contracts.DTOs.Finance.PaymentSplitDto
                    {
                        Method = dto.PaymentMethod,
                        Amount = dto.Amount,
                        FinancialAccountId = dto.FinancialAccountId
                    }
                };

            var activeDrawer = await _context.DailyClosings
                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.Status == CashDrawerStatus.Open && !d.IsDeleted);

            foreach (var split in clientSplits)
            {
                var payment = new ClientPayment
                {
                    BranchId = branchId,
                    ClientId = client.Id,
                    JobCardId = dto.JobCardId,
                    Amount = split.Amount,
                    PaymentMethod = split.Method,
                    FinancialAccountId = split.FinancialAccountId,
                    Reference = dto.Reference ?? split.Reference ?? $"سند قبض دفعة عميل",
                    Notes = dto.Notes,
                    CreatedByUserName = currentUserName,
                    PaymentDate = _clock.UtcNow,
                    InsertDate = _clock.UtcNow
                };
                await _context.ClientPayments.AddAsync(payment);

                FinancialAccount? account = null;
                if (split.FinancialAccountId.HasValue && split.FinancialAccountId.Value > 0)
                {
                    account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == split.FinancialAccountId.Value && a.BranchId == branchId);
                }
                if (account == null)
                {
                    var targetAccountType = (split.Method == PaymentMethod.BankTransfer || split.Method == PaymentMethod.Card)
                        ? FinancialAccountType.BankAccount
                        : (split.Method == PaymentMethod.InstaPay
                            ? FinancialAccountType.InstaPay
                            : FinancialAccountType.CashBox);

                    account = await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == targetAccountType && a.IsActive && !a.IsDeleted)
                        ?? await _context.FinancialAccounts.FirstOrDefaultAsync(a => a.BranchId == branchId && a.AccountType == FinancialAccountType.CashBox && a.IsActive);
                }

                if (account != null)
                {
                    var balanceBefore = account.CurrentBalance;
                    account.CurrentBalance += split.Amount;

                    var finTx = new FinancialTransaction
                    {
                        BranchId = branchId,
                        AccountId = account.Id,
                        TransactionType = FinancialTransactionType.Income,
                        Amount = split.Amount,
                        BalanceBefore = balanceBefore,
                        BalanceAfter = account.CurrentBalance,
                        TransactionDate = _clock.UtcNow,
                        Reference = $"تحصيل من العميل: {client.Name}",
                        JobCardId = dto.JobCardId,
                        Notes = dto.Notes ?? $"سداد دفعة لحساب العميل ({split.Method})",
                        UserName = currentUserName,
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

            await _context.SaveChangesAsync();
            await RecalculateClientBalanceInternalAsync(_context, client.Id, branchId);
            _auditTrail.Record(
                branchId,
                "ClientPayment.Created",
                dto.Notes ?? dto.Reference,
                new { balance = clientBalanceBefore },
                new { client.Id, amount = dto.Amount, balance = client.CurrentBalance, dto.JobCardId },
                null,
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                currentUserName,
                HttpContext.Connection.RemoteIpAddress?.ToString());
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
