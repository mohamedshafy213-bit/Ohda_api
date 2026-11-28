using ClosedXML.Excel;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Service_API.Helpers;
using System.Text.Json;

namespace Service_API.Controllers;

[Authorize(Roles = "SuperAdmin,Admin,Manager,Storekeeper,HR,Receptionist")]
[ApiController]
[Route("api/[controller]")]
public class UniversalImportController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly IRepositoryWrapper _repositoryWrapper;

    public UniversalImportController(RepositoryContext context, IRepositoryWrapper repositoryWrapper)
    {
        _context = context;
        _repositoryWrapper = repositoryWrapper;
    }

    private int GetBranchId()
    {
        if (_context.CurrentBranchId.HasValue && _context.CurrentBranchId.Value > 0)
            return _context.CurrentBranchId.Value;
        var branchClaim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value ?? User.FindFirst("branchId")?.Value;
        if (int.TryParse(branchClaim, out var bId) && bId > 0)
            return bId;
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        return 1;
    }

    private static string NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var norm = ArabicNormalizer.Normalize(raw).Replace(" ", "").Replace("-", "");
        if (norm.StartsWith("+20")) norm = "0" + norm.Substring(3);
        else if (norm.StartsWith("0020")) norm = "0" + norm.Substring(4);
        else if (norm.StartsWith("20") && norm.Length == 12) norm = "0" + norm.Substring(2);
        return norm;
    }

    private static string CleanCell(IXLCell cell)
    {
        var txt = cell.GetFormattedString()?.Trim() ?? string.Empty;
        return txt;
    }

    private static string GetField(IReadOnlyDictionary<string, string> data, params string[] aliases)
    {
        if (data == null || data.Count == 0) return string.Empty;

        foreach (var alias in aliases)
        {
            if (data.TryGetValue(alias, out var val) && !string.IsNullOrWhiteSpace(val))
                return val.Trim();

            // Try normalized matching against keys (handles Arabic, asterisk *, spaces, and underscores)
            var normAlias = ArabicNormalizer.Normalize(alias).Replace(" ", "").Replace("_", "").Replace("*", "").ToLowerInvariant();
            var matchKey = data.Keys.FirstOrDefault(k =>
            {
                var normK = ArabicNormalizer.Normalize(k).Replace(" ", "").Replace("_", "").Replace("*", "").ToLowerInvariant();
                return normK == normAlias || normK.Contains(normAlias) || normAlias.Contains(normK);
            });

            if (matchKey != null && data.TryGetValue(matchKey, out var matchVal) && !string.IsNullOrWhiteSpace(matchVal))
                return matchVal.Trim();
        }
        return string.Empty;
    }

    [HttpGet("template/{entityType}")]
    public IActionResult DownloadTemplate([FromRoute] string entityType)
    {
        using var wb = new XLWorkbook();
        wb.RightToLeft = true;

        var type = entityType.ToLowerInvariant();
        if (type == "categories")
        {
            BuildSheet(wb, "التصنيفات",
                new[] { "اسم التصنيف *", "التصنيف الأب (اختياري)", "الوصف" },
                new[] { "Name", "Parent", "Description" },
                new[] { "زيوت ومواد تشحيم", "", "زيوت المحركات والفتيس" });
        }
        else if (type == "services")
        {
            BuildSheet(wb, "الخدمات",
                new[] { "اسم الخدمة *", "التصنيف", "السعر (ج.م) *", "المدة بالدقائق", "تتكرر كل (شهور)", "تتكرر كل (كم)", "كود القطعة المرتبطة", "كمية القطعة" },
                new[] { "Name", "Category", "Price", "DurationMinutes", "RepeatMonths", "RepeatKm", "LinkedProductCode", "LinkedQty" },
                new[] { "تغيير زيت وفلتر", "صيانة دورية", "200", "30", "6", "10000", "P-000001", "4" });
        }
        else if (type == "clients")
        {
            BuildSheet(wb, "العملاء السابقين والمركبات",
                new[] { "اسم العميل *", "رقم الهاتف *", "رقم اللوحة", "ماركة السيارة", "الموديل والطراز", "سنة الصنع", "الرصيد السابق (مديونية سابقة)", "هاتف إضافي", "النوع (أفراد/شركات)", "العنوان", "ملاحظات" },
                new[] { "Name", "Phone", "Plate", "Brand", "Model", "Year", "InitialBalance", "SecondPhone", "Type", "Address", "Notes" },
                new[] { "أحمد محمود علي", "01012345678", "ص ق ر 1234", "تويوتا", "كورولا 2021", "2021", "1500", "01198765432", "أفراد", "مدينة نصر، القاهرة", "عميل قديم - مديونية سابقة" },
                new[] { "شركة النيل للتجارة", "01234567890", "أ ب ج 5555", "هيونداي", "إلنترا HD", "2019", "0", "0225678901", "شركات", "التجمع الخامس", "أسطول سيارات تجاري" },
                new[] { "محمد طارق حسن", "01555555555", "د هـ و 789", "كيا", "سبورتاج SUV", "2023", "2400", "", "أفراد", "المعادي", "حساب سابق من الورشة" });

            BuildSheet(wb, "السيارات الإضافية",
                new[] { "هاتف العميل *", "رقم اللوحة *", "الماركة", "الموديل", "السنة", "اللون", "نوع الوقود" },
                new[] { "ClientPhone", "Plate", "Brand", "Model", "Year", "Color", "FuelType" },
                new[] { "01012345678", "س ص ع 9876", "نيسان", "صني", "2020", "أبيض", "بنزين" });
        }
        else if (type == "suppliers")
        {
            BuildSheet(wb, "الموردين",
                new[] { "اسم المورد / الشركة *", "الشخص المسؤول", "الهاتف *", "الرقم الضريبي", "العنوان" },
                new[] { "Name", "ContactPerson", "Phone", "TaxNumber", "Address" },
                new[] { "شركة النيل لقطع الغيار", "أ. محمد حسن", "01099887766", "123-456-789", "الحرفيين، القاهرة" });
        }
        else if (type == "employees")
        {
            BuildSheet(wb, "الموظفين",
                new[] { "اسم الموظف *", "المسمى الوظيفي", "الهاتف", "تاريخ التعيين", "الراتب الأساسي", "نسبة العمولة %" },
                new[] { "Name", "JobTitle", "Phone", "HireDate", "BaseSalary", "CommissionRate" },
                new[] { "مصطفى إبراهيم", "فني ميكانيكا", "01122334455", "2026-01-01", "6000", "10" });
        }
        else if (type == "lookups")
        {
            BuildSheet(wb, "القوائم الأساسية",
                new[] { "كود القائمة (Brand/Color/Fuel/Shelf)", "الاسم بالعربي *", "الاسم بالإنجليزي", "الكود" },
                new[] { "TypeCode", "NameAr", "NameEn", "Code" },
                new[] { "Shelf", "رف B-04", "Shelf B-04", "B04" });
        }
        else if (type == "products")
        {
            BuildSheet(wb, "الأصناف وقائمة الأسعار",
                new[] { "اسم الصنف *", "كود الصنف (اختياري)", "الباركود", "التصنيف *", "الوحدة الأساسية", "الكمية (الرصيد)", "سعر التكلفة", "سعر البيع", "حد الطلب", "موقع الرف", "اسم العبوة", "عدد بالعبوة", "يحتاج سيريال (نعم/لا)", "له صلاحية (نعم/لا)" },
                new[] { "Name", "Code", "Barcode", "Category", "BaseUnit", "Quantity", "CostPrice", "SellingPrice", "MinStock", "Shelf", "PackageName", "PackageQty", "NeedsSerials", "HasExpiry" },
                new[] { "زيت توتال 10W-40", "", "6221001234567", "زيوت ومواد تشحيم", "زجاجة", "10", "140", "180", "5", "الرف الرئيسي", "كرتونة", "24", "لا", "نعم" });
        }
        else if (type == "opening_purchases")
        {
            BuildSheet(wb, "أرصدة أول المدة (مسودة شراء)",
                new[] { "اسم أو كود الصنف *", "الكمية *", "وحدة الشراء", "تكلفة الوحدة *", "سعر البيع", "موقع الرف", "تاريخ الصلاحية (YYYY-MM-DD)", "السيريالات (مفصولة بفاصلة)" },
                new[] { "ProductCodeOrName", "Quantity", "Unit", "UnitCost", "SellingPrice", "Shelf", "ExpiryDate", "Serials" },
                new[] { "زيت توتال 10W-40", "10", "زجاجة", "140", "180", "الرف الرئيسي", "2027-12-31", "" });
        }
        else
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "نوع القالب غير معروف." });
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{entityType}_template.xlsx");
    }

    private static void BuildSheet(XLWorkbook wb, string title, string[] arHeaders, string[] enKeys, params string[][] examples)
    {
        // Excel worksheet name MUST NOT exceed 31 characters
        string safeTitle = string.IsNullOrWhiteSpace(title) 
            ? "Sheet1" 
            : (title.Length > 31 ? title.Substring(0, 31).Trim() : title.Trim());
        var ws = wb.Worksheets.Add(safeTitle);
        ws.RightToLeft = true;
        for (int i = 0; i < arHeaders.Length; i++)
        {
            var c1 = ws.Cell(1, i + 1);
            c1.Value = arHeaders[i];
            c1.Style.Font.Bold = true;
            c1.Style.Fill.BackgroundColor = XLColor.FromHtml("#7C3AED");
            c1.Style.Font.FontColor = XLColor.White;

            ws.Cell(2, i + 1).Value = enKeys[i];
        }
        ws.Row(2).Hide();

        int rowIdx = 3;
        foreach (var ex in examples)
        {
            for (int i = 0; i < arHeaders.Length; i++)
            {
                ws.Cell(rowIdx, i + 1).Value = i < ex.Length ? ex[i] : "";
            }
            rowIdx++;
        }
        ws.Columns().AdjustToContents();
    }

    public class ImportRowPreview
    {
        public int RowNumber { get; set; }
        public string SheetName { get; set; } = "";
        public string Status { get; set; } = "valid"; // valid | warning | error
        public bool IsDuplicate { get; set; }
        public string Message { get; set; } = "صالح للاستيراد";
        public Dictionary<string, string> Data { get; set; } = new();
    }

    public class CommitImportRequest
    {
        public string DuplicateStrategy { get; set; } = "skip"; // skip | update | stop
        public string ImportMode { get; set; } = "valid_only"; // valid_only | all_or_nothing
        public bool CreateMissingCategories { get; set; } = true;
        public int? SupplierId { get; set; }
        public List<ImportRowPreview> Rows { get; set; } = new();
    }

    [HttpPost("preview/{entityType}")]
    public async Task<IActionResult> Preview([FromRoute] string entityType, IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "يرجى اختيار ملف إكسل." });

        if (file.Length > 10 * 1024 * 1024)
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "حجم الملف يتجاوز الحد المسموح (10 MB)." });

        var branchId = GetBranchId();
        using var stream = file.OpenReadStream();
        using var wb = new XLWorkbook(stream);
        var previews = await ParseAndValidateWorkbookAsync(wb, entityType.ToLowerInvariant(), branchId);

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            SingleObject = new
            {
                TotalRows = previews.Count,
                ValidCount = previews.Count(r => r.Status == "valid"),
                WarningCount = previews.Count(r => r.Status == "warning"),
                ErrorCount = previews.Count(r => r.Status == "error"),
                DuplicateCount = previews.Count(r => r.IsDuplicate),
                Rows = previews
            }
        });
    }

    [HttpPost("commit/{entityType}")]
    public async Task<IActionResult> Commit([FromRoute] string entityType, [FromBody] CommitImportRequest req)
    {
        var branchId = GetBranchId();
        var userName = User.Identity?.Name ?? "ImportUser";
        var type = entityType.ToLowerInvariant();

        if (req.ImportMode == "all_or_nothing" && req.Rows.Any(r => r.Status == "error"))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تم اختيار وضع (الكل أو لا شيء) وتوجد صفوف بها أخطاء." });

        if (req.DuplicateStrategy == "stop" && req.Rows.Any(r => r.IsDuplicate))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "تم إيقاف الاستيراد بسبب وجود بيانات مكررة." });

        int imported = 0, updated = 0, skipped = 0;
        var failedRows = new List<object>();

        await using var tx = await _context.Database.BeginTransactionAsync();
        try
        {
            if (type == "categories")
            {
                var existingCats = await _context.Categories.Where(c => c.BranchId == branchId && !c.IsDeleted).ToListAsync();
                foreach (var r in req.Rows.Where(x => x.Status != "error"))
                {
                    string name = r.Data.GetValueOrDefault("Name", "").Trim();
                    string desc = r.Data.GetValueOrDefault("Description", "").Trim();
                    var match = existingCats.FirstOrDefault(c => ArabicNormalizer.Normalize(c.Name) == ArabicNormalizer.Normalize(name));
                    if (match != null)
                    {
                        if (req.DuplicateStrategy == "update") { match.Description = desc; updated++; }
                        else { skipped++; }
                    }
                    else
                    {
                        var cat = new Category { BranchId = branchId, Name = name, Description = desc, InsertDate = DateTime.UtcNow };
                        await _context.Categories.AddAsync(cat);
                        existingCats.Add(cat);
                        imported++;
                    }
                }
            }
            else if (type == "suppliers")
            {
                var existing = await _context.Suppliers.Where(s => s.BranchId == branchId && !s.IsDeleted).ToListAsync();
                foreach (var r in req.Rows.Where(x => x.Status != "error"))
                {
                    string name = r.Data.GetValueOrDefault("Name", "").Trim();
                    string phone = NormalizePhone(r.Data.GetValueOrDefault("Phone", ""));
                    var match = existing.FirstOrDefault(s => ArabicNormalizer.Normalize(s.CompanyName) == ArabicNormalizer.Normalize(name) || (!string.IsNullOrEmpty(phone) && s.Phone == phone));
                    if (match != null)
                    {
                        if (req.DuplicateStrategy == "update")
                        {
                            match.ContactName = r.Data.GetValueOrDefault("ContactPerson", match.ContactName);
                            match.Address = r.Data.GetValueOrDefault("Address", match.Address);
                            updated++;
                        }
                        else skipped++;
                    }
                    else
                    {
                        var s = new Supplier
                        {
                            BranchId = branchId,
                            CompanyName = name,
                            ContactName = r.Data.GetValueOrDefault("ContactPerson", ""),
                            Phone = phone,
                            TaxNumber = r.Data.GetValueOrDefault("TaxNumber", ""),
                            Address = r.Data.GetValueOrDefault("Address", ""),
                            InsertDate = DateTime.UtcNow
                        };
                        await _context.Suppliers.AddAsync(s);
                        existing.Add(s);
                        imported++;
                    }
                }
            }
            else if (type == "clients")
            {
                var existingClients = await _context.Clients.Where(c => c.BranchId == branchId && !c.IsDeleted).ToListAsync();
                var existingVehicles = await _context.Vehicles.Where(v => v.BranchId == branchId && !v.IsDeleted).ToListAsync();

                // 1. Process client rows (all sheets except secondary cars sheet)
                foreach (var r in req.Rows.Where(x => x.Status != "error" && !x.SheetName.Contains("الإضافية") && x.SheetName != "السيارات" && !x.SheetName.Contains("سيارات إضافية")))
                {
                    string name = GetField(r.Data, "Name", "Client", "ClientName", "اسم العميل", "الاسم", "اسم", "العميل").Trim();
                    string phone = NormalizePhone(GetField(r.Data, "Phone", "Mobile", "Tel", "رقم الهاتف", "الهاتف", "الموبايل", "موبايل", "الجوال"));
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(phone))
                        continue;

                    string secondPhone = NormalizePhone(GetField(r.Data, "SecondPhone", "AltPhone", "هاتف إضافي", "هاتف بديل", "واتساب", "موبايل ثان"));
                    string address = GetField(r.Data, "Address", "العنوان", "عنوان العميل", "المنطقة");
                    string notes = GetField(r.Data, "Notes", "ملاحظات", "ملاحظات العميل");
                    string typeStr = GetField(r.Data, "Type", "النوع", "نوع العميل");
                    var clientType = typeStr.Contains("شرك") ? ClientType.Company : ClientType.Individual;

                    decimal.TryParse(ArabicNormalizer.Normalize(GetField(r.Data, "InitialBalance", "Balance", "CurrentBalance", "الرصيد السابق", "الرصيد الافتتاحي", "الرصيد", "المديونية", "مديونية سابقة", "رصيد أول المدة")), out decimal openingBal);

                    string plate = GetField(r.Data, "Plate", "PlateNumber", "رقم اللوحة", "اللوحة", "لوحة السيارة", "نمرة").Trim();
                    string brand = GetField(r.Data, "Brand", "الماركة", "ماركة السيارة", "نوع السيارة").Trim();
                    string model = GetField(r.Data, "Model", "الموديل", "الموديل والطراز", "الطراز", "طراز السيارة", "موديل السيارة").Trim();
                    int.TryParse(ArabicNormalizer.Normalize(GetField(r.Data, "Year", "السنة", "سنة الصنع", "سنة الموديل")), out int carYear);
                    string color = GetField(r.Data, "Color", "اللون", "لون السيارة");

                    var match = existingClients.FirstOrDefault(c => c.Phone == phone);
                    Client activeCli;
                    if (match != null)
                    {
                        activeCli = match;
                        if (req.DuplicateStrategy == "update")
                        {
                            match.Name = name;
                            if (!string.IsNullOrWhiteSpace(address)) match.Address = address;
                            if (!string.IsNullOrWhiteSpace(notes)) match.Notes = notes;
                            if (!string.IsNullOrWhiteSpace(secondPhone)) match.SecondPhone = secondPhone;
                            if (openingBal != 0 && match.CurrentBalance == 0)
                            {
                                match.OpeningBalance = openingBal;
                                match.CurrentBalance = openingBal;
                            }
                            updated++;
                        }
                        else
                        {
                            skipped++;
                            continue;
                        }
                    }
                    else
                    {
                        activeCli = new Client
                        {
                            BranchId = branchId,
                            Name = name,
                            Phone = phone,
                            SecondPhone = string.IsNullOrWhiteSpace(secondPhone) ? null : secondPhone,
                            Address = address,
                            Notes = notes,
                            Type = clientType,
                            OpeningBalance = openingBal,
                            CurrentBalance = openingBal,
                            InsertDate = DateTime.UtcNow
                        };
                        await _context.Clients.AddAsync(activeCli);
                        await _context.SaveChangesAsync();
                        existingClients.Add(activeCli);
                        imported++;
                    }

                    // Link vehicle if plate is provided on the row
                    if (!string.IsNullOrWhiteSpace(plate))
                    {
                        var normPlate = ArabicNormalizer.Normalize(plate);
                        var existingV = existingVehicles.FirstOrDefault(v => ArabicNormalizer.Normalize(v.PlateNumber) == normPlate);
                        if (existingV == null)
                        {
                            var v = new Vehicle
                            {
                                BranchId = branchId,
                                ClientId = activeCli.Id,
                                PlateNumber = plate,
                                Brand = string.IsNullOrWhiteSpace(brand) ? "غير محدد" : brand,
                                Model = string.IsNullOrWhiteSpace(model) ? "غير محدد" : model,
                                Year = carYear > 1950 && carYear < 2050 ? carYear : null,
                                Color = color,
                                FuelType = "بنزين",
                                InsertDate = DateTime.UtcNow
                            };
                            await _context.Vehicles.AddAsync(v);
                            existingVehicles.Add(v);

                            activeCli.CarPlate = plate;
                            activeCli.CarModel = $"{brand} {model}".Trim();
                            await _context.SaveChangesAsync();
                        }
                        else if (existingV.ClientId == null || existingV.ClientId == 0)
                        {
                            existingV.ClientId = activeCli.Id;
                            activeCli.CarPlate = plate;
                            activeCli.CarModel = $"{existingV.Brand} {existingV.Model}".Trim();
                            await _context.SaveChangesAsync();
                        }
                    }
                }

                // 2. Process secondary vehicles sheet if provided
                foreach (var r in req.Rows.Where(x => x.Status != "error" && (x.SheetName == "السيارات" || x.SheetName.Contains("الإضافية") || x.SheetName.Contains("سيارات إضافية"))))
                {
                    string phone = NormalizePhone(GetField(r.Data, "ClientPhone", "Phone", "هاتف العميل", "رقم الهاتف", "الهاتف"));
                    string plate = GetField(r.Data, "Plate", "PlateNumber", "رقم اللوحة", "اللوحة", "لوحة السيارة").Trim();
                    var owner = existingClients.FirstOrDefault(c => c.Phone == phone);
                    if (owner == null || string.IsNullOrWhiteSpace(plate)) { skipped++; continue; }

                    var normPlate = ArabicNormalizer.Normalize(plate);
                    if (existingVehicles.Any(v => ArabicNormalizer.Normalize(v.PlateNumber) == normPlate)) { skipped++; continue; }

                    string brand = GetField(r.Data, "Brand", "الماركة", "ماركة السيارة");
                    string model = GetField(r.Data, "Model", "الموديل", "الموديل والطراز");
                    int.TryParse(ArabicNormalizer.Normalize(GetField(r.Data, "Year", "السنة", "سنة الصنع")), out int yr);
                    string color = GetField(r.Data, "Color", "اللون");
                    string fuel = GetField(r.Data, "FuelType", "نوع الوقود", "الوقود");

                    var v = new Vehicle
                    {
                        BranchId = branchId,
                        ClientId = owner.Id,
                        PlateNumber = plate,
                        Brand = string.IsNullOrWhiteSpace(brand) ? "غير محدد" : brand,
                        Model = string.IsNullOrWhiteSpace(model) ? "غير محدد" : model,
                        Year = yr > 1950 && yr < 2050 ? yr : null,
                        Color = color,
                        FuelType = string.IsNullOrWhiteSpace(fuel) ? "بنزين" : fuel,
                        InsertDate = DateTime.UtcNow
                    };
                    await _context.Vehicles.AddAsync(v);
                    existingVehicles.Add(v);
                    imported++;
                }

                await _context.SaveChangesAsync();
            }
            else if (type == "services")
            {
                var existingSvcs = await _context.WorkshopServices.Where(s => s.BranchId == branchId && !s.IsDeleted).ToListAsync();
                foreach (var r in req.Rows.Where(x => x.Status != "error"))
                {
                    string name = r.Data.GetValueOrDefault("Name", "").Trim();
                    decimal.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("Price", "0")), out decimal price);
                    int.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("DurationMinutes", "30")), out int dur);
                    var match = existingSvcs.FirstOrDefault(s => ArabicNormalizer.Normalize(s.Name) == ArabicNormalizer.Normalize(name));
                    if (match != null)
                    {
                        if (req.DuplicateStrategy == "update") { match.Price = price; updated++; }
                        else skipped++;
                    }
                    else
                    {
                        await _context.WorkshopServices.AddAsync(new WorkshopService
                        {
                            BranchId = branchId,
                            Name = name,
                            Category = r.Data.GetValueOrDefault("Category", "صيانة عامة"),
                            Price = price,
                            EstimatedDurationMinutes = dur > 0 ? dur : 30,
                            InsertDate = DateTime.UtcNow
                        });
                        imported++;
                    }
                }
            }
            else if (type == "employees")
            {
                var existingEmps = await _context.Employees.Where(e => e.BranchId == branchId && !e.IsDeleted).ToListAsync();
                foreach (var r in req.Rows.Where(x => x.Status != "error"))
                {
                    string name = r.Data.GetValueOrDefault("Name", "").Trim();
                    decimal.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("BaseSalary", "0")), out decimal sal);
                    decimal.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("CommissionRate", "0")), out decimal comm);
                    var match = existingEmps.FirstOrDefault(e => ArabicNormalizer.Normalize(e.Name) == ArabicNormalizer.Normalize(name));
                    if (match != null)
                    {
                        if (req.DuplicateStrategy == "update") { match.BaseSalary = sal; match.CommissionRate = comm; updated++; }
                        else skipped++;
                    }
                    else
                    {
                        await _context.Employees.AddAsync(new Employee
                        {
                            BranchId = branchId,
                            Name = name,
                            JobTitle = r.Data.GetValueOrDefault("JobTitle", "فني صيانة"),
                            Phone = NormalizePhone(r.Data.GetValueOrDefault("Phone", "")),
                            BaseSalary = sal,
                            CommissionRate = comm,
                            InsertDate = DateTime.UtcNow
                        });
                        imported++;
                    }
                }
            }
            else if (type == "lookups")
            {
                var lookupTypes = await _context.LookupTypes.Where(t => t.BranchId == branchId && !t.IsDeleted).ToListAsync();
                var lookupVals = await _context.LookupValues.Where(v => v.BranchId == branchId && !v.IsDeleted).ToListAsync();
                foreach (var r in req.Rows.Where(x => x.Status != "error"))
                {
                    string typeCode = r.Data.GetValueOrDefault("TypeCode", "").Trim();
                    string labelAr = r.Data.GetValueOrDefault("NameAr", "").Trim();
                    string labelEn = r.Data.GetValueOrDefault("NameEn", "").Trim();
                    string code = r.Data.GetValueOrDefault("Code", "").Trim();
                    var lt = lookupTypes.FirstOrDefault(t => t.Code.Equals(typeCode, StringComparison.OrdinalIgnoreCase) || ArabicNormalizer.Normalize(t.NameAr) == ArabicNormalizer.Normalize(typeCode));
                    if (lt == null)
                    {
                        failedRows.Add(new { r.RowNumber, SheetName = r.SheetName, Data = r.Data, Reason = $"نوع القائمة '{typeCode}' غير موجود" });
                        continue;
                    }
                    var match = lookupVals.FirstOrDefault(v => v.LookupTypeId == lt.Id && ArabicNormalizer.Normalize(v.LabelAr) == ArabicNormalizer.Normalize(labelAr));
                    if (match != null)
                    {
                        if (req.DuplicateStrategy == "update")
                        {
                            match.LabelEn = string.IsNullOrWhiteSpace(labelEn) ? match.LabelEn : labelEn;
                            if (!string.IsNullOrWhiteSpace(code)) match.Value = code;
                            updated++;
                        }
                        else skipped++;
                    }
                    else
                    {
                        var val = new LookupValue
                        {
                            BranchId = branchId,
                            LookupTypeId = lt.Id,
                            LabelAr = labelAr,
                            LabelEn = labelEn,
                            Value = !string.IsNullOrWhiteSpace(code) ? code : labelAr,
                            IsActive = true,
                            InsertDate = DateTime.UtcNow
                        };
                        await _context.LookupValues.AddAsync(val);
                        lookupVals.Add(val);
                        imported++;
                    }
                }
            }
            else if (type == "products")
            {
                // DEFINITIONS ONLY: NEVER imports stock quantity!
                var cats = await _context.Categories.Where(c => c.BranchId == branchId && !c.IsDeleted).ToListAsync();
                var prods = await _context.Products.Where(p => p.BranchId == branchId && !p.IsDeleted).ToListAsync();
                int seqBase = await _context.Products.IgnoreQueryFilters().CountAsync(p => p.BranchId == branchId);

                foreach (var r in req.Rows.Where(x => x.Status != "error"))
                {
                    string name = r.Data.GetValueOrDefault("Name", "").Trim();
                    string code = r.Data.GetValueOrDefault("Code", "").Trim();
                    string barcode = r.Data.GetValueOrDefault("Barcode", "").Trim();
                    string catName = r.Data.GetValueOrDefault("Category", "عام").Trim();

                    var cat = cats.FirstOrDefault(c => ArabicNormalizer.Normalize(c.Name) == ArabicNormalizer.Normalize(catName));
                    if (cat == null)
                    {
                        if (!req.CreateMissingCategories) { failedRows.Add(new { r.RowNumber, Reason = $"التصنيف '{catName}' غير موجود" }); continue; }
                        cat = new Category { BranchId = branchId, Name = catName, InsertDate = DateTime.UtcNow };
                        await _context.Categories.AddAsync(cat);
                        await _context.SaveChangesAsync();
                        cats.Add(cat);
                    }

                    var match = prods.FirstOrDefault(p =>
                        (!string.IsNullOrEmpty(code) && p.SKU.Equals(code, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(barcode) && p.Barcode.Equals(barcode, StringComparison.OrdinalIgnoreCase)) ||
                        ArabicNormalizer.Normalize(p.Name) == ArabicNormalizer.Normalize(name));

                    decimal.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("SellingPrice", "0")), out decimal price);
                    decimal.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("MinStock", "5")), out decimal minQty);
                    decimal.TryParse(ArabicNormalizer.Normalize(GetField(r.Data, "Quantity", "الكمية", "العدد", "رصيد أول المدة", "الرصيد", "InitialQuantity")), out decimal initialQty);
                    decimal.TryParse(ArabicNormalizer.Normalize(GetField(r.Data, "CostPrice", "سعر التكلفة", "التكلفة", "سعر الشراء")), out decimal costPrice);
                    string shelf = GetField(r.Data, "Shelf", "موقع الرف", "الرف")?.Trim();
                    if (string.IsNullOrWhiteSpace(shelf)) shelf = "الرف الرئيسي";

                    bool needsSerial = r.Data.GetValueOrDefault("NeedsSerials", "").Trim() is "نعم" or "true" or "1";
                    bool hasExpiry = r.Data.GetValueOrDefault("HasExpiry", "").Trim() is "نعم" or "true" or "1";

                    if (match != null)
                    {
                        if (req.DuplicateStrategy == "update" || (initialQty > 0 && match.CurrentQuantity == 0))
                        {
                            match.Name = name;
                            match.CategoryId = cat.Id;
                            if (price > 0) match.UnitPrice = price;
                            if (costPrice > 0) match.PurchasePrice = costPrice;
                            match.MinQuantity = minQty > 0 ? minQty : 5;
                            if (!string.IsNullOrWhiteSpace(shelf)) match.DefaultShelfLocation = shelf;
                            match.TrackSerialNumbers = needsSerial;
                            match.HasExpiryDate = hasExpiry;

                            if (initialQty > 0 && (match.CurrentQuantity == 0 || req.DuplicateStrategy == "update"))
                            {
                                decimal qtyDelta = initialQty - match.CurrentQuantity;
                                match.CurrentQuantity = initialQty;

                                var inv = await _context.Inventories.FirstOrDefaultAsync(i => i.ProductId == match.Id && i.BranchId == branchId);
                                if (inv != null) inv.Quantity = (int)initialQty;
                                else await _context.Inventories.AddAsync(new Inventory { BranchId = branchId, ProductId = match.Id, Quantity = (int)initialQty, MinStock = (int)match.MinQuantity, MaxStock = 500 });

                                var existingBatch = await _context.ProductBatches.FirstOrDefaultAsync(b => b.ProductId == match.Id && b.BranchId == branchId && !b.IsDeleted);
                                if (existingBatch != null)
                                {
                                    existingBatch.QuantityRemaining = initialQty;
                                    existingBatch.QuantityReceived = initialQty;
                                    if (costPrice > 0) existingBatch.CostPerBaseUnit = costPrice;
                                    if (!string.IsNullOrWhiteSpace(shelf)) existingBatch.ShelfLocation = shelf;
                                }
                                else
                                {
                                    var batch = new ProductBatch
                                    {
                                        BranchId = branchId,
                                        ProductId = match.Id,
                                        BatchCode = $"BATCH-INIT-{match.SKU}",
                                        ReceivedDate = DateTime.UtcNow,
                                        CostPerBaseUnit = costPrice > 0 ? costPrice : (match.PurchasePrice ?? 0),
                                        QuantityReceived = initialQty,
                                        QuantityRemaining = initialQty,
                                        ShelfLocation = shelf,
                                        Notes = "رصيد افتتاحي مستورد من Excel"
                                    };
                                    await _context.ProductBatches.AddAsync(batch);
                                    await _context.SaveChangesAsync();

                                    await _context.StockMovements.AddAsync(new StockMovement
                                    {
                                        BranchId = branchId,
                                        ProductId = match.Id,
                                        BatchId = batch.Id,
                                        MovementType = StockMovementType.PurchaseIn,
                                        Quantity = initialQty,
                                        QuantityBefore = 0,
                                        QuantityAfter = initialQty,
                                        CostPrice = costPrice > 0 ? costPrice : (match.PurchasePrice ?? 0),
                                        UnitPrice = price > 0 ? price : (match.UnitPrice ?? 0),
                                        Reference = "رصيد افتتاحي - استيراد Excel",
                                        Notes = "تم قيد رصيد أول المدة عند استيراد الصنف من ملف Excel",
                                        MovementDate = DateTime.UtcNow,
                                        UserName = userName
                                    });
                                }
                            }
                            updated++;
                        }
                        else skipped++;
                    }
                    else
                    {
                        seqBase++;
                        string sku = !string.IsNullOrWhiteSpace(code) ? code : $"P-{seqBase:D6}";
                        var newProd = new Product
                        {
                            BranchId = branchId,
                            Name = name,
                            SKU = sku,
                            Barcode = !string.IsNullOrWhiteSpace(barcode) ? barcode : sku,
                            CategoryId = cat.Id,
                            Unit = string.IsNullOrWhiteSpace(r.Data.GetValueOrDefault("BaseUnit")) ? "قطعة" : r.Data["BaseUnit"].Trim(),
                            UnitPrice = price > 0 ? price : null,
                            PurchasePrice = costPrice > 0 ? costPrice : null,
                            CurrentQuantity = initialQty > 0 ? initialQty : 0,
                            MinQuantity = minQty > 0 ? minQty : 5,
                            DefaultShelfLocation = shelf,
                            TrackSerialNumbers = needsSerial,
                            HasExpiryDate = hasExpiry,
                            InsertDate = DateTime.UtcNow
                        };
                        await _context.Products.AddAsync(newProd);
                        await _context.SaveChangesAsync();
                        await _context.Inventories.AddAsync(new Inventory { BranchId = branchId, ProductId = newProd.Id, Quantity = (int)newProd.CurrentQuantity, MinStock = (int)newProd.MinQuantity, MaxStock = 500 });

                        if (initialQty > 0)
                        {
                            var batch = new ProductBatch
                            {
                                BranchId = branchId,
                                ProductId = newProd.Id,
                                BatchCode = $"BATCH-INIT-{newProd.SKU}",
                                ReceivedDate = DateTime.UtcNow,
                                CostPerBaseUnit = costPrice > 0 ? costPrice : 0,
                                QuantityReceived = initialQty,
                                QuantityRemaining = initialQty,
                                ShelfLocation = shelf,
                                Notes = "رصيد افتتاحي مستورد من Excel"
                            };
                            await _context.ProductBatches.AddAsync(batch);
                            await _context.SaveChangesAsync();

                            await _context.StockMovements.AddAsync(new StockMovement
                            {
                                BranchId = branchId,
                                ProductId = newProd.Id,
                                BatchId = batch.Id,
                                MovementType = StockMovementType.PurchaseIn,
                                Quantity = initialQty,
                                QuantityBefore = 0,
                                QuantityAfter = initialQty,
                                CostPrice = costPrice > 0 ? costPrice : 0,
                                UnitPrice = price > 0 ? price : 0,
                                Reference = "رصيد افتتاحي - استيراد Excel",
                                Notes = "تم قيد رصيد أول المدة عند استيراد الصنف من ملف Excel",
                                MovementDate = DateTime.UtcNow,
                                UserName = userName
                            });
                        }

                        prods.Add(newProd);
                        imported++;
                    }
                }
            }
            else if (type == "opening_purchases")
            {
                // Imports STRICTLY into a DRAFT Purchase (IsDraft = true)
                var prods = await _context.Products.Where(p => p.BranchId == branchId && !p.IsDeleted).ToListAsync();
                int supplierId = req.SupplierId ?? (await _context.Suppliers.Where(s => s.BranchId == branchId && !s.IsDeleted).Select(s => s.Id).FirstOrDefaultAsync());
                if (supplierId <= 0)
                    throw new Exception("يرجى تعريف مورد واحد على الأقل قبل استيراد رصيد أول المدة.");

                var draftItems = new List<Contracts.DTOs.Purchase.PurchaseItemCreateDto>();
                foreach (var r in req.Rows.Where(x => x.Status != "error"))
                {
                    string key = r.Data.GetValueOrDefault("ProductCodeOrName", "").Trim();
                    var p = prods.FirstOrDefault(x => x.SKU.Equals(key, StringComparison.OrdinalIgnoreCase) || ArabicNormalizer.Normalize(x.Name) == ArabicNormalizer.Normalize(key));
                    if (p == null) { failedRows.Add(new { r.RowNumber, Reason = $"الصنف '{key}' غير موجود بالدليل" }); continue; }

                    decimal.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("Quantity", "0")), out decimal qty);
                    decimal.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("UnitCost", "0")), out decimal cost);
                    decimal.TryParse(ArabicNormalizer.Normalize(r.Data.GetValueOrDefault("SellingPrice", "0")), out decimal sell);
                    DateTime.TryParse(r.Data.GetValueOrDefault("ExpiryDate", ""), out DateTime exp);

                    draftItems.Add(new Contracts.DTOs.Purchase.PurchaseItemCreateDto
                    {
                        ProductId = p.Id,
                        Quantity = qty > 0 ? qty : 1,
                        UnitCost = cost,
                        NewSellingPrice = sell > 0 ? sell : null,
                        UpdateSellingPrice = sell > 0,
                        ShelfLocation = r.Data.GetValueOrDefault("Shelf", "الرف الرئيسي"),
                        ExpiryDate = exp != default ? exp : null,
                        SerialNumbers = r.Data.GetValueOrDefault("Serials", "").Split(new[] { ',', ';', '،' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList()
                    });
                    imported++;
                }

                if (draftItems.Any())
                {
                    decimal sub = draftItems.Sum(x => x.Quantity * x.UnitCost);
                    var draftDto = new Contracts.DTOs.Purchase.PurchaseCreateDto
                    {
                        SupplierId = supplierId,
                        IsDraft = true,
                        Notes = "مسودة مستوردة من Excel لأرصدة أول المدة — يرجى المراجعة ثم الترحيل",
                        Items = draftItems
                    };
                    await _context.Purchases.AddAsync(new Purchase
                    {
                        BranchId = branchId,
                        InvoiceNumber = $"DRAFT-IMP-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(100, 999)}",
                        SupplierId = supplierId,
                        PurchaseDate = DateTime.UtcNow,
                        SubTotal = sub,
                        TotalAmount = sub,
                        RemainingBalance = sub,
                        IsDraft = true,
                        DraftPayloadJson = JsonSerializer.Serialize(draftDto),
                        Notes = draftDto.Notes,
                        CreatedByUserName = userName,
                        InsertDate = DateTime.UtcNow
                    });
                }
            }

            await _context.PlatformAuditLogs.AddAsync(new PlatformAuditLog
            {
                Action = $"ExcelImport:{type}",
                BranchId = branchId,
                Reason = userName,
                Details = $"Imported={imported}, Updated={updated}, Skipped={skipped}, Failed={failedRows.Count}",
                Timestamp = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            _repositoryWrapper.Products.InvalidateCache();
            _repositoryWrapper.Categories.InvalidateCache();
            _repositoryWrapper.Suppliers.InvalidateCache();

            return Ok(new SingleObjectResponseModel<object>
            {
                IsDone = true,
                ReturnMessage = $"اكتمل الاستيراد: تمت إضافة {imported}، وتحديث {updated}، وتخطي {skipped} سجل.",
                SingleObject = new { ImportedCount = imported, UpdatedCount = updated, SkippedCount = skipped, FailedRows = failedRows }
            });
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = $"فشل الاستيراد: {ex.Message}" });
        }
    }

    private async Task<List<ImportRowPreview>> ParseAndValidateWorkbookAsync(XLWorkbook wb, string type, int branchId)
    {
        var results = new List<ImportRowPreview>();
        foreach (var ws in wb.Worksheets)
        {
            var rows = ws.RowsUsed().ToList();
            if (rows.Count < 2) continue;

            // Read keys from Row 2 (hidden) or fall back to Row 1
            var headerRow = rows[0];
            bool hasKeyRow = ws.Row(2).IsHidden || rows.Count > 1 && CleanCell(ws.Cell(2, 1)).All(c => char.IsLetterOrDigit(c) || c == '_');
            int keyRowIdx = hasKeyRow ? 2 : 1;
            int dataStartRow = hasKeyRow ? 3 : 2;

            var colMap = new Dictionary<int, string>();
            int lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 1;
            for (int c = 1; c <= lastCol; c++)
            {
                string key = CleanCell(ws.Cell(keyRowIdx, c));
                if (!string.IsNullOrWhiteSpace(key)) colMap[c] = key;
            }

            for (int r = dataStartRow; r <= (ws.LastRowUsed()?.RowNumber() ?? 0); r++)
            {
                var rowData = new Dictionary<string, string>();
                bool isEmpty = true;
                foreach (var kv in colMap)
                {
                    string val = CleanCell(ws.Cell(r, kv.Key));
                    if (!string.IsNullOrWhiteSpace(val)) isEmpty = false;
                    rowData[kv.Value] = val;
                }
                if (isEmpty) continue;

                var preview = new ImportRowPreview { RowNumber = r, SheetName = ws.Name, Data = rowData };
                await ValidateRowAsync(preview, type, branchId);
                results.Add(preview);
            }
        }
        return results;
    }

    private async Task ValidateRowAsync(ImportRowPreview row, string type, int branchId)
    {
        if (type == "categories")
        {
            string name = row.Data.GetValueOrDefault("Name", "");
            if (string.IsNullOrWhiteSpace(name)) { row.Status = "error"; row.Message = "اسم التصنيف مطلوب"; return; }
            row.IsDuplicate = await _context.Categories.AnyAsync(c => c.BranchId == branchId && !c.IsDeleted && c.Name.ToLower() == name.ToLower());
            if (row.IsDuplicate) { row.Status = "warning"; row.Message = "تصنيف موجود مسبقاً"; }
        }
        else if (type == "suppliers")
        {
            string name = row.Data.GetValueOrDefault("Name", "");
            string phone = NormalizePhone(row.Data.GetValueOrDefault("Phone", ""));
            if (string.IsNullOrWhiteSpace(name)) { row.Status = "error"; row.Message = "اسم المورد مطلوب"; return; }
            row.IsDuplicate = await _context.Suppliers.AnyAsync(s => s.BranchId == branchId && !s.IsDeleted && (s.CompanyName.ToLower() == name.ToLower() || (!string.IsNullOrEmpty(phone) && s.Phone == phone)));
            if (row.IsDuplicate) { row.Status = "warning"; row.Message = "مورد مسجل مسبقاً"; }
        }
        else if (type == "clients")
        {
            if (row.SheetName == "السيارات" || row.SheetName.Contains("الإضافية") || row.SheetName.Contains("سيارات إضافية"))
            {
                string plate = GetField(row.Data, "Plate", "PlateNumber", "رقم اللوحة", "اللوحة", "لوحة السيارة");
                if (string.IsNullOrWhiteSpace(plate))
                {
                    row.Status = "error";
                    row.Message = "رقم اللوحة مطلوب";
                    return;
                }
                string clientPhone = NormalizePhone(GetField(row.Data, "ClientPhone", "Phone", "هاتف العميل", "رقم الهاتف", "الهاتف"));
                if (string.IsNullOrWhiteSpace(clientPhone))
                {
                    row.Status = "error";
                    row.Message = "هاتف العميل مطلوب لربط السيارة بالعميل";
                    return;
                }
            }
            else
            {
                string name = GetField(row.Data, "Name", "Client", "ClientName", "اسم العميل", "الاسم", "اسم", "العميل");
                string phone = NormalizePhone(GetField(row.Data, "Phone", "Mobile", "Tel", "رقم الهاتف", "الهاتف", "الموبايل", "موبايل", "الجوال"));
                if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(phone))
                {
                    row.Status = "error";
                    row.Message = "اسم العميل ورقم الهاتف مطلوبان";
                    return;
                }
                if (string.IsNullOrWhiteSpace(name))
                {
                    row.Status = "error";
                    row.Message = "اسم العميل مطلوب";
                    return;
                }
                if (string.IsNullOrWhiteSpace(phone))
                {
                    row.Status = "error";
                    row.Message = "رقم هاتف العميل مطلوب";
                    return;
                }

                row.IsDuplicate = await _context.Clients.AnyAsync(c => c.BranchId == branchId && !c.IsDeleted && c.Phone == phone);
                if (row.IsDuplicate)
                {
                    row.Status = "warning";
                    row.Message = "رقم الهاتف مسجل مسبقاً (سيتم التحديث أو التخطي حسب الخيار المختار)";
                }
                else
                {
                    row.Status = "valid";
                    row.Message = "صالح للاستيراد";
                }
            }
        }
        else if (type == "products")
        {
            string name = row.Data.GetValueOrDefault("Name", "");
            string cat = row.Data.GetValueOrDefault("Category", "");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(cat)) { row.Status = "error"; row.Message = "اسم الصنف والتصنيف مطلوبان"; return; }
            string code = row.Data.GetValueOrDefault("Code", "");
            string bc = row.Data.GetValueOrDefault("Barcode", "");
            row.IsDuplicate = await _context.Products.AnyAsync(p => p.BranchId == branchId && !p.IsDeleted &&
                ((!string.IsNullOrEmpty(code) && p.SKU == code) || (!string.IsNullOrEmpty(bc) && p.Barcode == bc)));
            if (row.IsDuplicate) { row.Status = "warning"; row.Message = "صنف مكرر (كود/باركود)"; }
        }
        else if (type == "services")
        {
            string name = row.Data.GetValueOrDefault("Name", "");
            if (string.IsNullOrWhiteSpace(name)) { row.Status = "error"; row.Message = "اسم الخدمة مطلوب"; return; }
            row.IsDuplicate = await _context.WorkshopServices.AnyAsync(s => s.BranchId == branchId && !s.IsDeleted && s.Name.ToLower() == name.ToLower());
            if (row.IsDuplicate) { row.Status = "warning"; row.Message = "خدمة موجودة مسبقاً"; }
        }
        else if (type == "employees")
        {
            string name = row.Data.GetValueOrDefault("Name", "");
            if (string.IsNullOrWhiteSpace(name)) { row.Status = "error"; row.Message = "اسم الموظف مطلوب"; return; }
            row.IsDuplicate = await _context.Employees.AnyAsync(e => e.BranchId == branchId && !e.IsDeleted && e.Name.ToLower() == name.ToLower());
            if (row.IsDuplicate) { row.Status = "warning"; row.Message = "موظف مسجل مسبقاً"; }
        }
        else if (type == "lookups")
        {
            string typeCode = row.Data.GetValueOrDefault("TypeCode", "");
            string nameAr = row.Data.GetValueOrDefault("NameAr", "");
            if (string.IsNullOrWhiteSpace(typeCode) || string.IsNullOrWhiteSpace(nameAr)) { row.Status = "error"; row.Message = "كود القائمة والاسم بالعربي مطلوبان"; return; }
            var lt = await _context.LookupTypes.FirstOrDefaultAsync(t => t.BranchId == branchId && !t.IsDeleted && t.Code.ToLower() == typeCode.ToLower());
            if (lt == null) { row.Status = "error"; row.Message = $"القائمة '{typeCode}' غير موجودة"; return; }
            row.IsDuplicate = await _context.LookupValues.AnyAsync(v => v.BranchId == branchId && !v.IsDeleted && v.LookupTypeId == lt.Id && v.LabelAr.ToLower() == nameAr.ToLower());
            if (row.IsDuplicate) { row.Status = "warning"; row.Message = "القيمة مسجلة مسبقاً"; }
        }
        else if (type == "opening_purchases")
        {
            string key = row.Data.GetValueOrDefault("ProductCodeOrName", "");
            decimal.TryParse(ArabicNormalizer.Normalize(row.Data.GetValueOrDefault("Quantity", "0")), out decimal qty);
            if (string.IsNullOrWhiteSpace(key) || qty <= 0) { row.Status = "error"; row.Message = "الصنف والكمية > 0 مطلوبان"; return; }
        }
    }
}
