using Contracts.DTOs.Lookups;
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
public class LookupsController : ControllerBase
{
    private readonly RepositoryContext _context;

    public LookupsController(RepositoryContext context)
    {
        _context = context;
    }

    private int GetCurrentBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        if (int.TryParse(branchClaim, out var bid) && bid > 0)
        {
            return bid;
        }
        return (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            ? _context.CurrentBranchId.Value
            : 1;
    }

    // ==========================================
    // 1. Types Management
    // ==========================================

    [HttpGet("types")]
    public async Task<IActionResult> GetTypes()
    {
        await EnsureDefaultLookupsAsync(_context, GetCurrentBranchId());

        var types = await _context.LookupTypes
            .Where(t => !t.IsDeleted)
            .OrderBy(t => t.NameAr)
            .Select(t => new LookupTypeDto
            {
                Id = t.Id,
                Code = t.Code,
                NameAr = t.NameAr,
                NameEn = t.NameEn,
                Description = t.Description,
                IsSystem = t.IsSystem,
                ValuesCount = t.Values.Count(v => !v.IsDeleted)
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<LookupTypeDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب تصنيفات البيانات الأساسية بنجاح",
            Objects = types
        });
    }

    [HttpGet("types/{code}")]
    public async Task<IActionResult> GetTypeByCode([FromRoute] string code)
    {
        await EnsureDefaultLookupsAsync(_context, GetCurrentBranchId());

        var type = await _context.LookupTypes
            .Include(t => t.Values.Where(v => !v.IsDeleted).OrderBy(v => v.SortOrder))
            .FirstOrDefaultAsync(t => t.Code == code.ToLower().Trim() && !t.IsDeleted);

        if (type == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "التصنيف غير موجود." });

        var dto = new LookupTypeDto
        {
            Id = type.Id,
            Code = type.Code,
            NameAr = type.NameAr,
            NameEn = type.NameEn,
            Description = type.Description,
            IsSystem = type.IsSystem,
            ValuesCount = type.Values.Count,
            Values = type.Values.Select(v => new LookupValueDto
            {
                Id = v.Id,
                LookupTypeId = v.LookupTypeId,
                LookupTypeCode = type.Code,
                Value = v.Value,
                LabelAr = v.LabelAr,
                LabelEn = v.LabelEn,
                SortOrder = v.SortOrder,
                IsActive = v.IsActive,
                IsDefault = v.IsDefault,
                ColorCode = v.ColorCode
            }).ToList()
        };

