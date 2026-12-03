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
using Service_API.Services;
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
        else if (type == "historical_invoices" || type == "car_history")
        {
            BuildSheet(wb, "أرشيف الفواتير وتاريخ السيارات",
                new[] { "رقم اللوحة *", "نوع / موديل السيارة *", "اسم العميل *", "رقم الهاتف", "تاريخ الفاتورة (YYYY-MM-DD)", "رقم الفاتورة", "قراءة العداد (كم)", "المبلغ (ج.م) *", "البيان / تفاصيل الصيانة", "ملاحظات" },
                new[] { "Plate", "Model", "ClientName", "Phone", "Date", "InvoiceNumber", "Odometer", "Amount", "Description", "Notes" },
                new[] { "ص ج هـ 189", "تويوتا كورولا", "محمد الحلواني", "01012345678", "2020-03-02", "185", "145000", "850", "صيانة دورية وتغيير زيت وفلتر", "أرشيف يدوي" },
                new[] { "ل ب ج 7828", "هيونداي النترا", "اسلام", "01234567890", "2020-03-02", "152", "98000", "1250", "تيل فرامل أمامي وطنابير", "أرشيف يدوي" },
                new[] { "ري 8142", "كيا ريو", "سمرايز", "", "2020-03-02", "59", "62000", "450", "صيانة ميكانيكا وفحص", "" });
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
                                if (inv != null) inv.Quantity = initialQty;
                                else await _context.Inventories.AddAsync(new Inventory { BranchId = branchId, ProductId = match.Id, Quantity = initialQty, MinStock = match.MinQuantity, MaxStock = 500 });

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
                        await _context.Inventories.AddAsync(new Inventory { BranchId = branchId, ProductId = newProd.Id, Quantity = newProd.CurrentQuantity, MinStock = newProd.MinQuantity, MaxStock = 500 });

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

    private async Task AttachHistoricalBookingAsync(JobCard job, int branchId)
    {
        if (job.BookingId > 0)
            return;

        var client = job.ClientId.HasValue
            ? await _context.Clients.FirstOrDefaultAsync(c => c.Id == job.ClientId.Value && c.BranchId == branchId && !c.IsDeleted)
            : null;

        if (client == null)
        {
            client = new Client
            {
                BranchId = branchId,
                Name = string.IsNullOrWhiteSpace(job.CustomerName) ? "عميل مستورد" : job.CustomerName[..Math.Min(job.CustomerName.Length, 150)],
                Phone = string.IsNullOrWhiteSpace(job.CustomerPhone) ? "—" : job.CustomerPhone[..Math.Min(job.CustomerPhone.Length, 50)]
            };
            await _context.Clients.AddAsync(client);
            job.Client = client;
        }

        var bay = await _context.Bays
            .FirstOrDefaultAsync(b => b.BranchId == branchId && !b.IsDeleted);
        if (bay == null)
        {
            bay = new Bay
            {
                BranchId = branchId,
                Name = "مورد ترحيل تاريخي",
                IsActive = false,
                Notes = "سجل غير تشغيلي لربط أوامر الشغل التاريخية المستوردة"
            };
            await _context.Bays.AddAsync(bay);
        }

        var importedAt = job.InsertDate ?? DateTime.UtcNow;
        var bookingNumber = $"MIG-{branchId}-{job.JobNumber}";
        if (bookingNumber.Length > 100)
            bookingNumber = bookingNumber[..100];

        var booking = new Booking
        {
            BranchId = branchId,
            BookingNumber = bookingNumber,
            ClientId = client.Id > 0 ? client.Id : 0,
            Client = client,
            VehicleId = job.VehicleId,
            BayId = bay.Id > 0 ? bay.Id : 0,
            Bay = bay,
            BookingDate = importedAt.Date,
            StartTime = TimeSpan.Zero,
            EndTime = TimeSpan.FromMinutes(1),
            DurationMinutes = 1,
            Status = BookingStatus.Cancelled,
            Source = BookingSource.Other,
            Notes = $"حجز ترحيل غير تشغيلي للفاتورة التاريخية {job.JobNumber}",
            InsertDate = importedAt
        };

        await _context.Bookings.AddAsync(booking);
        job.Booking = booking;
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

    #region Legacy Invoices Batch Import

    public class ParsedInvoiceDocument
    {
        public string FileName { get; set; } = string.Empty;
        public string InvoiceNumber { get; set; } = string.Empty;
        public string ClientCode { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string ClientPhone { get; set; } = string.Empty;
        public string CarPlate { get; set; } = string.Empty;
        public string CarModel { get; set; } = string.Empty;
        public string CarColor { get; set; } = string.Empty;
        public decimal? Odometer { get; set; }
        public DateTime? EntryDate { get; set; }
        public DateTime? IssueDate { get; set; }
        public string? ExitTime { get; set; }
        public string? Notes { get; set; }

        public List<ParsedInvoiceItem> SpareParts { get; set; } = new();
        public List<ParsedInvoiceItem> Oils { get; set; } = new();
        public List<ParsedInvoiceItem> LaborServices { get; set; } = new();
        public List<ParsedInvoiceItem> ExternalWork { get; set; } = new();

        public decimal SubTotal { get; set; }
        public decimal Tax { get; set; }
        public decimal NetTotal { get; set; }
        public bool IsCompany { get; set; }
        public string? RawText { get; set; }
    }

    public class HistoricalCommitRequestDto
    {
        public List<HistoricalStagingItem> Items { get; set; } = new();
        public bool ImportCashSales { get; set; } = false;
        public string DuplicateStrategy { get; set; } = "skip"; // "skip" or "overwrite"
    }

    public class HistoricalStagingResponseDto
    {
        public int TotalFiles { get; set; }
        public int TotalParsed { get; set; }
        public int ReadyCount { get; set; }
        public int NeedsReviewCount { get; set; }
        public int IgnoredCount { get; set; }
        public int DuplicatesCount { get; set; }
        public List<HistoricalStagingItem> Ready { get; set; } = new();
        public List<HistoricalStagingItem> NeedsReview { get; set; } = new();
        public List<HistoricalStagingItem> Ignored { get; set; } = new();
        public List<HistoricalStagingItem> Duplicates { get; set; } = new();
    }

    public class ParsedInvoiceItem
    {
        public string Name { get; set; } = string.Empty;
        public decimal Quantity { get; set; } = 1;
        public decimal UnitPrice { get; set; }
        public decimal TotalPrice { get; set; }
    }

    public class InvoiceImportResultDto
    {
        public string FileName { get; set; } = string.Empty;
        public string InvoiceNumber { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string CarPlate { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
        public decimal TaxAmount { get; set; }
        public bool IsCompany { get; set; }
        public string Status { get; set; } = "success"; // success, skipped, error
        public string Message { get; set; } = string.Empty;
    }

    [HttpPost("invoices/stage")]
    [RequestFormLimits(MultipartBodyLengthLimit = 524288000, ValueCountLimit = 10000)]
    [RequestSizeLimit(524288000)]
    public async Task<IActionResult> StageInvoices([FromForm] List<IFormFile> files, [FromForm] string? clientType = null)
    {
        if (files == null || files.Count == 0)
            return BadRequest(new JsonResponseModel { StatusCode = 404, ReturnMessage = "يرجى تحديد ملف أو ملفات الفواتير السابقة (.xlsx أو .csv)" });

        int branchId = GetBranchId();
        var allStagingItems = new List<HistoricalStagingItem>();

        bool forceCompany = string.Equals(clientType, "company", StringComparison.OrdinalIgnoreCase);
        bool forceNormal = string.Equals(clientType, "normal", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(clientType, "individual", StringComparison.OrdinalIgnoreCase);

        var existingJobs = await _context.JobCards
            .Where(j => j.BranchId == branchId && !j.IsDeleted)
            .Select(j => new { j.JobNumber, j.CarPlate, Date = j.ClosedDate ?? j.InsertDate })
            .ToListAsync();

        var existingPlates = await _context.Vehicles
            .Where(v => v.BranchId == branchId && !v.IsDeleted)
            .Select(v => new { v.Id, v.PlateNumber, v.NormalizedPlate, v.ClientId, ClientName = v.Client != null ? v.Client.Name : "" })
            .ToListAsync();

        var existingClients = await _context.Clients
            .Where(c => c.BranchId == branchId && !c.IsDeleted)
            .Select(c => new { c.Id, c.Name, c.Phone, c.Type })
            .ToListAsync();

        foreach (var file in files)
        {
            var items = ParseFileToStagingItems(file);
            foreach (var item in items)
            {
                if (forceCompany)
                {
                    item.IsCompany = true;
                    if (item.TaxAmount == 0 && item.Amount > 0)
                    {
                        item.TaxAmount = Math.Round(item.Amount * 0.14m, 2);
                    }
                }
                else if (forceNormal)
                {
                    item.IsCompany = false;
                }
                else if (!item.IsCompany && !string.IsNullOrWhiteSpace(item.ClientName))
                {
                    if (item.ClientName.Contains("شرك") || item.ClientName.Contains("مؤسس") || item.ClientName.Contains("مصنع") ||
                        item.ClientName.Contains("بنك") || item.ClientName.Contains("توريد") || item.ClientName.Contains("مقاول"))
                    {
                        item.IsCompany = true;
                    }
                }

                var matchedCar = existingPlates.FirstOrDefault(p =>
                    (!string.IsNullOrEmpty(item.NormalizedPlate) && p.NormalizedPlate == item.NormalizedPlate) ||
                    (!string.IsNullOrEmpty(item.CarPlate) && p.PlateNumber == item.CarPlate));

                if (matchedCar != null)
                {
                    item.ExistingVehicleId = matchedCar.Id;
                    item.ExistingClientId = matchedCar.ClientId;
                    item.SuggestedClientMatch = matchedCar.ClientName;
                }
                else if (!string.IsNullOrWhiteSpace(item.ClientName))
                {
                    var matchedClient = existingClients.FirstOrDefault(c =>
                        c.Name.Equals(item.ClientName.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (matchedClient != null)
                    {
                        item.ExistingClientId = matchedClient.Id;
                        item.SuggestedClientMatch = matchedClient.Name;
                    }
                }

                bool isDup = existingJobs.Any(j =>
                    j.JobNumber.Equals(item.InvoiceNumber, StringComparison.OrdinalIgnoreCase) ||
                    (item.Date.HasValue && j.Date.HasValue && j.Date.Value.Date == item.Date.Value.Date &&
                     !string.IsNullOrEmpty(item.CarPlate) && j.CarPlate == item.CarPlate &&
                     item.CarPlate != "—"));

                if (isDup)
                {
                    item.IsDuplicate = true;
                    item.DuplicateReason = "توجد فاتورة سابقة بنفس التاريخ ورقم الفاتورة أو اللوحة";
                }

                allStagingItems.Add(item);
            }
        }

        var ready = allStagingItems.Where(i => i.LineType != HistoricalLineType.Ignored && !i.IsDuplicate && i.Confidence == ParseConfidence.High).ToList();
        var needsReview = allStagingItems.Where(i => i.LineType != HistoricalLineType.Ignored && !i.IsDuplicate && i.Confidence == ParseConfidence.NeedsReview).ToList();
        var ignored = allStagingItems.Where(i => i.LineType == HistoricalLineType.Ignored).ToList();
        var duplicates = allStagingItems.Where(i => i.IsDuplicate).ToList();

        return Ok(new JsonResponseModel
        {
            IsDone = true,
            StatusCode = 200,
            ReturnMessage = $"تم تحليل {allStagingItems.Count} سجلاً من {files.Count} ملفاً بنجاح.",
            JsonResult = new
            {
                totalFiles = files.Count,
                totalParsed = allStagingItems.Count,
                readyCount = ready.Count,
                needsReviewCount = needsReview.Count,
                ignoredCount = ignored.Count,
                duplicatesCount = duplicates.Count,
                ready,
                needsReview,
                ignored,
                duplicates
            }
        });
    }

    [HttpPost("invoices/commit")]
    public async Task<IActionResult> CommitHistoricalInvoices([FromBody] HistoricalCommitRequestDto request)
    {
        if (request == null || request.Items == null || request.Items.Count == 0)
            return BadRequest(new JsonResponseModel { StatusCode = 400, ReturnMessage = "لا توجد عناصر محددة للاستيراد." });

        if (request.Items.Any(item =>
                item.LineType == HistoricalLineType.Invoice &&
                !item.Date.HasValue))
        {
            return BadRequest(new JsonResponseModel
            {
                StatusCode = 400,
                ReturnMessage = "تاريخ الفاتورة مطلوب. حدده في خانة التاريخ قبل الاستيراد حتى لا تُسجل الفاتورة بتاريخ اليوم."
            });
        }

        if (!string.Equals(request.DuplicateStrategy, "skip", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new JsonResponseModel
            {
                StatusCode = 400,
                ReturnMessage = "لا يمكن استبدال فاتورة مسجلة من خلال الاستيراد؛ استخدم مسار تعديل الفاتورة المعتمد حتى لا يضيع سجلها."
            });
        }

        int branchId = GetBranchId();
        var results = new List<InvoiceImportResultDto>();
        int createdClients = 0;
        int createdVehicles = 0;
        int createdJobCards = 0;
        int skippedDuplicates = 0;
        int failedCount = 0;

        foreach (var item in request.Items)
        {
            if (item.LineType == HistoricalLineType.Ignored) continue;
            if (item.LineType == HistoricalLineType.CashSale && !request.ImportCashSales) continue;

            string invNum = (item.InvoiceNumber ?? "").Trim();
            if (string.IsNullOrWhiteSpace(invNum))
            {
                invNum = $"INV-{DateTime.UtcNow:yyMMdd}-{Random.Shared.Next(1000, 9999)}";
            }
            if (invNum.Length > 50) invNum = invNum.Substring(0, 50);

            var existingJob = await _context.JobCards
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(j => j.BranchId == branchId && !j.IsDeleted && j.JobNumber == invNum);

            if (existingJob != null)
            {
                skippedDuplicates++;
                results.Add(new InvoiceImportResultDto
                {
                    FileName = item.FileName,
                    InvoiceNumber = invNum,
                    ClientName = item.ClientName,
                    CarPlate = item.CarPlate,
                    TotalAmount = item.Amount,
                    Status = "skipped",
                    Message = "تم تخطي الفاتورة لأن رقمها مسجل مسبقاً"
                });
                continue;
            }

            using var itemTx = await _context.Database.BeginTransactionAsync();
            try
            {
                var invoiceDate = item.Date ?? DateTime.UtcNow;

                // 1. Client Handling
                Client? client = null;
                if (item.ExistingClientId.HasValue && item.ExistingClientId > 0)
                {
                    client = await _context.Clients.FirstOrDefaultAsync(c => c.Id == item.ExistingClientId && c.BranchId == branchId && !c.IsDeleted);
                }
                if (client == null && !string.IsNullOrWhiteSpace(item.ClientName) && item.ClientName != "عميل نقدي" && item.ClientName != "مبيعات نقدية")
                {
                    string rawClientName = item.ClientName.Trim();
                    string safeClientName = rawClientName.Length > 140 ? rawClientName.Substring(0, 140).Trim() : rawClientName;
                    string normName = safeClientName.ToLowerInvariant();

                    client = await _context.Clients
                        .FirstOrDefaultAsync(c => c.BranchId == branchId && !c.IsDeleted && c.Name.ToLower() == normName);

                    if (client == null)
                    {
                        string safePhone = !string.IsNullOrWhiteSpace(item.ClientPhone) ? item.ClientPhone.Trim() : "01000000000";
                        if (safePhone.Length > 50) safePhone = safePhone.Substring(0, 50);

                        string? safeCarPlate = item.CarPlate?.Trim();
                        if (safeCarPlate != null && safeCarPlate.Length > 50) safeCarPlate = safeCarPlate.Substring(0, 50);

                        string? safeCarModel = item.CarModel?.Trim();
                        if (safeCarModel != null && safeCarModel.Length > 100) safeCarModel = safeCarModel.Substring(0, 100);

                        client = new Client
                        {
                            Name = safeClientName,
                            Phone = safePhone,
                            Type = item.IsCompany ? ClientType.Company : ClientType.Individual,
                            CarPlate = safeCarPlate,
                            CarModel = safeCarModel,
                            BranchId = branchId,
                            InsertDate = invoiceDate
                        };
                        await _context.Clients.AddAsync(client);
                        await _context.SaveChangesAsync();
                        createdClients++;
                    }
                    else if (item.IsCompany && client.Type != ClientType.Company)
                    {
                        client.Type = ClientType.Company;
                        await _context.SaveChangesAsync();
                    }
                }

                // 2. Vehicle Handling
                Vehicle? vehicle = null;
                if (item.ExistingVehicleId.HasValue && item.ExistingVehicleId > 0)
                {
                    vehicle = await _context.Vehicles.FirstOrDefaultAsync(v => v.Id == item.ExistingVehicleId && v.BranchId == branchId && !v.IsDeleted);
                }
                if (vehicle == null && !string.IsNullOrWhiteSpace(item.CarPlate) && item.CarPlate != "—")
                {
                    string cleanPlate = item.CarPlate.Trim();
                    if (cleanPlate.Length > 50) cleanPlate = cleanPlate.Substring(0, 50);
                    string normPlate = HistoricalCashbookParser.NormalizePlate(cleanPlate);
                    if (normPlate.Length > 50) normPlate = normPlate.Substring(0, 50);

                    vehicle = await _context.Vehicles
                        .FirstOrDefaultAsync(v => v.BranchId == branchId && !v.IsDeleted &&
                            (v.PlateNumber == cleanPlate || (v.NormalizedPlate != null && v.NormalizedPlate == normPlate)));

                    if (vehicle == null)
                    {
                        string safeModel = item.CarModel?.Trim() ?? "—";
                        if (safeModel.Length > 100) safeModel = safeModel.Substring(0, 100);

                        vehicle = new Vehicle
                        {
                            PlateNumber = cleanPlate,
                            NormalizedPlate = normPlate,
                            Model = safeModel,
                            CurrentMileage = item.Odometer,
                            ClientId = client?.Id,
                            BranchId = branchId,
                            InsertDate = invoiceDate
                        };
                        await _context.Vehicles.AddAsync(vehicle);
                        await _context.SaveChangesAsync();
                        createdVehicles++;
                    }
                    else
                    {
                        if (item.Odometer.HasValue && item.Odometer > (vehicle.CurrentMileage ?? 0))
                        {
                            vehicle.CurrentMileage = item.Odometer.Value;
                            await _context.SaveChangesAsync();
                        }
                    }
                }

                // 3. JobCard Creation
                var jobCard = existingJob ?? new JobCard();
                jobCard.JobNumber = invNum;
                jobCard.ClientId = client?.Id;
                jobCard.VehicleId = vehicle?.Id;

                string custName = item.ClientName?.Trim() ?? "عميل كريم";
                jobCard.CustomerName = custName.Length > 140 ? custName.Substring(0, 140) : custName;

                string custPhone = client?.Phone ?? item.ClientPhone?.Trim() ?? "—";
                jobCard.CustomerPhone = custPhone.Length > 50 ? custPhone.Substring(0, 50) : custPhone;

                string plateStr = item.CarPlate?.Trim() ?? "—";
                jobCard.CarPlate = plateStr.Length > 50 ? plateStr.Substring(0, 50) : plateStr;

                string modelStr = item.CarModel?.Trim() ?? "—";
                jobCard.CarModel = modelStr.Length > 100 ? modelStr.Substring(0, 100) : modelStr;

                jobCard.Odometer = item.Odometer;
                jobCard.InsertDate = invoiceDate;
                jobCard.ClosedDate = invoiceDate;
                jobCard.Status = JobCardStatus.Paid;
                if (item.TaxAmount > 0 && item.Amount > item.TaxAmount)
                {
                    jobCard.SubTotal = item.Amount - item.TaxAmount;
                    jobCard.Tax = item.TaxAmount;
                    jobCard.TotalAmount = item.Amount;
                }
                else
                {
                    jobCard.SubTotal = item.Amount;
                    jobCard.Tax = item.TaxAmount;
                    jobCard.TotalAmount = item.Amount + item.TaxAmount;
                }
                jobCard.PaidAmount = jobCard.TotalAmount;
                jobCard.RemainingBalance = 0;
                jobCard.Notes = string.IsNullOrWhiteSpace(item.Description)
                    ? "أرشيف تاريخي مستورد"
                    : $"{item.Description} (أرشيف تاريخي مستورد)";
                jobCard.BranchId = branchId;
                jobCard.IsStockDeducted = false;
                jobCard.IsHistorical = true;
                jobCard.Source = "Imported";
                jobCard.RawImportedText = !string.IsNullOrWhiteSpace(item.RawLine) && item.RawLine.Length > 450
                    ? item.RawLine.Substring(0, 450)
                    : item.RawLine;
                await AttachHistoricalBookingAsync(jobCard, branchId);

                if (existingJob == null)
                {
                    await _context.JobCards.AddAsync(jobCard);
                }
                await _context.SaveChangesAsync();

                if (existingJob == null)
                {
                    string safeServiceName = !string.IsNullOrWhiteSpace(item.Description)
                        ? (item.Description.Length > 180 ? item.Description.Substring(0, 177) + "..." : item.Description)
                        : "أعمال وصيانة مستوردة";

                    string? safeServiceNotes = !string.IsNullOrWhiteSpace(item.RawLine)
                        ? (item.RawLine.Length > 280 ? item.RawLine.Substring(0, 277) + "..." : item.RawLine)
                        : null;

                    var serviceLine = new JobCardService
                    {
                        JobCardId = jobCard.Id,
                        ServiceName = safeServiceName,
                        Category = "صيانة تاريخية",
                        Price = item.Amount,
                        BranchId = branchId,
                        Notes = safeServiceNotes
                    };
                    await _context.JobCardServices.AddAsync(serviceLine);
                    await _context.SaveChangesAsync();
                }

                await itemTx.CommitAsync();

                createdJobCards++;
                results.Add(new InvoiceImportResultDto
                {
                    FileName = item.FileName,
                    InvoiceNumber = invNum,
                    ClientName = item.ClientName,
                    CarPlate = item.CarPlate,
                    TotalAmount = item.Amount,
                    Status = "success",
                    Message = $"تم استيراد الفاتورة بنجاح كأرشيف تاريخي (المبلغ: {item.Amount:0.00} ج.م)"
                });
            }
            catch (Exception ex)
            {
                await itemTx.RollbackAsync();
                _context.ChangeTracker.Clear();
                failedCount++;
                string errMsg = ex.InnerException?.Message ?? ex.Message;
                results.Add(new InvoiceImportResultDto
                {
                    FileName = item.FileName,
                    InvoiceNumber = invNum,
                    ClientName = item.ClientName,
                    CarPlate = item.CarPlate,
                    Status = "error",
                    Message = $"خطأ أثناء الحفظ: {errMsg}"
                });
            }
        }

        return Ok(new JsonResponseModel
        {
            IsDone = true,
            StatusCode = 200,
            ReturnMessage = $"تم حفظ {createdJobCards} فاتورة تاريخية بنجاح، وتخطي {skippedDuplicates} مكررة، وإضافة {createdClients} عميل و {createdVehicles} سيارة.",
            JsonResult = new
            {
                jobCardsCreated = createdJobCards,
                duplicatesSkipped = skippedDuplicates,
                clientsCreated = createdClients,
                vehiclesCreated = createdVehicles,
                failedCount,
                details = results
            }
        });
    }

    [HttpPost("invoices/batch-upload")]
    [RequestFormLimits(MultipartBodyLengthLimit = 524288000, ValueCountLimit = 10000)]
    [RequestSizeLimit(524288000)]
    public async Task<IActionResult> BatchUploadInvoices([FromForm] List<IFormFile> files, [FromQuery] string duplicateStrategy = "skip")
    {
        if (files == null || files.Count == 0)
            return BadRequest(new JsonResponseModel { StatusCode = 404, ReturnMessage = "يرجى تحديد ملف أو ملفات الفواتير السابقة (.xlsx أو .csv)" });

        if (!string.Equals(duplicateStrategy, "skip", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new JsonResponseModel
            {
                StatusCode = 400,
                ReturnMessage = "لا يمكن استبدال فاتورة مسجلة من خلال الاستيراد؛ استخدم مسار تعديل الفاتورة المعتمد حتى لا يضيع سجلها."
            });
        }

        int branchId = GetBranchId();
        var results = new List<InvoiceImportResultDto>();
        int createdClients = 0;
        int createdVehicles = 0;
        int importedInvoices = 0;
        int skippedInvoices = 0;

        foreach (var file in files)
        {
            var parsedDocs = ParseInvoiceFile(file);
            if (parsedDocs == null || parsedDocs.Count == 0)
            {
                results.Add(new InvoiceImportResultDto
                {
                    FileName = file.FileName,
                    Status = "error",
                    Message = "تعذر قراءة الفاتورة من هذا الملف (الملف فارغ أو لا يطابق بنية الفواتير)"
                });
                continue;
            }

            foreach (var doc in parsedDocs)
            {
                if (string.IsNullOrWhiteSpace(doc.ClientName) && string.IsNullOrWhiteSpace(doc.CarPlate) && string.IsNullOrWhiteSpace(doc.InvoiceNumber))
                {
                    results.Add(new InvoiceImportResultDto
                    {
                        FileName = file.FileName,
                        InvoiceNumber = doc.InvoiceNumber,
                        Status = "error",
                        Message = "تعذر قراءة بيانات الفاتورة (الملف فارغ أو لا يطابق القالب)"
                    });
                    continue;
                }

                if (string.IsNullOrWhiteSpace(doc.InvoiceNumber))
                {
                    doc.InvoiceNumber = $"INV-{DateTime.UtcNow:yyMM}-{Random.Shared.Next(1000, 9999)}";
                }

                var existingJob = await _context.JobCards
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(j => j.BranchId == branchId && !j.IsDeleted && j.JobNumber == doc.InvoiceNumber);

                if (existingJob != null)
                {
                    skippedInvoices++;
                    results.Add(new InvoiceImportResultDto
                    {
                        FileName = file.FileName,
                        InvoiceNumber = doc.InvoiceNumber,
                        ClientName = doc.ClientName,
                        CarPlate = doc.CarPlate,
                        TotalAmount = doc.NetTotal,
                        TaxAmount = doc.Tax,
                        IsCompany = doc.IsCompany,
                        Status = "skipped",
                        Message = "تم تخطي الفاتورة لأن رقمها مسجل مسبقاً بالنظام"
                    });
                    continue;
                }

                try
                {
                    Client? client = null;
                    if (!string.IsNullOrWhiteSpace(doc.ClientName) && doc.ClientName != "عميل نقدي" && doc.ClientName != "مبيعات نقدية")
                    {
                        string normName = doc.ClientName.Trim().ToLowerInvariant();
                        client = await _context.Clients
                            .FirstOrDefaultAsync(c => c.BranchId == branchId && !c.IsDeleted && c.Name.ToLower() == normName);

                        if (client == null)
                        {
                            client = new Client
                            {
                                Name = doc.ClientName.Trim(),
                                Phone = !string.IsNullOrWhiteSpace(doc.ClientPhone) ? doc.ClientPhone.Trim() : "01000000000",
                                Type = doc.IsCompany ? ClientType.Company : ClientType.Individual,
                                CarPlate = doc.CarPlate?.Trim(),
                                CarModel = doc.CarModel?.Trim(),
                                BranchId = branchId,
                                InsertDate = doc.EntryDate ?? DateTime.UtcNow
                            };
                            await _context.Clients.AddAsync(client);
                            await _context.SaveChangesAsync();
                            createdClients++;
                        }
                        else if (doc.IsCompany && client.Type != ClientType.Company)
                        {
                            client.Type = ClientType.Company;
                            await _context.SaveChangesAsync();
                        }
                    }

                    Vehicle? vehicle = null;
                    if (!string.IsNullOrWhiteSpace(doc.CarPlate) && doc.CarPlate != "—")
                    {
                        string cleanPlate = doc.CarPlate.Trim();
                        string normPlate = HistoricalCashbookParser.NormalizePlate(cleanPlate);

                        vehicle = await _context.Vehicles
                            .FirstOrDefaultAsync(v => v.BranchId == branchId && !v.IsDeleted &&
                                (v.PlateNumber == cleanPlate || (v.NormalizedPlate != null && v.NormalizedPlate == normPlate)));

                        if (vehicle == null)
                        {
                            vehicle = new Vehicle
                            {
                                PlateNumber = cleanPlate,
                                NormalizedPlate = normPlate,
                                Model = doc.CarModel?.Trim() ?? "—",
                                Color = doc.CarColor?.Trim(),
                                CurrentMileage = (int)(doc.Odometer ?? 0),
                                ClientId = client?.Id,
                                BranchId = branchId,
                                InsertDate = doc.EntryDate ?? DateTime.UtcNow
                            };
                            await _context.Vehicles.AddAsync(vehicle);
                            await _context.SaveChangesAsync();
                            createdVehicles++;
                        }
                        else
                        {
                            if (doc.Odometer.HasValue && doc.Odometer > (vehicle.CurrentMileage ?? 0))
                            {
                                vehicle.CurrentMileage = (int)doc.Odometer.Value;
                                await _context.SaveChangesAsync();
                            }
                        }
                    }

                    var jobCard = existingJob ?? new JobCard();
                    jobCard.JobNumber = doc.InvoiceNumber.Trim();
                    jobCard.ClientId = client?.Id;
                    jobCard.VehicleId = vehicle?.Id;
                    jobCard.CustomerName = doc.ClientName?.Trim() ?? "عميل كريم";
                    jobCard.CustomerPhone = client?.Phone ?? doc.ClientPhone?.Trim() ?? "—";
                    jobCard.CarPlate = doc.CarPlate?.Trim() ?? "—";
                    jobCard.CarModel = doc.CarModel?.Trim() ?? "—";
                    jobCard.Odometer = (int)(doc.Odometer ?? 0);
                    jobCard.InsertDate = doc.EntryDate ?? doc.IssueDate ?? DateTime.UtcNow;
                    jobCard.ClosedDate = doc.IssueDate ?? doc.EntryDate ?? DateTime.UtcNow;
                    jobCard.Status = JobCardStatus.Paid;
                    jobCard.SubTotal = doc.SubTotal > 0 ? doc.SubTotal : doc.NetTotal;
                    jobCard.Tax = doc.Tax;
                    jobCard.TotalAmount = doc.NetTotal;
                    jobCard.PaidAmount = doc.NetTotal;
                    jobCard.RemainingBalance = 0;
                    jobCard.Notes = string.IsNullOrWhiteSpace(doc.Notes) ? "تم الاستيراد من فواتير سابقة" : $"{doc.Notes} (استيراد سابق)";
                    jobCard.BranchId = branchId;
                    jobCard.IsStockDeducted = false;
                    jobCard.IsHistorical = true;
                    jobCard.Source = "Imported";
                    jobCard.RawImportedText = doc.RawText;
                    await AttachHistoricalBookingAsync(jobCard, branchId);

                    if (existingJob == null)
                    {
                        await _context.JobCards.AddAsync(jobCard);
                    }
                    await _context.SaveChangesAsync();

                    if (existingJob != null)
                    {
                        var oldSvcs = await _context.JobCardServices.Where(s => s.JobCardId == jobCard.Id).ToListAsync();
                        _context.JobCardServices.RemoveRange(oldSvcs);
                        var oldProds = await _context.JobCardProducts.Where(p => p.JobCardId == jobCard.Id).ToListAsync();
                        _context.JobCardProducts.RemoveRange(oldProds);
                        await _context.SaveChangesAsync();
                    }

                    var servicesToAdd = new List<JobCardService>();
                    foreach (var s in doc.LaborServices)
                    {
                        servicesToAdd.Add(new JobCardService
                        {
                            JobCardId = jobCard.Id,
                            ServiceName = s.Name,
                            Category = "ميكانيكا",
                            Price = s.TotalPrice,
                            BranchId = branchId
                        });
                    }
                    foreach (var ext in doc.ExternalWork)
                    {
                        servicesToAdd.Add(new JobCardService
                        {
                            JobCardId = jobCard.Id,
                            ServiceName = "أعمال خارجية",
                            Category = "أعمال خارجية",
                            Notes = ext.Name,
                            Price = ext.TotalPrice,
                            BranchId = branchId
                        });
                    }

                    var productsToAdd = new List<JobCardProduct>();
                    foreach (var p in doc.SpareParts)
                    {
                        productsToAdd.Add(new JobCardProduct
                        {
                            JobCardId = jobCard.Id,
                            ProductId = null, // Important: Nullable ProductId for imported items
                            ProductName = p.Name,
                            Unit = "قطعة",
                            Quantity = p.Quantity > 0 ? p.Quantity : 1,
                            UnitPrice = p.UnitPrice > 0 ? p.UnitPrice : p.TotalPrice,
                            TotalPrice = p.TotalPrice,
                            BranchId = branchId
                        });
                    }
                    foreach (var o in doc.Oils)
                    {
                        productsToAdd.Add(new JobCardProduct
                        {
                            JobCardId = jobCard.Id,
                            ProductId = null, // Important: Nullable ProductId for imported items
                            ProductName = o.Name,
                            Unit = "لتر",
                            Quantity = o.Quantity > 0 ? o.Quantity : 1,
                            UnitPrice = o.UnitPrice > 0 ? o.UnitPrice : o.TotalPrice,
                            TotalPrice = o.TotalPrice,
                            BranchId = branchId
                        });
                    }

                    if (!servicesToAdd.Any() && !productsToAdd.Any())
                    {
                        servicesToAdd.Add(new JobCardService
                        {
                            JobCardId = jobCard.Id,
                            ServiceName = !string.IsNullOrWhiteSpace(doc.Notes) ? doc.Notes : "أعمال وصيانة مستوردة",
                            Category = "صيانة تاريخية",
                            Price = doc.NetTotal,
                            BranchId = branchId,
                            Notes = doc.RawText
                        });
                    }

                    if (servicesToAdd.Any()) await _context.JobCardServices.AddRangeAsync(servicesToAdd);
                    if (productsToAdd.Any()) await _context.JobCardProducts.AddRangeAsync(productsToAdd);
                    await _context.SaveChangesAsync();

                    importedInvoices++;

                    results.Add(new InvoiceImportResultDto
                    {
                        FileName = file.FileName,
                        InvoiceNumber = doc.InvoiceNumber,
                        ClientName = doc.ClientName,
                        CarPlate = doc.CarPlate,
                        TotalAmount = doc.NetTotal,
                        TaxAmount = doc.Tax,
                        IsCompany = doc.IsCompany,
                        Status = "success",
                        Message = $"تم استيراد الفاتورة بنجاح كأرشيف تاريخي (الصافي: {doc.NetTotal:0.00} ج.م)"
                    });
                }
                catch (Exception ex)
                {
                    string errMsg = ex.InnerException?.Message ?? ex.Message;
                    results.Add(new InvoiceImportResultDto
                    {
                        FileName = file.FileName,
                        InvoiceNumber = doc.InvoiceNumber,
                        ClientName = doc.ClientName,
                        CarPlate = doc.CarPlate,
                        Status = "error",
                        Message = $"خطأ أثناء الحفظ: {errMsg}"
                    });
                }
            }
        }

        return Ok(new JsonResponseModel
        {
            IsDone = true,
            StatusCode = 200,
            ReturnMessage = $"تم استيراد {importedInvoices} فاتورة بنجاح، وتخطي {skippedInvoices} مكررة، وإضافة {createdClients} عميل جديد و {createdVehicles} سيارة.",
            JsonResult = new
            {
                totalFiles = files.Count,
                invoicesImported = importedInvoices,
                duplicatesSkipped = skippedInvoices,
                clientsCreated = createdClients,
                vehiclesCreated = createdVehicles,
                details = results
            }
        });
    }

    private List<HistoricalStagingItem> ParseFileToStagingItems(IFormFile file)
    {
        var stagingList = new List<HistoricalStagingItem>();
        using var ms = new MemoryStream();
        file.CopyTo(ms);
        byte[] bytes = ms.ToArray();
        if (bytes.Length == 0) return stagingList;

        var allSheetsRows = new List<List<List<string>>>();

        bool isZipXlsx = bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04;
        bool isOleXls = bytes.Length >= 8 && bytes[0] == 0xD0 && bytes[1] == 0xCF && bytes[2] == 0x11 && bytes[3] == 0xE0;
        string fileNameLower = file.FileName.ToLowerInvariant();
        bool nameHasXlsx = fileNameLower.EndsWith(".xlsx") || fileNameLower.Contains(".xlsx") || fileNameLower.StartsWith("xlsx.");
        bool nameHasXls = fileNameLower.EndsWith(".xls") || fileNameLower.Contains(".xls") || fileNameLower.StartsWith("xls.");

        if (isZipXlsx || nameHasXlsx)
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                using var wb = new XLWorkbook(stream);
                foreach (var ws in wb.Worksheets)
                {
                    var sheetRows = new List<List<string>>();
                    var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
                    var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
                    if (lastRow == 0) continue;

                    for (int r = 1; r <= lastRow; r++)
                    {
                        var rowCells = new List<string>();
                        for (int c = 1; c <= Math.Min(lastCol, 30); c++)
                        {
                            rowCells.Add(CleanCell(ws.Cell(r, c)));
                        }
                        sheetRows.Add(rowCells);
                    }
                    if (sheetRows.Any()) allSheetsRows.Add(sheetRows);
                }
            }
            catch { }
        }

        if (allSheetsRows.Count == 0 && (isOleXls || nameHasXls))
        {
            try
            {
                var rows = ReadBiff8ExcelRows(bytes);
                if (rows.Any()) allSheetsRows.Add(rows);
            }
            catch { }
        }

        if (allSheetsRows.Count == 0)
        {
            try
            {
                string text = System.Text.Encoding.UTF8.GetString(bytes);
                if (!text.Contains("فاتور") && !text.Contains("العميل") && !text.Contains("السيار") && !text.Contains("قطع الغيار"))
                {
                    System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                    text = System.Text.Encoding.GetEncoding(1256).GetString(bytes);
                }

                var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                var csvRows = new List<List<string>>();
                foreach (var line in lines)
                {
                    char sep = line.Contains('\t') ? '\t' : (line.Contains(';') ? ';' : ',');
                    csvRows.Add(line.Split(sep).Select(s => s.Trim().Trim('"')).ToList());
                }
                if (csvRows.Any()) allSheetsRows.Add(csvRows);
            }
            catch { }
        }

        if (allSheetsRows.Count == 0) return stagingList;

        foreach (var rows in allSheetsRows)
        {
            // 1. Check if this sheet is a Price Quotation (بيان أسعار)
            var quotationDoc = HistoricalCashbookParser.ParseQuotationDocument(rows, file.FileName);
            if (quotationDoc != null)
            {
                stagingList.Add(quotationDoc);
                continue;
            }

            // 2. Otherwise it's a Daily Cashbook format (Sheet1)
            // Cell A1-ish holds the date text like "الاثنين 2/3/2020"
            DateTime? sheetDate = null;
            for (int r = 0; r < Math.Min(5, rows.Count); r++)
            {
                for (int c = 0; c < Math.Min(5, rows[r].Count); c++)
                {
                    var cellText = rows[r][c];
                    var extracted = HistoricalCashbookParser.ExtractDateFromTextOrFileName(cellText, file.FileName);
                    if (extracted.HasValue)
                    {
                        sheetDate = extracted.Value;
                        break;
                    }
                }
                if (sheetDate.HasValue) break;
            }

            if (!sheetDate.HasValue)
            {
                sheetDate = HistoricalCashbookParser.ExtractDateFromTextOrFileName(null, file.FileName) ?? DateTime.UtcNow;
            }

            // Detect column headers if present
            int descCol = -1;
            int debitCol = -1;
            int creditCol = -1;
            int balanceCol = -1;
            int startRow = 0;

            for (int r = 0; r < Math.Min(10, rows.Count); r++)
            {
                var row = rows[r];
                for (int c = 0; c < row.Count; c++)
                {
                    string colHeader = row[c].Trim();
                    if (colHeader.Contains("البيان") || colHeader.Contains("الوصف") || colHeader.Contains("شرح")) descCol = c;
                    else if (colHeader.Contains("مدين") || colHeader.Contains("منه") || colHeader.Contains("قبض") || colHeader.Contains("وارد")) debitCol = c;
                    else if (colHeader.Contains("دائن") || colHeader.Contains("له") || colHeader.Contains("صرف") || colHeader.Contains("منصرف")) creditCol = c;
                    else if (colHeader.Contains("رصيد")) balanceCol = c;
                }
                if (descCol >= 0 && (debitCol >= 0 || creditCol >= 0))
                {
                    startRow = r + 1;
                    break;
                }
            }

            if (descCol == -1) descCol = 0;
            if (debitCol == -1) debitCol = 1;
            if (creditCol == -1) creditCol = 2;

            for (int r = startRow; r < rows.Count; r++)
            {
                var row = rows[r];
                if (row.Count == 0) continue;

                string rawLine = descCol < row.Count ? row[descCol]?.Trim() ?? "" : "";

                // If col 0 was empty or not text, check if any cell in the row starts with or contains "فاتور" or "مبيعات"
                if (!rawLine.Contains("فاتور") && !rawLine.Contains("مبيعات") && !rawLine.Contains("سلف") && !rawLine.Contains("عهد"))
                {
                    for (int c = 0; c < row.Count; c++)
                    {
                        if (row[c].Contains("فاتور") || row[c].Contains("مبيعات"))
                        {
                            rawLine = row[c].Trim();
                            break;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(rawLine) || rawLine == "البيان" || rawLine == "الاجمالي" || rawLine == "الإجمالي")
                    continue;

                decimal debit = 0;
                decimal credit = 0;

                if (debitCol < row.Count)
                {
                    string clean = CleanNum(row[debitCol]);
                    decimal.TryParse(clean, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out debit);
                }
                if (creditCol < row.Count)
                {
                    string clean = CleanNum(row[creditCol]);
                    decimal.TryParse(clean, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out credit);
                }

                if (debit == 0)
                {
                    for (int c = 0; c < row.Count; c++)
                    {
                        if (c == descCol || c == balanceCol) continue;
                        string clean = CleanNum(row[c]);
                        if (decimal.TryParse(clean, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out decimal val) && val > 0)
                        {
                            debit = val;
                            break;
                        }
                    }
                }

                var item = HistoricalCashbookParser.ParseDailyCashbookRow(rawLine, debit, credit, sheetDate, file.FileName, r + 1);
                stagingList.Add(item);
            }
        }

        return stagingList;
    }

    private List<ParsedInvoiceDocument> ParseInvoiceFile(IFormFile file)
    {
        var list = new List<ParsedInvoiceDocument>();
        using var ms = new MemoryStream();
        file.CopyTo(ms);
        byte[] bytes = ms.ToArray();
        if (bytes.Length == 0) return list;

        // 1. Detect file type by magic bytes or filename
        bool isZipXlsx = bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04;
        bool isOleXls = bytes.Length >= 8 && bytes[0] == 0xD0 && bytes[1] == 0xCF && bytes[2] == 0x11 && bytes[3] == 0xE0;
        string fileNameLower = file.FileName.ToLowerInvariant();
        bool nameHasXlsx = fileNameLower.EndsWith(".xlsx") || fileNameLower.Contains(".xlsx") || fileNameLower.StartsWith("xlsx.");
        bool nameHasXls = fileNameLower.EndsWith(".xls") || fileNameLower.Contains(".xls") || fileNameLower.StartsWith("xls.");

        if (isZipXlsx || nameHasXlsx)
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                using var wb = new XLWorkbook(stream);
                foreach (var ws in wb.Worksheets)
                {
                    var rows = new List<List<string>>();
                    var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
                    var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
                    if (lastRow == 0) continue;

                    for (int r = 1; r <= lastRow; r++)
                    {
                        var rowCells = new List<string>();
                        for (int c = 1; c <= Math.Min(lastCol, 40); c++)
                        {
                            rowCells.Add(CleanCell(ws.Cell(r, c)));
                        }
                        rows.Add(rowCells);
                    }

                    var doc = ParseRowsToInvoice(rows, file.FileName);
                    if (doc != null) list.Add(doc);
                }
                if (list.Any()) return list;
            }
            catch { }
        }

        if (isOleXls || nameHasXls)
        {
            try
            {
                var rows = ReadBiff8ExcelRows(bytes);
                if (rows.Any())
                {
                    var doc = ParseRowsToInvoice(rows, file.FileName);
                    if (doc != null) list.Add(doc);
                    return list;
                }
            }
            catch { }
        }

        // 3. Text / CSV fallback
        string text = "";
        try
        {
            string utf8Text = System.Text.Encoding.UTF8.GetString(bytes);
            if (utf8Text.Contains("فاتور") || utf8Text.Contains("العميل") || utf8Text.Contains("السيار") || utf8Text.Contains("قطع الغيار"))
            {
                text = utf8Text;
            }
            else
            {
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                var win1256 = System.Text.Encoding.GetEncoding(1256);
                string winText = win1256.GetString(bytes);
                if (winText.Contains("فاتور") || winText.Contains("العميل") || winText.Contains("السيار") || winText.Contains("قطع الغيار"))
                {
                    text = winText;
                }
                else
                {
                    text = utf8Text;
                }
            }
        }
        catch
        {
            text = System.Text.Encoding.Default.GetString(bytes);
        }

        var csvRows = new List<List<string>>();
        using var stringReader = new StringReader(text);
        string? line;
        while ((line = stringReader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            char delim = line.Contains('\t') ? '\t' : (line.Contains(';') && !line.Contains(',') ? ';' : ',');
            var cells = line.Split(delim).Select(c => c.Trim().Trim('"')).ToList();
            csvRows.Add(cells);
        }

        var csvDoc = ParseRowsToInvoice(csvRows, file.FileName);
        if (csvDoc != null) list.Add(csvDoc);

        return list;
    }

    private ParsedInvoiceDocument ParseRowsToInvoice(List<List<string>> rows, string fileName)
    {
        var doc = new ParsedInvoiceDocument { FileName = fileName };
        string currentSection = "";

        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            if (row == null || row.Count == 0) continue;
            var cells = row.Select(c => c?.Trim() ?? "").ToList();
            string rowText = string.Join(" ", cells);
            if (string.IsNullOrWhiteSpace(rowText)) continue;

            // Check Metadata Cells
            for (int c = 0; c < cells.Count; c++)
            {
                var cell = cells[c];
                if (string.IsNullOrWhiteSpace(cell)) continue;

                if (cell.Contains("رقم الفاتور") || cell.Contains("رقم الفاتورة"))
                {
                    doc.InvoiceNumber = GetNextCell(cells, c);
                }
                else if (cell.Contains("كود العميل"))
                {
                    doc.ClientCode = GetNextCell(cells, c);
                }
                else if (cell.Contains("اسم العميل") || cell.Contains("أسم العميل"))
                {
                    doc.ClientName = GetNextCell(cells, c);
                }
                else if (cell.Contains("رقم السيار") || cell.Contains("رقم السيارة"))
                {
                    doc.CarPlate = GetNextCell(cells, c);
                }
                else if (cell.Contains("قراءة العداد") || cell.Contains("العداد"))
                {
                    string odo = GetNextCell(cells, c);
                    if (decimal.TryParse(CleanNum(odo), out var odoVal))
                        doc.Odometer = odoVal;
                }
                else if (cell.Contains("تاريخ الدخول"))
                {
                    string dStr = GetNextCell(cells, c);
                    doc.EntryDate = ParseFlexibleDate(dStr);
                }
                else if (cell.Contains("تاريخ الاصدار") || cell.Contains("تاريخ الإصدار") || cell.Contains("تاريخ الخروج"))
                {
                    string dStr = GetNextCell(cells, c);
                    doc.IssueDate = ParseFlexibleDate(dStr);
                }
                else if (cell.Contains("ساعة الخروج") || cell.Contains("ساعه الخروج"))
                {
                    doc.ExitTime = GetNextCell(cells, c);
                }
                else if (cell.Contains("نوع السيار") || cell.Contains("نوع السيارة"))
                {
                    doc.CarModel = GetNextCell(cells, c);
                }
                else if (cell.Contains("اللون"))
                {
                    doc.CarColor = GetNextCell(cells, c);
                }
                else if (cell.Contains("ملحوظة") || cell.Contains("ملحوظه") || cell.Contains("ملاحظات"))
                {
                    doc.Notes = GetNextCell(cells, c);
                }
            }

            // Section switches
            if (rowText.Contains("قطع الغيار"))
            {
                currentSection = "spare_parts";
                continue;
            }
            else if (rowText.Contains("الزيوت") || rowText.Contains("شحوم"))
            {
                currentSection = "oils";
                continue;
            }
            else if (rowText.Contains("المصنعيات"))
            {
                currentSection = "labor";
                continue;
            }
            else if (rowText.Contains("أعمال خارجيه") || rowText.Contains("أعمال خارجية"))
            {
                currentSection = "external_work";
                continue;
            }

            // Section end / Subtotal triggers
            if (rowText.Contains("أجمالى قطع الغيار") || rowText.Contains("إجمالي قطع الغيار"))
            {
                currentSection = "";
                continue;
            }
            else if (rowText.Contains("أجمالى الزيوت") || rowText.Contains("إجمالي الزيوت"))
            {
                currentSection = "";
                continue;
            }
            else if (rowText.Contains("أجمالى المصنعيات") || rowText.Contains("إجمالي المصنعيات"))
            {
                currentSection = "";
                continue;
            }
            else if (rowText.Contains("أجمالى الأعمال الخارجيه") || rowText.Contains("إجمالي الأعمال الخارجية") || rowText.Contains("أجمالى الاعمال الخارجيه"))
            {
                currentSection = "";
                continue;
            }

            // Grand Totals checks
            if (rowText.Contains("الأجمالى العام") || rowText.Contains("الإجمالي العام") || rowText.Contains("الاجمالى العام"))
            {
                var nums = ExtractNumericCells(cells.Where(c => !c.Contains("إجمالي") && !c.Contains("أجمالى") && !c.Contains("العام")).ToList());
                if (nums.Any()) doc.SubTotal = nums.Last();
                continue;
            }
            if (rowText.Contains("ضرائب") || rowText.Contains("ضريبة") || rowText.Contains("14%"))
            {
                var nums = ExtractNumericCells(cells.Where(c => !c.Contains("ضرائب") && !c.Contains("ضريبة") && !c.Contains("مبيعات") && !c.Contains("%")).ToList());
                if (nums.Any())
                {
                    doc.Tax = Math.Round(nums.Last(), 2);
                    doc.IsCompany = true;
                }
                continue;
            }
            if (rowText.Contains("الصافى") || rowText.Contains("الصافي"))
            {
                var nums = ExtractNumericCells(cells.Where(c => !c.Contains("صافي") && !c.Contains("صافى")).ToList());
                if (nums.Any()) doc.NetTotal = nums.Last();
                continue;
            }

            // Skip table column headers
            if (rowText.Contains("صنف") || rowText.Contains("الأعمال") || rowText.Contains("الكميه") || rowText.Contains("العدد"))
            {
                continue;
            }

            // Parse line items according to active section
            if (currentSection == "spare_parts")
            {
                var item = ParseItemRow(cells);
                if (item != null) doc.SpareParts.Add(item);
            }
            else if (currentSection == "oils")
            {
                var item = ParseItemRow(cells);
                if (item != null) doc.Oils.Add(item);
            }
            else if (currentSection == "labor")
            {
                var item = ParseServiceRow(cells);
                if (item != null) doc.LaborServices.Add(item);
            }
            else if (currentSection == "external_work")
            {
                var item = ParseServiceRow(cells);
                if (item != null) doc.ExternalWork.Add(item);
            }
        }

        // Auto-detect company
        if (!doc.IsCompany && !string.IsNullOrWhiteSpace(doc.ClientName))
        {
            string norm = doc.ClientName.ToLowerInvariant();
            if (norm.Contains("شرك") || norm.Contains("مؤسس") || norm.Contains("سياح") || norm.Contains("مقاول") || norm.Contains("تجارة") || norm.Contains("توكيل") || norm.Contains("نقل"))
            {
                doc.IsCompany = true;
            }
        }

        // Calculate missing subtotals/totals
        if (doc.SubTotal == 0)
        {
            doc.SubTotal = doc.SpareParts.Sum(p => p.TotalPrice)
                         + doc.Oils.Sum(p => p.TotalPrice)
                         + doc.LaborServices.Sum(s => s.TotalPrice)
                         + doc.ExternalWork.Sum(s => s.TotalPrice);
        }

        if (doc.IsCompany && doc.Tax == 0 && doc.SubTotal > 0)
        {
            doc.Tax = Math.Round(doc.SubTotal * 0.14m, 2);
        }

        if (doc.NetTotal == 0)
        {
            doc.NetTotal = doc.SubTotal + doc.Tax;
        }

        return doc;
    }

    private static readonly string[] FieldLabelKeywords = new[]
    {
        "رقم", "كود", "أسم", "اسم", "تاريخ", "نوع", "ساعة", "ساعه", "قراءة", "اللون", "ملحوظة", "ملحوظه", "ملاحظات", "الصافي", "الصافى", "ضرائب", "أجمالى", "إجمالي"
    };

    private static string GetNextCell(List<string> cells, int index)
    {
        for (int i = index + 1; i < cells.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(cells[i]))
            {
                string val = cells[i].Trim();
                if (FieldLabelKeywords.Any(k => val.StartsWith(k, StringComparison.OrdinalIgnoreCase)))
                    return string.Empty;
                return val;
            }
        }
        return string.Empty;
    }

    private static List<List<string>> ReadBiff8ExcelRows(byte[] bytes)
    {
        var grid = new Dictionary<(int r, int c), string>();
        if (bytes == null || bytes.Length < 512) return new List<List<string>>();

        try
        {
            int secSize = 512;
            int firstDirSector = BitConverter.ToInt32(bytes, 48);
            var msat = new List<int>();
            for (int i = 76; i < 512; i += 4)
            {
                int s = BitConverter.ToInt32(bytes, i);
                if (s >= 0) msat.Add(s);
            }

            var fat = new List<int>();
            foreach (var sec in msat)
            {
                int offset = (sec + 1) * secSize;
                if (offset + secSize > bytes.Length) break;
                for (int j = 0; j < secSize; j += 4)
                {
                    fat.Add(BitConverter.ToInt32(bytes, offset + j));
                }
            }

            int dirSec = firstDirSector;
            int wbStreamSec = -1;
            int wbSize = 0;

            while (dirSec >= 0 && dirSec < fat.Count)
            {
                int dirOffset = (dirSec + 1) * secSize;
                if (dirOffset + secSize > bytes.Length) break;

                for (int e = 0; e < 4; e++)
                {
                    int entryOffset = dirOffset + (e * 128);
                    short nameLen = BitConverter.ToInt16(bytes, entryOffset + 64);
                    if (nameLen > 0)
                    {
                        int maxChars = Math.Min((nameLen - 2) / 2, 32);
                        string entryName = System.Text.Encoding.Unicode.GetString(bytes, entryOffset, maxChars * 2);
                        if (entryName.Equals("Workbook", StringComparison.OrdinalIgnoreCase) ||
                            entryName.Equals("Book", StringComparison.OrdinalIgnoreCase))
                        {
                            wbStreamSec = BitConverter.ToInt32(bytes, entryOffset + 116);
                            wbSize = BitConverter.ToInt32(bytes, entryOffset + 120);
                            break;
                        }
                    }
                }
                if (wbStreamSec >= 0) break;
                dirSec = fat[dirSec];
            }

            if (wbStreamSec < 0 || wbSize <= 0) return new List<List<string>>();

            using var wbMs = new MemoryStream();
            int curSec = wbStreamSec;
            int remaining = wbSize;
            while (curSec >= 0 && curSec < fat.Count && remaining > 0)
            {
                int readLen = Math.Min(secSize, remaining);
                int offset = (curSec + 1) * secSize;
                if (offset + readLen > bytes.Length) break;
                wbMs.Write(bytes, offset, readLen);
                remaining -= readLen;
                curSec = fat[curSec];
            }
            byte[] wbBytes = wbMs.ToArray();

            // 1. SST
            var sst = new List<string>();
            int pos = 0;
            while (pos < wbBytes.Length - 4)
            {
                ushort recType = BitConverter.ToUInt16(wbBytes, pos);
                ushort recLen = BitConverter.ToUInt16(wbBytes, pos + 2);
                int recData = pos + 4;
                if (recType == 0x00FC && recData + 8 <= wbBytes.Length)
                {
                    int uniqueStrings = BitConverter.ToInt32(wbBytes, recData + 4);
                    int p = recData + 8;
                    for (int s = 0; s < uniqueStrings && p < wbBytes.Length; s++)
                    {
                        if (p + 3 > wbBytes.Length) break;
                        ushort cch = BitConverter.ToUInt16(wbBytes, p);
                        byte flags = wbBytes[p + 2];
                        p += 3;
                        bool isUnicode = (flags & 1) != 0;
                        if ((flags & 8) != 0) p += 2;
                        if ((flags & 4) != 0) p += 4;
                        int byteCount = isUnicode ? cch * 2 : cch;
                        if (p + byteCount <= wbBytes.Length)
                        {
                            string str = isUnicode
                                ? System.Text.Encoding.Unicode.GetString(wbBytes, p, byteCount)
                                : System.Text.Encoding.Default.GetString(wbBytes, p, byteCount);
                            sst.Add(str);
                            p += byteCount;
                        }
                    }
                }
                pos += 4 + recLen;
            }

            // 2. Cells
            pos = 0;
            while (pos < wbBytes.Length - 4)
            {
                ushort recType = BitConverter.ToUInt16(wbBytes, pos);
                ushort recLen = BitConverter.ToUInt16(wbBytes, pos + 2);
                int recData = pos + 4;

                if (recType == 0x00FD && recData + 10 <= wbBytes.Length)
                {
                    ushort r = BitConverter.ToUInt16(wbBytes, recData);
                    ushort c = BitConverter.ToUInt16(wbBytes, recData + 2);
                    int sstIdx = BitConverter.ToInt32(wbBytes, recData + 6);
                    if (sstIdx >= 0 && sstIdx < sst.Count)
                        grid[(r, c)] = sst[sstIdx];
                }
                else if (recType == 0x0203 && recData + 14 <= wbBytes.Length)
                {
                    ushort r = BitConverter.ToUInt16(wbBytes, recData);
                    ushort c = BitConverter.ToUInt16(wbBytes, recData + 2);
                    double num = BitConverter.ToDouble(wbBytes, recData + 6);
                    grid[(r, c)] = num.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                else if (recType == 0x027E && recData + 10 <= wbBytes.Length)
                {
                    ushort r = BitConverter.ToUInt16(wbBytes, recData);
                    ushort c = BitConverter.ToUInt16(wbBytes, recData + 2);
                    int rk = BitConverter.ToInt32(wbBytes, recData + 6);
                    grid[(r, c)] = DecodeRk(rk).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                else if (recType == 0x00BD && recData + 6 <= wbBytes.Length)
                {
                    ushort r = BitConverter.ToUInt16(wbBytes, recData);
                    ushort firstCol = BitConverter.ToUInt16(wbBytes, recData + 2);
                    ushort lastCol = BitConverter.ToUInt16(wbBytes, recData + recLen - 2);
                    int p = recData + 4;
                    for (int col = firstCol; col <= lastCol && p + 6 <= recData + recLen; col++)
                    {
                        int rk = BitConverter.ToInt32(wbBytes, p + 2);
                        grid[(r, col)] = DecodeRk(rk).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        p += 6;
                    }
                }
                else if (recType == 0x0006 && recData + 14 <= wbBytes.Length)
                {
                    ushort r = BitConverter.ToUInt16(wbBytes, recData);
                    ushort c = BitConverter.ToUInt16(wbBytes, recData + 2);
                    byte byte6 = wbBytes[recData + 12];
                    byte byte7 = wbBytes[recData + 13];
                    if (!(byte6 == 0xFF && byte7 == 0xFF))
                    {
                        double num = BitConverter.ToDouble(wbBytes, recData + 6);
                        grid[(r, c)] = num.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                else if (recType == 0x0204 && recData + 8 <= wbBytes.Length)
                {
                    ushort r = BitConverter.ToUInt16(wbBytes, recData);
                    ushort c = BitConverter.ToUInt16(wbBytes, recData + 2);
                    ushort strLen = BitConverter.ToUInt16(wbBytes, recData + 6);
                    if (recData + 8 + strLen <= wbBytes.Length)
                    {
                        string str = System.Text.Encoding.Default.GetString(wbBytes, recData + 8, strLen);
                        grid[(r, c)] = str;
                    }
                }

                pos += 4 + recLen;
            }
        }
        catch
        {
            // fallback gracefully
        }

        if (!grid.Any()) return new List<List<string>>();

        int maxR = grid.Keys.Max(k => k.r);
        int maxC = grid.Keys.Max(k => k.c);
        var resultRows = new List<List<string>>();

        for (int r = 0; r <= maxR; r++)
        {
            var rowList = new List<string>();
            for (int c = 0; c <= Math.Min(maxC, 30); c++)
            {
                rowList.Add(grid.TryGetValue((r, c), out var val) ? val : "");
            }
            resultRows.Add(rowList);
        }

        return resultRows;
    }

    private static double DecodeRk(int rk)
    {
        bool is100 = (rk & 1) != 0;
        bool isInt = (rk & 2) != 0;
        double val;
        if (isInt)
        {
            val = rk >> 2;
        }
        else
        {
            long raw = ((long)(rk & ~3)) << 32;
            val = BitConverter.Int64BitsToDouble(raw);
        }
        if (is100) val /= 100.0;
        return val;
    }

    private static string CleanNum(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0";
        var norm = ArabicNormalizer.Normalize(raw).Trim();
        var chars = norm.Where(c => char.IsDigit(c) || c == '.').ToArray();
        return new string(chars);
    }

    private static List<decimal> ExtractNumericCells(List<string> cells)
    {
        var list = new List<decimal>();
        foreach (var c in cells)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            string clean = CleanNum(c);
            if (decimal.TryParse(clean, out var val) && val > 0)
            {
                list.Add(val);
            }
        }
        return list;
    }

    private static ParsedInvoiceItem? ParseItemRow(List<string> cells)
    {
        var nonEmpties = cells.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        if (nonEmpties.Count == 0) return null;

        string name = "";
        var nums = new List<decimal>();

        foreach (var cell in nonEmpties)
        {
            string clean = CleanNum(cell);
            if (decimal.TryParse(clean, out var nVal) && clean.Length > 0 && char.IsDigit(clean[0]))
            {
                nums.Add(nVal);
            }
            else if (string.IsNullOrEmpty(name) && !cell.Contains("صنف") && !cell.Contains("سعر") && !cell.Contains("كمية"))
            {
                name = cell.Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(name) || name == "0" || name == "0.0") return null;

        decimal qty = 1;
        decimal price = 0;
        decimal total = 0;

        if (nums.Count >= 3)
        {
            qty = nums[0];
            price = nums[1];
            total = nums[2];
        }
        else if (nums.Count == 2)
        {
            qty = nums[0];
            price = nums[1];
            total = qty * price;
        }
        else if (nums.Count == 1)
        {
            total = nums[0];
            price = total;
            qty = 1;
        }

        if (total == 0 && price == 0) return null;

        return new ParsedInvoiceItem
        {
            Name = name,
            Quantity = qty,
            UnitPrice = price,
            TotalPrice = total > 0 ? total : (qty * price)
        };
    }

    private static ParsedInvoiceItem? ParseServiceRow(List<string> cells)
    {
        var nonEmpties = cells.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        if (nonEmpties.Count == 0) return null;

        string name = "";
        decimal price = 0;

        foreach (var cell in nonEmpties)
        {
            string clean = CleanNum(cell);
            if (decimal.TryParse(clean, out var nVal) && clean.Length > 0 && char.IsDigit(clean[0]))
            {
                price = nVal;
            }
            else if (string.IsNullOrEmpty(name) && !cell.Contains("الأعمال") && !cell.Contains("سعر") && !cell.Contains("إجمالي") && !cell.Contains("أجمالى"))
            {
                name = cell.Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(name) || name == "0" || name == "0.0") return null;

        return new ParsedInvoiceItem
        {
            Name = name,
            Quantity = 1,
            UnitPrice = price,
            TotalPrice = price
        };
    }

    private static DateTime? ParseFlexibleDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string clean = ArabicNormalizer.Normalize(text).Trim();

        // Check Excel OADate serial (e.g. 46082 or 46082.0)
        if (double.TryParse(clean, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double serial) && serial > 20000 && serial < 70000)
        {
            try
            {
                return DateTime.SpecifyKind(DateTime.FromOADate(serial), DateTimeKind.Utc);
            }
            catch { }
        }

        string[] formats = new[]
        {
            "d-M-yyyy", "dd-MM-yyyy", "d/M/yyyy", "dd/MM/yyyy",
            "yyyy-MM-dd", "yyyy/MM/dd", "d-M-yy", "d/M/yy"
        };

        if (DateTime.TryParseExact(clean, formats, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt))
        {
            return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        }

        if (DateTime.TryParse(clean, out var generalDt))
        {
            return DateTime.SpecifyKind(generalDt, DateTimeKind.Utc);
        }

        return null;
    }

    #endregion
}