        return Ok(new SingleObjectResponseModel<LookupTypeDto>
        {
            IsDone = true,
            ReturnMessage = "تم جلب بيانات التصنيف وقيمه بنجاح",
            SingleObject = dto
        });
    }

    // ==========================================
    // 2. Fast Values Access (For Dropdowns & Caching)
    // ==========================================

    [HttpGet("values/{typeCode}")]
    public async Task<IActionResult> GetActiveValues([FromRoute] string typeCode)
    {
        await EnsureDefaultLookupsAsync();

        var normalizedCode = typeCode.ToLower().Trim();
        var values = await _context.LookupValues
            .Where(v => !v.IsDeleted && v.IsActive && v.LookupType != null && v.LookupType.Code == normalizedCode && !v.LookupType.IsDeleted)
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.LabelAr)
            .Select(v => new LookupValueDto
            {
                Id = v.Id,
                LookupTypeId = v.LookupTypeId,
                LookupTypeCode = normalizedCode,
                Value = v.Value,
                LabelAr = v.LabelAr,
                LabelEn = v.LabelEn,
                SortOrder = v.SortOrder,
                IsActive = v.IsActive,
                IsDefault = v.IsDefault,
                ColorCode = v.ColorCode
            })
            .ToListAsync();

        return Ok(new ListOfObjectsResponseModel<LookupValueDto>
        {
            IsDone = true,
            ReturnMessage = $"تم جلب قيم {typeCode} بنجاح",
            Objects = values
        });
    }

    [HttpGet("all-active")]
    public async Task<IActionResult> GetAllActive()
    {
        await EnsureDefaultLookupsAsync();

        var values = await _context.LookupValues
            .Include(v => v.LookupType)
            .Where(v => !v.IsDeleted && v.IsActive && v.LookupType != null && !v.LookupType.IsDeleted)
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.LabelAr)
            .Select(v => new LookupValueDto
            {
                Id = v.Id,
                LookupTypeId = v.LookupTypeId,
                LookupTypeCode = v.LookupType!.Code,
                Value = v.Value,
                LabelAr = v.LabelAr,
                LabelEn = v.LabelEn,
                SortOrder = v.SortOrder,
                IsActive = v.IsActive,
                IsDefault = v.IsDefault,
                ColorCode = v.ColorCode
            })
            .ToListAsync();

        var dictionary = values
            .GroupBy(v => v.LookupTypeCode)
            .ToDictionary(g => g.Key, g => g.ToList());

        return Ok(new SingleObjectResponseModel<Dictionary<string, List<LookupValueDto>>>
        {
            IsDone = true,
            ReturnMessage = "تم جلب جميع القوائم المنسدلة النشطة بنجاح",
            SingleObject = dictionary
        });
    }

    // ==========================================
    // 3. Values Management (CRUD)
    // ==========================================

    [HttpPost("values")]
    public async Task<IActionResult> CreateValue([FromBody] LookupValueCreateDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Value) || string.IsNullOrWhiteSpace(dto.LabelAr))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "الكود والاسم بالعربي مطلوبان." });

        int typeId = 0;
        if (dto.LookupTypeId.HasValue && dto.LookupTypeId.Value > 0)
        {
            typeId = dto.LookupTypeId.Value;
        }
        else if (!string.IsNullOrWhiteSpace(dto.LookupTypeCode))
        {
            var t = await _context.LookupTypes.FirstOrDefaultAsync(x => x.Code == dto.LookupTypeCode.ToLower().Trim() && !x.IsDeleted);
            if (t != null) typeId = t.Id;
        }

        if (typeId == 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى تحديد التصنيف التابع له هذا العنصر." });

        var exists = await _context.LookupValues
            .AnyAsync(v => v.LookupTypeId == typeId && v.Value == dto.Value.Trim() && !v.IsDeleted);

        if (exists)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "هذا الكود مسجل بالفعل في هذا التصنيف." });

        var branchId = GetCurrentBranchId();
        var val = new LookupValue
        {
            BranchId = branchId,
            LookupTypeId = typeId,
            Value = dto.Value.Trim(),
            LabelAr = dto.LabelAr.Trim(),
            LabelEn = dto.LabelEn?.Trim(),
            SortOrder = dto.SortOrder,
            IsActive = dto.IsActive,
            IsDefault = dto.IsDefault,
            ColorCode = dto.ColorCode?.Trim(),
            InsertDate = DateTime.UtcNow
        };

        await _context.LookupValues.AddAsync(val);
        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel<LookupValueDto>
        {
            IsDone = true,
            ReturnMessage = "تمت إضافة العنصر بنجاح",
            SingleObject = new LookupValueDto
            {
                Id = val.Id,
                LookupTypeId = val.LookupTypeId,
                Value = val.Value,
                LabelAr = val.LabelAr,
                LabelEn = val.LabelEn,
                SortOrder = val.SortOrder,
                IsActive = val.IsActive,
                IsDefault = val.IsDefault,
                ColorCode = val.ColorCode
            }
        });
    }

    [HttpPut("values/{id}")]
    public async Task<IActionResult> UpdateValue([FromRoute] int id, [FromBody] LookupValueUpdateDto dto)
    {
        var val = await _context.LookupValues.FirstOrDefaultAsync(v => v.Id == id && !v.IsDeleted);
        if (val == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العنصر غير موجود." });

        val.Value = dto.Value.Trim();
        val.LabelAr = dto.LabelAr.Trim();
        val.LabelEn = dto.LabelEn?.Trim();
        val.SortOrder = dto.SortOrder;
        val.IsActive = dto.IsActive;
        val.IsDefault = dto.IsDefault;
        val.ColorCode = dto.ColorCode?.Trim();
        val.LastUpdate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم تحديث العنصر بنجاح" });
    }

    [HttpDelete("values/{id}")]
    public async Task<IActionResult> DeleteValue([FromRoute] int id)
    {
        var val = await _context.LookupValues.FirstOrDefaultAsync(v => v.Id == id && !v.IsDeleted);
        if (val == null)
            return NotFound(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "العنصر غير موجود." });

        val.IsDeleted = true;
        val.DeleteDate = DateTime.UtcNow;
        val.DeleteUserCode = User.Identity?.Name ?? "Admin";

        await _context.SaveChangesAsync();

        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تم حذف العنصر بنجاح" });
    }

    // ==========================================
    // 4. Default Lookups Auto-Seed
    // ==========================================

    [HttpPost("seed-defaults")]
    public async Task<IActionResult> ForceSeedDefaults()
    {
        await EnsureDefaultLookupsAsync(force: true);
        return Ok(new SingleObjectResponseModel { IsDone = true, ReturnMessage = "تمت زراعة وتحديث البيانات الأساسية الافتراضية بنجاح" });
    }

    private Task EnsureDefaultLookupsAsync(bool force = false) => EnsureDefaultLookupsAsync(_context, GetCurrentBranchId(), force);

    public static async Task EnsureDefaultLookupsAsync(RepositoryContext context, int branchId, bool force = false)
    {
        int effectiveBranchId = (context.CurrentBranchId.HasValue && context.CurrentBranchId.Value > 0)
            ? context.CurrentBranchId.Value
            : (branchId > 0 ? branchId : 1);

        if (!force && await context.LookupTypes.AnyAsync(t => !t.IsDeleted))
        {
            return;
        }

        var defaultData = new List<(string Code, string NameAr, string NameEn, string Desc, List<(string Val, string Ar, string En, string? Color)> Values)>
        {
            ("vehicle_brand", "ماركات السيارات والمركبات", "Vehicle Brands", "قائمة ماركات ومصنعي السيارات", new List<(string, string, string, string?)>
            {
                ("toyota", "تويوتا", "Toyota", null),
                ("hyundai", "هيونداي", "Hyundai", null),
                ("kia", "كيا", "Kia", null),
                ("nissan", "نيسان", "Nissan", null),
                ("chevrolet", "شيفروليه", "Chevrolet", null),
                ("mitsubishi", "ميتسوبيشي", "Mitsubishi", null),
                ("fiat", "فيات", "Fiat", null),
                ("renault", "رينو", "Renault", null),
                ("peugeot", "بيجو", "Peugeot", null),
                ("skoda", "سكودا", "Skoda", null),
                ("volkswagen", "فولكس فاجن", "Volkswagen", null),
                ("opel", "أوبل", "Opel", null),
                ("bmw", "بي إم دبليو", "BMW", null),
                ("mercedes", "مرسيدس بنز", "Mercedes-Benz", null),
                ("audi", "أودي", "Audi", null),
                ("mg", "إم جي", "MG", null),
                ("chery", "شيري", "Chery", null),
                ("geely", "جيلي", "Geely", null),
                ("suzuki", "سوزوكي", "Suzuki", null),
                ("ford", "فورد", "Ford", null),
                ("jeep", "جيب", "Jeep", null),
                ("honda", "هوندا", "Honda", null),
                ("byd", "بي واي دي", "BYD", null),
                ("lada", "لادا", "Lada", null),
                ("other", "أخرى / غير مدرج", "Other", null)
            }),

            ("vehicle_color", "ألوان المركبات", "Vehicle Colors", "ألوان طلاء السيارات", new List<(string, string, string, string?)>
            {
                ("white", "أبيض", "White", "#ffffff"),
                ("black", "أسود", "Black", "#111827"),
                ("silver", "فضي", "Silver", "#9ca3af"),
                ("gray", "رمادي / فيراني", "Gray", "#4b5563"),
                ("red", "أحمر", "Red", "#dc2626"),
                ("blue", "أزرق / كحلي", "Blue", "#2563eb"),
                ("green", "أخضر / زيتي", "Green", "#16a34a"),
                ("beige", "بيج / سكري", "Beige", "#d4b896"),
                ("gold", "ذهبي / شمبانيا", "Gold", "#eab308"),
                ("burgundy", "نبيتي / عنابي", "Burgundy", "#831843"),
                ("brown", "بني", "Brown", "#78350f"),
                ("orange", "برتقالي", "Orange", "#ea580c"),
                ("yellow", "أصفر (تاكسي)", "Yellow", "#facc15"),
                ("other", "لون آخر", "Other", null)
            }),

            ("fuel_type", "نوع الوقود والمحرك", "Fuel Types", "نوع الوقود المستخدم في المحرك", new List<(string, string, string, string?)>
            {
                ("gasoline_92", "بنزين 92", "Gasoline 92", null),
                ("gasoline_95", "بنزين 95", "Gasoline 95", null),
                ("diesel", "سولار / ديزل", "Diesel", null),
                ("cng", "غاز طبيعي (CNG)", "Natural Gas", null),
                ("hybrid", "هايبرد (هجين)", "Hybrid", null),
                ("electric", "كهرباء كاملة (EV)", "Electric", null)
            }),

            ("customer_source", "مصدر العميل", "Customer Acquisition Sources", "كيف تعرف العميل على الورشة أو المركز", new List<(string, string, string, string?)>
            {
                ("walkin", "زيارة مباشرة (عابر سبيل)", "Walk-in", null),
                ("referral", "توصية من عميل آخر", "Customer Referral", null),
                ("facebook", "فيسبوك (إعلان أو صفحة)", "Facebook", null),
                ("whatsapp", "واتساب", "WhatsApp", null),
                ("google_maps", "جوجل ماب (خرائط جوجل)", "Google Maps", null),
                ("outdoor_ad", "يافطة / إعلان خارجي", "Outdoor Sign", null),
                ("fleet_partner", "شراكة أسطول / تعاقد شركات", "Fleet Contract", null),
                ("other", "مصدر آخر", "Other", null)
            }),

            ("customer_tag", "وسوم وتصنيفات العملاء", "Customer Tags", "تصنيفات حرة للعملاء للتمييز والمتابعة", new List<(string, string, string, string?)>
            {
                ("vip", "عميل مميز (VIP)", "VIP Client", "#8b5cf6"),
                ("taxi", "تاكسي / نقل تشاركي", "Taxi / Rideshare", "#eab308"),
                ("fleet", "أسطول شركة", "Company Fleet", "#3b82f6"),
                ("regular", "عميل منتظم دائم", "Regular Client", "#10b981"),
                ("late_payer", "متأخر في السداد", "Late Payer", "#ef4444"),
                ("friend", "معارف وأقارب", "Friends & Family", "#ec4899")
            }),

            ("booking_source", "مصدر حجز الموعد", "Booking Sources", "وسيلة حجز الموعد", new List<(string, string, string, string?)>
            {
                ("phone", "مكالمة هاتفية", "Phone Call", null),
                ("walkin", "حضور شخصي بالورشة", "Walk-in", null),
                ("whatsapp", "رسالة واتساب", "WhatsApp", null),
                ("online", "رابط الحجز الإلكتروني", "Online Booking", null),
                ("other", "أخرى", "Other", null)
            }),

            ("bay_type", "نوع الرافعة / مساحة العمل", "Bay Types", "تصنيف مساحات العمل والرافعات", new List<(string, string, string, string?)>
            {
                ("lift_2post", "رافعة عمودين (2-Post Lift)", "2-Post Lift", null),
                ("lift_4post", "رافعة 4 أعمدة (4-Post Lift)", "4-Post Lift", null),
                ("lift_scissor", "رافعة مقصية (Scissor Lift)", "Scissor Lift", null),
                ("oil_pit", "حفرة تغيير الزيوت", "Oil Pit", null),
                ("wash_bay", "منطقة الغسيل والتنظيف", "Wash Bay", null),
                ("quick_service", "منطقة الصيانة السريعة", "Quick Service Bay", null),
                ("detailing", "منطقة التلميع والبولش (Detailing)", "Detailing Bay", null),
                ("general", "منطقة صيانة عامة", "General Bay", null)
            }),

            ("followup_outcome", "نتائج التواصل والمتابعة", "Follow-up Outcomes", "نتيجة مكالمة أو رسالة تذكير العميل", new List<(string, string, string, string?)>
            {
                ("booked", "تم الحجز وتحديد موعد", "Booked Appointment", "#10b981"),
                ("call_later", "طلب الاتصال لاحقاً", "Call Later", "#f59e0b"),
                ("serviced_elsewhere", "أجرى الصيانة في مكان آخر", "Serviced Elsewhere", "#6b7280"),
                ("not_interested", "غير مهتم بالخدمة حالياً", "Not Interested", "#ef4444"),
                ("sold_car", "قام ببيع السيارة", "Sold Vehicle", "#9ca3af"),
                ("no_answer", "لا يرد / غير متاح", "No Answer", "#6366f1")
            }),

            ("employee_job_title", "المسميات والوظائف المهنية", "Employee Job Titles", "قائمة المسميات والوظائف الفنية والإدارية بالورشة والمركز", new List<(string, string, string, string?)>
            {
                ("mechanic", "فني ميكانيكا", "Mechanic Technician", null),
                ("electrician", "فني كهرباء سيارات", "Auto Electrician", null),
                ("ac_tech", "فني تكييف سيارات", "AC Technician", null),
                ("suspension_tech", "فني عفشة وزوايا", "Suspension & Alignment", null),
                ("body_painter", "سمكري ودهان", "Bodywork & Painter", null),
                ("diagnostic_tech", "فني فحص وتشخيص أعطال (كمبيوتر)", "Diagnostic Technician", null),
                ("oil_lube_tech", "فني تغيير زيوت وسوائل", "Lube Service Tech", null),
                ("service_advisor", "مهندس استقبال وصيانة", "Service Advisor", null),
                ("workshop_foreman", "مشرف فني / مدير ورشة", "Workshop Supervisor", null),
                ("storekeeper", "مسؤول مخزن وقطع غيار", "Storekeeper", null),
                ("cashier", "كاشير / محاسب فرع", "Cashier / Accountant", null),
                ("helper", "مساعد فني / خدمات ونظافة", "Helper / Assistant", null),
                ("other", "مسمى وظيفي آخر", "Other Job Title", null)
            })
        };

        foreach (var (code, nameAr, nameEn, desc, vals) in defaultData)
        {
            var existingType = await context.LookupTypes
                .Include(t => t.Values)
                .FirstOrDefaultAsync(t => t.Code == code && !t.IsDeleted);

            if (existingType == null)
            {
                existingType = new LookupType
                {
                    BranchId = effectiveBranchId,
                    Code = code,
                    Name = nameAr,
                    NameAr = nameAr,
                    NameEn = nameEn,
                    Description = desc,
                    IsSystem = true,
                    InsertDate = DateTime.UtcNow
                };
                await context.LookupTypes.AddAsync(existingType);
                await context.SaveChangesAsync();
            }

            int sortOrder = 1;
            foreach (var (valKey, labelAr, labelEn, color) in vals)
            {
                var existingVal = existingType.Values.FirstOrDefault(v => v.Value == valKey && !v.IsDeleted);
                if (existingVal == null)
                {
                    var newVal = new LookupValue
                    {
                        BranchId = effectiveBranchId,
                        LookupTypeId = existingType.Id,
                        Value = valKey,
                        LabelAr = labelAr,
                        LabelEn = labelEn,
                        SortOrder = sortOrder++,
                        IsActive = true,
                        IsDefault = (valKey == "walkin" || valKey == "gasoline_92" || valKey == "lift_2post"),
                        ColorCode = color,
                        InsertDate = DateTime.UtcNow
                    };
                    await context.LookupValues.AddAsync(newVal);
                }
            }
        }

        await context.SaveChangesAsync();
    }
}
