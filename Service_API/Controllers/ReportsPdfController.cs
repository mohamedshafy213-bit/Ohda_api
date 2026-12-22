using Contracts.Interfaces.Services;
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
public class ReportsPdfController : ControllerBase
{
    private readonly RepositoryContext _context;
    private readonly PdfRenderService _pdf;
    private readonly IBranchClock _clock;

    public ReportsPdfController(RepositoryContext context, PdfRenderService pdf, IBranchClock? clock = null)
    {
        _context = context;
        _pdf = pdf;
        _clock = clock ?? new BranchClock(context);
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

    private async Task<Entities.Models.Tables.Branch> GetBranchAsync(int branchId)
    {
        return await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId)
            ?? new Entities.Models.Tables.Branch { Id = branchId, Name = "الصالون", Currency = "EGP" };
    }

    // Imported/old job cards have BookingId = 0 (no booking). The JobCard -> Booking
    // relation is configured as required, so Include() becomes an INNER JOIN and hides
    // those job cards entirely (404 when printing). Load the booking separately instead.
    private async Task LoadBookingWithTechnicianAsync(JobCard jc)
    {
        if (jc.BookingId <= 0 || jc.Booking != null) return;
        jc.Booking = await _context.Bookings.AsNoTracking()
            .Include(b => b.Technician)
            .FirstOrDefaultAsync(b => b.Id == jc.BookingId);
    }

    private FileContentResult PdfFile(byte[] bytes, string fileName) =>
        File(bytes, "application/pdf", fileName);

    [HttpGet("jobcard/{id:int}")]
    public async Task<IActionResult> JobCardPdf(int id, [FromQuery] string? paperSize = null, [FromQuery] string? invoiceType = null)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var jc = await _context.JobCards
            .Include(j => j.Client)
            .Include(j => j.Vehicle)
            .Include(j => j.Services.Where(s => !s.IsDeleted))
            .Include(j => j.Products.Where(p => !p.IsDeleted))
            .FirstOrDefaultAsync(j => j.Id == id && j.BranchId == branchId && !j.IsDeleted);
        if (jc == null) return NotFound();
        await LoadBookingWithTechnicianAsync(jc);

        string curr = branch.Currency ?? "EGP";

        var metaPairs = new List<KeyValuePair<string, string>>
        {
            new("العميل", !string.IsNullOrWhiteSpace(jc.CustomerName) ? jc.CustomerName : (jc.Client?.Name ?? "—")),
            new("الهاتف", !string.IsNullOrWhiteSpace(jc.CustomerPhone) ? jc.CustomerPhone : (jc.Client?.Phone ?? "—")),
            new("الحلاق / المختص", jc.Booking?.Technician?.Name ?? "—"),
            new("رقم الفاتورة", jc.JobNumber),
            new("التاريخ والوقت", (await _clock.ToLocalAsync(jc.BranchId, jc.InsertDate ?? _clock.UtcNow)).ToString("yyyy-MM-dd HH:mm")),
            new("حالة الفاتورة", jc.RemainingBalance <= 0 ? "مدفوعة بالكامل" : $"متبقي {jc.RemainingBalance:0.00}")
        };

        var rows = new List<List<string>>();
        bool hasExternal = false;

        foreach (var s in jc.Services)
        {
            bool isExt = s.Category == "أعمال خارجية" || s.ServiceName.Contains("خارج") || (s.Notes?.Contains("خارج") ?? false);
            if (isExt) hasExternal = true;
            string type = isExt ? "أعمال خارجية" : "خدمة";
            string desc = string.IsNullOrWhiteSpace(s.Notes) ? s.ServiceName : $"{s.ServiceName} - {s.Notes}";
            rows.Add(new List<string> { type, desc, "1", s.Price.ToString("0.00"), s.Price.ToString("0.00") });
        }

        // Ensure default "أعمال خارجية" row always appears in the invoice as requested

        foreach (var p in jc.Products)
        {
            string pName = p.ProductName ?? "";
            bool isOil = pName.Contains("زيت") || pName.Contains("زيوت") || pName.Contains("شحم") || pName.Contains("شحوم") || pName.ToLower().Contains("oil");
            string type = "منتج";
            rows.Add(new List<string> { type, p.ProductName, p.Quantity.ToString("0.##"), p.UnitPrice.ToString("0.00"), (p.Quantity * p.UnitPrice).ToString("0.00") });
        }

        var totals = new List<KeyValuePair<string, string>>
        {
            new("المجموع الفرعي", $"{jc.SubTotal:0.00} {curr}")
        };

        if (jc.Discount > 0)
        {
            totals.Add(new("الخصم", $"{jc.Discount:0.00} {curr}"));
        }

        if (jc.Tax > 0)
        {
            totals.Add(new("ضرائب مبيعات (14%)", $"{jc.Tax:0.00} {curr}"));
        }

        totals.Add(new(jc.Tax > 0 ? "الصافي المستحق" : "الإجمالي المستحق", $"{jc.TotalAmount:0.00} {curr}"));
        totals.Add(new("المدفوع", $"{jc.PaidAmount:0.00} {curr}"));
        totals.Add(new("المتبقي", $"{jc.RemainingBalance:0.00} {curr}"));

        var profile = InvoiceProfile.Resolve(branch, invoiceType);
        var model = new PdfDocumentModel
        {
            Profile = profile,
            DocTitle = profile.Title ?? branch.InvoiceTitle ?? "فاتورة صيانة وأمر شغل",
            DocNumber = jc.JobNumber,
            DocDate = (await _clock.ToLocalAsync(branch.Id, jc.InsertDate ?? _clock.UtcNow)).ToString("yyyy-MM-dd HH:mm"),
            PaperSize = paperSize,
            QrToken = jc.DocumentToken,
            ShowCarBlock = branch.ShowCarDetails,
            ShowMechanicBlock = branch.ShowMechanic,
            MetaPairs = metaPairs,
            Columns = new()
            {
                new() { Header = "النوع", Align = "right" },
                new() { Header = "البند / البيان", Align = "right" },
                new() { Header = "الكمية", Align = "center" },
                new() { Header = "السعر", Align = "center" },
                new() { Header = "الإجمالي", Align = "left" }
            },
            Rows = rows,
            Totals = totals,
            Notes = jc.Notes
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"JobCard_{jc.JobNumber}.pdf");
    }

    [AllowAnonymous]
    [HttpGet("public/jobcard/{token}")]
    public async Task<IActionResult> PublicJobCardPdf([FromRoute] string token, [FromQuery] string? paperSize = null, [FromQuery] string? invoiceType = null)
    {
        if (string.IsNullOrWhiteSpace(token)) return NotFound();

        var jc = await _context.JobCards
            .AsNoTracking()
            .Include(j => j.Client)
            .Include(j => j.Vehicle)
            .Include(j => j.Services.Where(s => !s.IsDeleted))
            .Include(j => j.Products.Where(p => !p.IsDeleted))
            .FirstOrDefaultAsync(j => j.DocumentToken == token && !j.IsDeleted);

        if (jc == null) return NotFound("رابط الفاتورة غير صحيح أو غير متوفر.");
        await LoadBookingWithTechnicianAsync(jc);

        var branch = await GetBranchAsync(jc.BranchId);
        string curr = branch.Currency ?? "EGP";

        var metaPairs = new List<KeyValuePair<string, string>>
        {
            new("العميل", !string.IsNullOrWhiteSpace(jc.CustomerName) ? jc.CustomerName : (jc.Client?.Name ?? "عميل كريم")),
            new("الهاتف", !string.IsNullOrWhiteSpace(jc.CustomerPhone) ? jc.CustomerPhone : (jc.Client?.Phone ?? "—")),
            new("الحلاق / المختص", jc.Booking?.Technician?.Name ?? "—"),
            new("رقم الفاتورة", jc.JobNumber),
            new("التاريخ والوقت", (await _clock.ToLocalAsync(jc.BranchId, jc.InsertDate ?? _clock.UtcNow)).ToString("yyyy-MM-dd HH:mm")),
            new("حالة الفاتورة", jc.RemainingBalance <= 0 ? "مدفوعة بالكامل" : $"متبقي {jc.RemainingBalance:0.00}")
        };

        var rows = new List<List<string>>();
        bool hasExternal = false;

        foreach (var s in jc.Services)
        {
            bool isExt = s.Category == "أعمال خارجية" || s.ServiceName.Contains("خارج") || (s.Notes?.Contains("خارج") ?? false);
            if (isExt) hasExternal = true;
            string type = isExt ? "أعمال خارجية" : "خدمة";
            string desc = string.IsNullOrWhiteSpace(s.Notes) ? s.ServiceName : $"{s.ServiceName} - {s.Notes}";
            rows.Add(new List<string> { type, desc, "1", s.Price.ToString("0.00"), s.Price.ToString("0.00") });
        }


        foreach (var p in jc.Products)
        {
            string pName = p.ProductName ?? "";
            bool isOil = pName.Contains("زيت") || pName.Contains("زيوت") || pName.Contains("شحم") || pName.Contains("شحوم") || pName.ToLower().Contains("oil");
            string type = "منتج";
            rows.Add(new List<string> { type, p.ProductName, p.Quantity.ToString("0.##"), p.UnitPrice.ToString("0.00"), (p.Quantity * p.UnitPrice).ToString("0.00") });
        }

        var publicTotals = new List<KeyValuePair<string, string>>
        {
            new("المجموع الفرعي", $"{jc.SubTotal:0.00} {curr}")
        };

        if (jc.Discount > 0)
        {
            publicTotals.Add(new("الخصم", $"{jc.Discount:0.00} {curr}"));
        }

        if (jc.Tax > 0)
        {
            publicTotals.Add(new("ضرائب مبيعات (14%)", $"{jc.Tax:0.00} {curr}"));
        }

        publicTotals.Add(new(jc.Tax > 0 ? "الصافي المستحق" : "الإجمالي المستحق", $"{jc.TotalAmount:0.00} {curr}"));
        publicTotals.Add(new("المدفوع", $"{jc.PaidAmount:0.00} {curr}"));
        publicTotals.Add(new("المتبقي", $"{jc.RemainingBalance:0.00} {curr}"));

        var profile = InvoiceProfile.Resolve(branch, invoiceType);
        var model = new PdfDocumentModel
        {
            Profile = profile,
            DocTitle = profile.Title ?? branch.InvoiceTitle ?? "فاتورة صيانة وأمر شغل",
            DocNumber = jc.JobNumber,
            DocDate = (await _clock.ToLocalAsync(branch.Id, jc.ClosedDate ?? jc.InsertDate ?? _clock.UtcNow)).ToString("yyyy-MM-dd HH:mm"),
            PaperSize = paperSize ?? branch.DefaultPaperSize ?? "A4",
            QrToken = jc.DocumentToken,
            ShowCarBlock = branch.ShowCarDetails,
            ShowMechanicBlock = branch.ShowMechanic,
            MetaPairs = metaPairs,
            Columns = new()
            {
                new() { Header = "النوع", Align = "right" },
                new() { Header = "البند / البيان", Align = "right" },
                new() { Header = "الكمية", Align = "center" },
                new() { Header = "السعر", Align = "center" },
                new() { Header = "الإجمالي", Align = "left" }
            },
            Rows = rows,
            Totals = publicTotals,
            Notes = jc.Notes
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"Invoice_{jc.JobNumber}.pdf");
    }

    [HttpGet("pos/{id:int}")]
    public async Task<IActionResult> PosReceiptPdf(int id, [FromQuery] string? paperSize = "Thermal80mm", [FromQuery] string? invoiceType = null)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var inv = await _context.PosInvoices
            .Include(i => i.Client)
            .Include(i => i.Items).ThenInclude(it => it.Product)
            .FirstOrDefaultAsync(i => i.Id == id && i.BranchId == branchId && !i.IsDeleted);
        if (inv == null) return NotFound();

        string curr = branch.Currency ?? "EGP";
        var profile = InvoiceProfile.Resolve(branch, invoiceType);
        var model = new PdfDocumentModel
        {
            Profile = profile,
            DocTitle = string.IsNullOrWhiteSpace(invoiceType) ? "إيصال مبيعات نقطة البيع (POS)" : (profile.Title ?? "إيصال مبيعات نقطة البيع (POS)"),
            DocNumber = inv.InvoiceNumber,
            DocDate = (await _clock.ToLocalAsync(branch.Id, inv.InvoiceDate)).ToString("yyyy-MM-dd HH:mm"),
            PaperSize = paperSize ?? "A4",
            QrToken = inv.DocumentToken,
            ShowCarBlock = false,
            ShowMechanicBlock = false,
            MetaPairs = new()
            {
                new("العميل", inv.Client?.Name ?? "عميل نقدي"),
                new("الهاتف", inv.Client?.Phone ?? "—"),
                new("الكاشير", inv.CreatedByUserName ?? "—")
            },
            Columns = new()
            {
                new() { Header = "الصنف", Align = "right" },
                new() { Header = "ك", Align = "center" },
                new() { Header = "السعر", Align = "center" },
                new() { Header = "الإجمالي", Align = "left" }
            },
            Rows = inv.Items.Select(i => new List<string>
            {
                i.Product?.Name ?? i.UnitName,
                i.Quantity.ToString("0.##"),
                i.UnitPrice.ToString("0.00"),
                i.TotalPrice.ToString("0.00")
            }).ToList(),
            Totals = new()
            {
                new("المجموع", $"{inv.TotalAmount:0.00} {curr}"),
                new("الخصم", $"{inv.DiscountAmount:0.00} {curr}"),
                new("الإجمالي", $"{inv.NetAmount:0.00} {curr}"),
                new("المدفوع", $"{inv.PaidAmount:0.00} {curr}"),
                new("المتبقي", $"{Math.Max(0, inv.NetAmount - inv.PaidAmount):0.00} {curr}")
            }
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"POS_{inv.InvoiceNumber}.pdf");
    }

    [HttpGet("return/{id:int}")]
    public async Task<IActionResult> ReturnCreditNotePdf(int id, [FromQuery] string? paperSize = null)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var ret = await _context.ProductReturns
            .Include(r => r.Client)
            .Include(r => r.Supplier)
            .Include(r => r.OriginalJobCard)
            .Include(r => r.OriginalPosInvoice)
            .Include(r => r.OriginalPurchase)
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.Id == id && r.BranchId == branchId && !r.IsDeleted);
        if (ret == null) return NotFound();

        string curr = branch.Currency ?? "EGP";
        var model = new PdfDocumentModel
        {
            DocTitle = ret.ReturnType == ProductReturnType.ClientReturn ? "إشعار دائن / مرتجع عميل" : "إشعار مرتجع مورد",
            DocNumber = ret.ReturnNumber,
            DocDate = (await _clock.ToLocalAsync(branch.Id, ret.ReturnDate)).ToString("yyyy-MM-dd HH:mm"),
            PaperSize = paperSize,
            QrToken = ret.DocumentToken,
            MetaPairs = new()
            {
                new(ret.ReturnType == ProductReturnType.ClientReturn ? "العميل" : "المورد", ret.Client?.Name ?? ret.Supplier?.CompanyName ?? "—"),
                new("الفاتورة الأصلية", ret.OriginalJobCard?.JobNumber ?? ret.OriginalPosInvoice?.InvoiceNumber ?? ret.OriginalPurchase?.InvoiceNumber ?? "—"),
                new("السبب", ret.Reason ?? "—")
            },
            Columns = new()
            {
                new() { Header = "النوع", Align = "right" },
                new() { Header = "البيان", Align = "right" },
                new() { Header = "الكمية", Align = "center" },
                new() { Header = "سعر الوحدة", Align = "center" },
                new() { Header = "القيمة", Align = "left" }
            },
            Rows = ret.Items.Select(i => new List<string>
            {
                i.LineType == ReturnLineType.Service ? "خدمة" : (!i.RestockToInventory ? "صنف تالف" : "صنف مسترد"),
                !string.IsNullOrWhiteSpace(i.Description) ? i.Description : "—",
                i.Quantity.ToString("0.##"),
                i.UnitPrice.ToString("0.00"),
                i.TotalPrice.ToString("0.00")
            }).ToList(),
            Totals = new()
            {
                new("إجمالي المرتجع", $"{ret.TotalAmount:0.00} {curr}"),
                new("خُصم من المديونية", $"{ret.UnpaidBalanceApplied:0.00} {curr}"),
                new("رُدّ فعلياً", $"{ret.CashOrBalanceRefunded:0.00} {curr}")
            }
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"Return_{ret.ReturnNumber}.pdf");
    }

    [HttpGet("purchase/{id:int}")]
    public async Task<IActionResult> PurchasePdf(int id)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var pur = await _context.Purchases
            .Include(p => p.Supplier)
            .Include(p => p.Items).ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(p => p.Id == id && p.BranchId == branchId && !p.IsDeleted);
        if (pur == null) return NotFound();

        string curr = branch.Currency ?? "EGP";
        var model = new PdfDocumentModel
        {
            DocTitle = pur.IsDraft ? "مسودة فاتورة شراء" : "فاتورة شراء وتوريد مخزون",
            DocNumber = pur.InvoiceNumber,
            DocDate = pur.PurchaseDate.ToString("yyyy-MM-dd"),
            MetaPairs = new()
            {
                new("المورد", pur.Supplier?.CompanyName ?? "—"),
                new("فاتورة المورد", pur.SupplierInvoiceNumber ?? "—"),
                new("الحالة", pur.IsDraft ? "مسودة" : "مُرحّلة")
            },
            Columns = new()
            {
                new() { Header = "الصنف", Align = "right" },
                new() { Header = "الكمية", Align = "center" },
                new() { Header = "الوحدة", Align = "center" },
                new() { Header = "تكلفة الوحدة", Align = "center" },
                new() { Header = "الإجمالي", Align = "left" }
            },
            Rows = pur.Items.Select(i => new List<string>
            {
                i.Product?.Name ?? "—",
                i.Quantity.ToString("0.##"),
                i.PurchaseUnit ?? i.Product?.Unit ?? "قطعة",
                i.UnitCost.ToString("0.00"),
                i.TotalCost.ToString("0.00")
            }).ToList(),
            Totals = new()
            {
                new("إجمالي الفاتورة", $"{pur.TotalAmount:0.00} {curr}"),
                new("المدفوع", $"{pur.PaidAmount:0.00} {curr}"),
                new("المتبقي للمورد", $"{pur.RemainingBalance:0.00} {curr}")
            },
            Notes = pur.Notes
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"Purchase_{pur.InvoiceNumber}.pdf");
    }

    [HttpGet("estimate/{id:int}")]
    public async Task<IActionResult> EstimatePdf(int id)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var est = await _context.Estimates
            .Include(e => e.Client)
            .Include(e => e.Vehicle)
            .Include(e => e.Services.Where(s => !s.IsDeleted))
            .Include(e => e.Products.Where(p => !p.IsDeleted))
            .FirstOrDefaultAsync(e => e.Id == id && e.BranchId == branchId && !e.IsDeleted);
        if (est == null) return NotFound();

        string curr = branch.Currency ?? "EGP";
        var model = new PdfDocumentModel
        {
            DocTitle = "عرض سعر / مقايسة صيانة",
            DocNumber = est.EstimateNumber,
            DocDate = est.InsertDate?.ToString("yyyy-MM-dd") ?? _clock.UtcNow.ToString("yyyy-MM-dd"),
            MetaPairs = new()
            {
                new("العميل", est.Client?.Name ?? "—"),
                new("السيارة", est.Vehicle != null ? $"{est.Vehicle.Brand} {est.Vehicle.Model}" : "—"),
                new("اللوحة", est.Vehicle?.PlateNumber ?? "—")
            },
            Columns = new()
            {
                new() { Header = "النوع", Align = "right" },
                new() { Header = "البند", Align = "right" },
                new() { Header = "الكمية", Align = "center" },
                new() { Header = "السعر", Align = "center" },
                new() { Header = "الإجمالي", Align = "left" }
            },
            Rows = est.Services.Select(s => new List<string> { "خدمة", s.ServiceName, "1", s.Price.ToString("0.00"), s.Price.ToString("0.00") })
                .Concat(est.Products.Select(p => new List<string> { "قطعة", p.ProductName, p.Quantity.ToString("0.##"), p.UnitPrice.ToString("0.00"), (p.Quantity * p.UnitPrice).ToString("0.00") }))
                .ToList(),
            Totals = new() { new("إجمالي عرض السعر", $"{est.TotalAmount:0.00} {curr}") },
            Notes = est.Notes
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"Estimate_{est.EstimateNumber}.pdf");
    }

    [HttpGet("cash-closing/{id:int}")]
    public async Task<IActionResult> CashClosingPdf(int id, [FromQuery] string? paperSize = "A4")
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var dc = await _context.DailyClosings.Include(c => c.Account).FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);
        if (dc == null) return NotFound();

        string curr = branch.Currency ?? "EGP";

        // Older sessions stored the user id in the name fields: show the person's name instead.
        async Task<string> UserDisplayAsync(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return "—";
            if (!long.TryParse(stored, out var uid)) return stored;
            var u = await _context.Users.IgnoreQueryFilters().Where(x => x.Id == uid).Select(x => new { x.PersonName, x.Username }).FirstOrDefaultAsync();
            return u == null ? stored : (string.IsNullOrWhiteSpace(u.PersonName) ? u.Username : u.PersonName);
        }

        // Internal report: no customer thank-you / warranty footer.
        var reportProfile = InvoiceProfile.FromBranch(branch);
        reportProfile.ThankYouMessage = null;
        reportProfile.WarrantyTermsText = null;
        reportProfile.FooterText = null;

        string M(decimal v) => $"{v:0.00} {curr}";
        decimal totalDiff = dc.Difference + dc.DifferenceVisa + dc.DifferenceInstaPay;
        var model = new PdfDocumentModel
        {
            Profile = reportProfile,
            DocTitle = "تقرير إقفال اليوم (الخزينة)",
            DocNumber = $"SHIFT-{dc.Id}",
            DocDate = (await _clock.ToLocalAsync(branch.Id, dc.ClosedAt ?? dc.ClosingDate)).ToString("yyyy-MM-dd HH:mm"),
            PaperSize = paperSize ?? "A4",
            MetaPairs = new()
            {
                new("الخزينة", dc.Account?.Name ?? "درج الكاش"),
                new("يوم العمل", dc.ClosingDate.ToString("yyyy-MM-dd")),
                new("فتحها", await UserDisplayAsync(dc.OpenedByUserName)),
                new("قفلها", await UserDisplayAsync(dc.ClosedByUserName))
            },
            // One table row per payment channel, so card and InstaPay money appear next to the cash.
            Columns = new()
            {
                new() { Header = "طريقة الدفع", Align = "right" },
                new() { Header = "البداية", Align = "left" },
                new() { Header = "داخل", Align = "left" },
                new() { Header = "خارج", Align = "left" },
                new() { Header = "المتوقع", Align = "left" },
                new() { Header = "الفعلي", Align = "left" },
                new() { Header = "الفرق", Align = "left" },
            },
            Rows = new()
            {
                new() { "نقدي (كاش)", M(dc.OpeningCash), M(dc.TotalCashIn), M(dc.TotalCashOut), M(dc.ExpectedCash), M(dc.ActualCash), M(dc.Difference) },
                new() { "بطاقة / تحويل", M(dc.OpeningVisa), M(dc.TotalVisaIn), M(dc.TotalVisaOut), M(dc.ExpectedVisa), M(dc.ActualVisa), M(dc.DifferenceVisa) },
                new() { "إنستاباي / محفظة", M(dc.OpeningInstaPay), M(dc.TotalInstaPayIn), M(dc.TotalInstaPayOut), M(dc.ExpectedInstaPay), M(dc.ActualInstaPay), M(dc.DifferenceInstaPay) }
            },
            Totals = new()
            {
                new("إجمالي الداخل", M(dc.TotalCashIn + dc.TotalVisaIn + dc.TotalInstaPayIn)),
                new("إجمالي الخارج", M(dc.TotalCashOut + dc.TotalVisaOut + dc.TotalInstaPayOut)),
                new("إجمالي المتوقع", M(dc.ExpectedCash + dc.ExpectedVisa + dc.ExpectedInstaPay)),
                new("إجمالي الفعلي", M(dc.ActualCash + dc.ActualVisa + dc.ActualInstaPay)),
                new(totalDiff < 0 ? "إجمالي العجز" : totalDiff > 0 ? "إجمالي الزيادة" : "العجز / الزيادة", M(totalDiff))
            },
            Notes = dc.ClosingNotes
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"CashClosing_{dc.Id}.pdf");
    }

    [HttpGet("payslip/{id:int}")]
    public async Task<IActionResult> PayslipPdf(int id)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var item = await _context.Payrolls.Include(p => p.Employee).FirstOrDefaultAsync(p => p.Id == id && p.BranchId == branchId && !p.IsDeleted);
        if (item == null) return NotFound();

        string curr = branch.Currency ?? "EGP";
        var model = new PdfDocumentModel
        {
            DocTitle = "بيان مفردات راتب موظف (Payslip)",
            DocNumber = $"PAY-{item.Id}",
            DocDate = item.PaymentDate?.ToString("yyyy-MM-dd") ?? _clock.UtcNow.ToString("yyyy-MM-dd"),
            MetaPairs = new()
            {
                new("اسم الموظف", item.Employee?.Name ?? "—"),
                new("المسمى الوظيفي", item.Employee?.JobTitle ?? "—"),
                new("حالة الصرف", item.IsPaid ? "تم الصرف" : "مستحق")
            },
            Totals = new()
            {
                new("الراتب الأساسي", $"{item.BaseSalary:0.00} {curr}"),
                new("العمولات", $"{item.CommissionAmount:0.00} {curr}"),
                new("المكافآت", $"{item.BonusAmount:0.00} {curr}"),
                new("الخصومات والسلف", $"-{(item.DeductionsAmount + item.AdvancesAmount):0.00} {curr}"),
                new("صافي الراتب المستحق", $"{item.NetSalary:0.00} {curr}")
            },
            Notes = item.Notes
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"Payslip_{item.Id}.pdf");
    }

    [HttpGet("month-closing/{year:int}/{month:int}")]
    public async Task<IActionResult> MonthClosingPdf(int year, int month, [FromQuery] DateTime? fromDate = null, [FromQuery] DateTime? toDate = null)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var mc = await _context.MonthClosings.FirstOrDefaultAsync(m => m.BranchId == branchId && m.Year == year && m.Month == month && !m.IsDeleted);

        string curr = branch.Currency ?? "EGP";

        // The headline figures come from the same calculation as the month-closing screen and the locked month,
        // so the PDF can never disagree with them. The period is the branch's local (Cairo) month.
        var monthCalc = ActivatorUtilities.CreateInstance<MonthClosingController>(HttpContext.RequestServices);
        var summary = await monthCalc.BuildMonthSummaryAsync(branchId, month, year, fromDate, toDate);
        DateTime startDate = summary.StartDate ?? DateTime.UtcNow;
        DateTime endDate = summary.EndDate ?? DateTime.UtcNow;

        // Detail lists (same filters as the calculation: business date, no imported archives)
        var jobs = await _context.JobCards
            .Include(j => j.Products)
            .Where(j => j.BranchId == branchId && !j.IsDeleted && !j.IsHistorical && j.Status != JobCardStatus.Cancelled &&
                        ((j.BusinessDate.HasValue && j.BusinessDate.Value >= startDate && j.BusinessDate.Value <= endDate) ||
                         (!j.BusinessDate.HasValue && j.InsertDate.HasValue && j.InsertDate.Value >= startDate && j.InsertDate.Value <= endDate)))
            .OrderByDescending(j => j.BusinessDate ?? j.InsertDate)
            .ToListAsync();

        var posInvoices = await _context.PosInvoices
            .Include(p => p.Client)
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                        p.InvoiceDate >= startDate && p.InvoiceDate <= endDate)
            .OrderByDescending(p => p.InvoiceDate)
            .ToListAsync();

        var clientPayments = await _context.ClientPayments
            .Include(p => p.Client)
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.PaymentDate >= startDate && p.PaymentDate <= endDate)
            .OrderByDescending(p => p.PaymentDate)
            .ToListAsync();

        var purchases = await _context.Purchases
            .Include(p => p.Supplier)
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                        p.PurchaseDate >= startDate && p.PurchaseDate <= endDate)
            .OrderByDescending(p => p.PurchaseDate)
            .ToListAsync();

        var expenses = await _context.Expenses
            .Where(e => e.BranchId == branchId && !e.IsDeleted &&
                        e.ExpenseDate >= startDate && e.ExpenseDate <= endDate)
            .OrderByDescending(e => e.ExpenseDate)
            .ToListAsync();

        var returns = await _context.ProductReturns
            .Include(r => r.Supplier)
            .Include(r => r.Client)
            .Where(r => r.BranchId == branchId && !r.IsDeleted &&
                        r.ReturnDate >= startDate && r.ReturnDate <= endDate)
            .OrderByDescending(r => r.ReturnDate)
            .ToListAsync();

        var damages = await _context.DamageDocuments
            .Include(d => d.Product)
            .Where(d => d.BranchId == branchId && !d.IsDeleted && d.Status == DamageDocumentStatus.Posted &&
                        d.DamageDate >= startDate && d.DamageDate <= endDate)
            .OrderByDescending(d => d.DamageDate)
            .ToListAsync();

        var employees = await _context.Employees
            .Where(e => e.BranchId == branchId && !e.IsDeleted && e.IsActive)
            .ToListAsync();

        var attendances = await _context.EmployeeAttendances
            .Where(a => a.BranchId == branchId && !a.IsDeleted &&
                        a.AttendanceDate >= startDate && a.AttendanceDate <= endDate)
            .ToListAsync();

        var monthJobIds = jobs.Select(j => j.Id).ToList();
        var jobServices = await _context.JobCardServices
            .Include(s => s.JobCard)
            .Where(s => !s.IsDeleted && monthJobIds.Contains(s.JobCardId))
            .ToListAsync();

        var payrolls = await _context.Payrolls
            .Where(p => p.BranchId == branchId && !p.IsDeleted && p.Month == month && p.Year == year)
            .ToListAsync();

        var bookings = await _context.Bookings
            .Where(b => b.BranchId == branchId && !b.IsDeleted &&
                        b.BookingDate >= startDate && b.BookingDate <= endDate)
            .ToListAsync();

        var drawerDays = await _context.DailyClosings
            .Where(d => d.BranchId == branchId && !d.IsDeleted &&
                        d.ClosingDate >= startDate && d.ClosingDate <= endDate)
            .Select(d => d.ClosingDate.Date)
            .Distinct()
            .CountAsync();

        var branchToday = await _clock.GetLocalTodayAsync(branchId);
        var stockVal = await _context.ProductBatches
            .Where(b => b.BranchId == branchId && !b.IsDeleted && b.QuantityRemaining > 0 && (!b.ExpiryDate.HasValue || b.ExpiryDate.Value.Date > branchToday))
            .SumAsync(b => b.QuantityRemaining * b.CostPerBaseUnit);
        if (summary.StockValue > 0) stockVal = summary.StockValue;
        if (stockVal == 0)
        {
            stockVal = await _context.Products
                .Where(p => p.BranchId == branchId && !p.IsDeleted && p.CurrentQuantity > 0)
                .SumAsync(p => p.CurrentQuantity * (p.PurchasePrice ?? 0));
        }

        // Core Financial Calculations
        decimal totalJobCardsIncome = jobs.Sum(j => j.TotalAmount);
        decimal totalPosSales = summary.TotalPosSales;
        decimal totalInvoiced = summary.TotalInvoiced;

        // money actually received during the period (not "paid so far" on this month's invoices)
        decimal jobsCollected = summary.TotalJobCardsIncome;
        decimal posCollected = posInvoices.Sum(p => p.PaidAmount);
        decimal clientDebtCollected = summary.TotalClientPayments;
        decimal supplierRefunds = returns.Where(r => r.ReturnType == ProductReturnType.SupplierReturn).Sum(r => r.TotalAmount);
        decimal totalInflows = jobsCollected + posCollected + clientDebtCollected + supplierRefunds;

        decimal totalUnpaid = summary.TotalUnpaid;

        decimal totalPurchases = summary.TotalPurchases;
        decimal operatingExpenses = summary.TotalOperatingExpenses;

        decimal paidSalaries = payrolls.Where(p => p.IsPaid).Sum(p => p.NetSalary);
        decimal recordedSalariesExp = expenses.Where(e => e.ExpenseType == ExpenseType.Salaries).Sum(e => e.Amount);
        if (paidSalaries == 0 && recordedSalariesExp > 0) paidSalaries = recordedSalariesExp;

        decimal totalBasicSalaries = employees.Sum(e => {
            if (e.SalaryType == SalaryType.Daily) {
                int attCount = attendances.Count(a => a.EmployeeId == e.Id && (a.Status == AttendanceStatus.Present || a.Status == AttendanceStatus.Late));
                return attCount * e.BaseSalary;
            }
            return e.BaseSalary;
        });
        decimal totalCommissions = jobServices.Sum(s => s.CommissionAmount);
        decimal dueSalaries = totalBasicSalaries + totalCommissions;
        decimal effectiveSalaries = summary.TotalSalaries;
        dueSalaries = summary.TotalSalariesDue;

        decimal clientRefunds = summary.TotalClientReturns;
        decimal damageLosses = summary.TotalDamageLoss;
        decimal paidPurchases = purchases.Sum(p => p.PaidAmount); // cash actually paid; on-credit purchases are a payable, not cash out
        decimal totalOutflows = paidPurchases + operatingExpenses + effectiveSalaries + clientRefunds + damageLosses;

        decimal netCashFlow = totalInflows - totalOutflows;
        decimal partsCost = summary.EstimatedPartsCost;
        decimal netProfit = summary.NetProfit;

        int workingDaysCount = 0;
        int vacationDaysCount = 0;
        var configuredWorkingDays = await _context.WorkingHoursConfigs
            .Where(w => w.BranchId == branchId && !w.IsDeleted)
            .ToDictionaryAsync(w => w.DayOfWeek, w => w.IsWorkingDay);
        var localStartDate = fromDate?.Date ?? new DateTime(year, month, 1);
        var localEndDate = toDate?.Date ?? new DateTime(year, month, DateTime.DaysInMonth(year, month));
        for (var d = localStartDate; d <= localEndDate; d = d.AddDays(1))
        {
            var isWorkingDay = configuredWorkingDays.TryGetValue((int)d.DayOfWeek, out var configured)
                ? configured
                : d.DayOfWeek != DayOfWeek.Sunday;
            if (isWorkingDay) workingDaysCount++;
            else vacationDaysCount++;
        }

        var localPrintDate = (await _clock.GetLocalNowAsync(branchId)).ToString("yyyy/MM/dd HH:mm");
        var html = BuildMultiPageMonthClosingHtml(
            branch, year, month, curr,
            jobs, posInvoices, clientPayments, purchases, expenses, returns, damages,
            employees, attendances, jobServices, payrolls, bookings,
            workingDaysCount, vacationDaysCount, drawerDays,
            totalJobCardsIncome, totalPosSales, totalInvoiced,
            jobsCollected, posCollected, clientDebtCollected, supplierRefunds, totalInflows,
            totalUnpaid, totalPurchases, operatingExpenses, effectiveSalaries, paidSalaries, dueSalaries,
            clientRefunds, damageLosses, totalOutflows, netCashFlow, partsCost, netProfit, stockVal, localPrintDate, paidPurchases);

        var bytes = await _pdf.RenderHtmlAsync(html);
        return PdfFile(bytes, $"Month_Closing_Report_{year}_{month:D2}.pdf");
    }

    [HttpGet("employee-card/{id:int}")]
    public async Task<IActionResult> EmployeeCardPdf(int id, [FromQuery] int? month = null, [FromQuery] int? year = null)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        string curr = branch.Currency ?? "EGP";

        var emp = await _context.Employees.FirstOrDefaultAsync(e => e.Id == id && e.BranchId == branchId && !e.IsDeleted);
        if (emp == null) return NotFound("الموظف غير موجود");

        var query = _context.JobCardServices
            .Include(s => s.JobCard)
            .Where(s => s.TechnicianId == id && !s.IsDeleted && s.JobCard != null && !s.JobCard.IsDeleted && s.JobCard.Status != JobCardStatus.Cancelled);

        if (month.HasValue && year.HasValue)
        {
            query = query.Where(s => s.JobCard!.InsertDate.HasValue &&
                                     s.JobCard.InsertDate.Value.Month == month.Value &&
                                     s.JobCard.InsertDate.Value.Year == year.Value);
        }

        var services = await query.OrderByDescending(s => s.JobCard!.InsertDate).ToListAsync();
        var grouped = services.GroupBy(s => s.JobCardId).ToList();

        var localPrintDate = (await _clock.GetLocalNowAsync(branchId)).ToString("yyyy/MM/dd HH:mm");
        var html = BuildEmployeeCardReportHtml(branch, emp, grouped, month, year, curr, localPrintDate);
        var bytes = await _pdf.RenderHtmlAsync(html);
        return PdfFile(bytes, $"Employee_{emp.Name}_{year}_{month}.pdf");
    }

    private string BuildMultiPageMonthClosingHtml(
        Branch branch, int year, int month, string curr,
        List<JobCard> jobs, List<PosInvoice> posInvoices, List<ClientPayment> clientPayments,
        List<Purchase> purchases, List<Expense> expenses, List<ProductReturn> returns, List<DamageDocument> damages,
        List<Employee> employees, List<EmployeeAttendance> attendances, List<JobCardService> jobServices,
        List<Payroll> payrolls, List<Booking> bookings,
        int workingDays, int vacationDays, int drawerDays,
        decimal jobCardsTotal, decimal posTotal, decimal totalInvoiced,
        decimal jobsCollected, decimal posCollected, decimal clientDebtCollected, decimal supplierRefunds, decimal totalInflows,
        decimal totalUnpaid, decimal totalPurchases, decimal operatingExpenses, decimal effectiveSalaries, decimal paidSalaries, decimal dueSalaries,
        decimal clientRefunds, decimal damageLosses, decimal totalOutflows, decimal netCashFlow, decimal partsCost, decimal netProfit, decimal stockVal,
        string localPrintDate, decimal paidPurchases)
    {
        string color = string.IsNullOrWhiteSpace(branch.PrimaryColor) ? "#6366F1" : branch.PrimaryColor;
        string branchName = System.Net.WebUtility.HtmlEncode(branch.Name);
        string printDate = localPrintDate;

        var sb = new System.Text.StringBuilder();
        sb.Append($@"<!DOCTYPE html>
<html lang=""ar"" dir=""rtl"">
<head>
<meta charset=""utf-8"" />
<style>
  @page {{
    size: A4 portrait;
    margin: 8mm 10mm 12mm 10mm;
  }}
  * {{ box-sizing: border-box; }}
  body {{
    font-family: 'Cairo', 'Segoe UI', Tahoma, 'Noto Sans Arabic', 'Noto Naskh Arabic', 'DejaVu Sans', Arial, sans-serif;
    color: #0f172a;
    margin: 0;
    padding: 0;
    font-size: 11px;
    line-height: 1.45;
    background: #fff;
  }}
  .report-page {{
    page-break-after: always;
    break-after: page;
    min-height: 270mm;
    position: relative;
    padding-bottom: 20px;
  }}
  .report-page:last-child {{
    page-break-after: avoid;
    break-after: avoid;
  }}
  .page-header {{
    display: flex;
    justify-content: space-between;
    align-items: center;
    border-bottom: 2.5px solid {color};
    padding-bottom: 8px;
    margin-bottom: 12px;
  }}
  .header-brand {{ display: flex; align-items: center; gap: 10px; }}
  .header-logo {{ max-height: 50px; max-width: 120px; object-fit: contain; }}
  .header-title {{ font-size: 16px; font-weight: 800; color: {color}; margin: 0; }}
  .header-sub {{ font-size: 10px; color: #64748b; }}
  .header-badge {{
    background: {color};
    color: #fff;
    padding: 4px 12px;
    border-radius: 6px;
    font-weight: 800;
    font-size: 12px;
    text-align: center;
  }}
  .header-meta {{ font-size: 10px; color: #64748b; margin-top: 3px; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; text-align: left; }}
  
  .section-title {{
    font-size: 13px;
    font-weight: 800;
    color: #1e293b;
    margin: 12px 0 6px 0;
    padding-right: 8px;
    border-right: 4px solid {color};
    display: flex;
    justify-content: space-between;
    align-items: center;
  }}
  
  .kpi-grid {{
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 8px;
    margin-bottom: 12px;
  }}
  .kpi-card {{
    border: 1px solid #e2e8f0;
    border-radius: 8px;
    padding: 8px 12px;
    background: #f8fafc;
  }}
  .kpi-card.highlight {{
    background: #f0fdf4;
    border-color: #bbf7d0;
  }}
  .kpi-card.purple {{
    background: #faf5ff;
    border-color: #e9d5ff;
  }}
  .kpi-card.amber {{
    background: #fffbeb;
    border-color: #fde68a;
  }}
  .kpi-label {{ font-size: 10px; color: #64748b; font-weight: 600; display: block; }}
  .kpi-val {{ font-size: 15px; font-weight: 800; color: #0f172a; margin-top: 2px; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; display: block; }}
  .kpi-sub {{ font-size: 9px; color: #94a3b8; margin-top: 2px; display: block; }}

  table {{
    width: 100%;
    border-collapse: collapse;
    margin-bottom: 10px;
    font-size: 10px;
  }}
  thead {{ display: table-header-group; }}
  tr {{ break-inside: avoid; page-break-inside: avoid; }}
  th {{
    background: {color};
    color: #fff;
    font-weight: 700;
    padding: 6px 8px;
    text-align: right;
    font-size: 10px;
    border: 1px solid {color};
  }}
  th.center {{ text-align: center; }}
  th.left {{ text-align: left; }}
  td {{
    border: 1px solid #e2e8f0;
    padding: 5px 8px;
    vertical-align: middle;
  }}
  td.center {{ text-align: center; }}
  td.left {{ text-align: left; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; }}
  tr:nth-child(even) td {{ background: #f8fafc; }}
  
  .badge-paid {{ background: #dcfce7; color: #15803d; padding: 2px 6px; border-radius: 4px; font-size: 9px; font-weight: 700; }}
  .badge-unpaid {{ background: #fee2e2; color: #b91c1c; padding: 2px 6px; border-radius: 4px; font-size: 9px; font-weight: 700; }}
  .badge-due {{ background: #fef3c7; color: #b45309; padding: 2px 6px; border-radius: 4px; font-size: 9px; font-weight: 700; }}

  .ops-grid {{
    display: grid;
    grid-template-columns: repeat(4, 1fr);
    gap: 8px;
    margin-bottom: 12px;
  }}
  .ops-item {{
    border: 1px dashed #cbd5e1;
    border-radius: 6px;
    padding: 6px 10px;
    text-align: center;
  }}
  .ops-item span {{ font-size: 9.5px; color: #64748b; display: block; }}
  .ops-item strong {{ font-size: 13px; font-weight: 800; color: #1e293b; display: block; margin-top: 2px; }}

  .signatures {{
    display: flex;
    justify-content: space-around;
    margin-top: 25px;
    padding-top: 10px;
    border-top: 1px dashed #cbd5e1;
  }}
  .sig-box {{ text-align: center; min-width: 140px; }}
  .sig-line {{ border-top: 1px solid #94a3b8; margin-top: 35px; padding-top: 4px; font-size: 10.5px; font-weight: 700; color: #475569; }}
  
  .page-footer-note {{
    font-size: 9px;
    color: #94a3b8;
    text-align: center;
    margin-top: 15px;
    border-top: 1px solid #f1f5f9;
    padding-top: 6px;
  }}
</style>
</head>
<body>");

        // PAGE 1: الملخص التنفيذي والإداري العام
        sb.Append($@"<div class=""report-page"">
  <div class=""page-header"">
    <div class=""header-brand"">");
        if (branch.ShowLogo && !string.IsNullOrWhiteSpace(branch.LogoUrl))
            sb.Append($@"<img class=""header-logo"" src=""{System.Net.WebUtility.HtmlEncode(branch.LogoUrl)}"" alt=""Logo"" />");
        sb.Append($@"<div>
        <h1 class=""header-title"">{branchName}</h1>
        <div class=""header-sub"">{System.Net.WebUtility.HtmlEncode(branch.Address ?? "المركز الرئيسي")} | هاتف: {System.Net.WebUtility.HtmlEncode(branch.ContactPhone ?? "—")}</div>
        <div class=""header-sub"">الرقم الضريبي: {System.Net.WebUtility.HtmlEncode(branch.TaxNumber ?? "—")} | السجل التجاري: {System.Net.WebUtility.HtmlEncode(branch.CommercialRegister ?? "—")}</div>
      </div>
    </div>
    <div style=""text-align:left;"">
      <div class=""header-badge"">تقرير الإقفال والتقييم الشهري الشامل</div>
      <div class=""header-meta"">الفترة: {month:D2}/{year}</div>
      <div class=""header-meta"">تاريخ التقرير: {printDate}</div>
    </div>
  </div>

  <div class=""section-title"">
    <span>ملخص المؤشرات المالية التنفيذية لشهر {month:D2}/{year}</span>
    <span style=""font-size:10px; color:#64748b; font-weight:normal;"">الصفحة 1 من 4 (الملخص العام)</span>
  </div>

  <div class=""kpi-grid"">
    <div class=""kpi-card purple"">
      <span class=""kpi-label"">إجمالي الفواتير والمبيعات (Invoiced)</span>
      <span class=""kpi-val"">{totalInvoiced:0.00} {curr}</span>
      <span class=""kpi-sub"">أوامر شغل: {jobCardsTotal:0.00} | مبيعات POS: {posTotal:0.00}</span>
    </div>
    <div class=""kpi-card highlight"">
      <span class=""kpi-label"">إجمالي الوارد والتحصيلات (Total Inflows)</span>
      <span class=""kpi-val"" style=""color:#15803d;"">{totalInflows:0.00} {curr}</span>
      <span class=""kpi-sub"">مقبوضات نقدية وبنكية وإنستاباي وسدادات</span>
    </div>
    <div class=""kpi-card amber"">
      <span class=""kpi-label"">إجمالي المنصرف والالتزامات (Total Outflows)</span>
      <span class=""kpi-val"" style=""color:#b45309;"">{totalOutflows:0.00} {curr}</span>
      <span class=""kpi-sub"">مشتريات + مصروفات + رواتب + مرتجعات + توالف</span>
    </div>
    <div class=""kpi-card highlight"">
      <span class=""kpi-label"">صافي السيولة النقدية (Net Cash Flow)</span>
      <span class=""kpi-val"" style=""color:#0369a1;"">{netCashFlow:0.00} {curr}</span>
      <span class=""kpi-sub"">الوارد الفعلي - المنصرف الفعلي بالخزائن</span>
    </div>
    <div class=""kpi-card"">
      <span class=""kpi-label"">تكلفة المنتجات والمستلزمات المستهلكة</span>
      <span class=""kpi-val"">{partsCost:0.00} {curr}</span>
      <span class=""kpi-sub"">قيمة المخزون عند الإقفال: {stockVal:0.00} {curr}</span>
    </div>
    <div class=""kpi-card highlight"">
      <span class=""kpi-label"">صافي الربح الفعلي للشهر (Net Profit)</span>
      <span class=""kpi-val"" style=""color:{(netProfit >= 0 ? "#15803d" : "#b91c1c")};"">{netProfit:0.00} {curr}</span>
      <span class=""kpi-sub"">المبيعات - (التكلفة + المصروفات + الرواتب + التوالف)</span>
    </div>
  </div>

  <div class=""section-title"">ميزانية الإقفال المجمعة وحسابات الأرباح والسيولة</div>
  <table>
    <thead>
      <tr>
        <th>البند المحاسبي والتشغيلي</th>
        <th class=""center"">طبيعة البند</th>
        <th class=""left"">المبلغ ({curr})</th>
        <th>الملاحظات والتفاصيل</th>
      </tr>
    </thead>
    <tbody>
      <tr>
        <td><strong>مقبوضات أوامر الشغل</strong></td>
        <td class=""center""><span class=""badge-paid"">وارد نقد/بنك</span></td>
        <td class=""left"" style=""color:#15803d;"">+{jobsCollected:0.00}</td>
        <td>المبالغ المحصلة من إجمالي أوامر شغل بقيمة {jobCardsTotal:0.00} {curr}</td>
      </tr>
      <tr>
        <td><strong>مبيعات نقطة البيع المباشرة (POS)</strong></td>
        <td class=""center""><span class=""badge-paid"">وارد فوري</span></td>
        <td class=""left"" style=""color:#15803d;"">+{posCollected:0.00}</td>
        <td>مبيعات المنتجات المباشرة للزبائن</td>
      </tr>
      <tr>
        <td><strong>تحصيلات وسدادات ديون العملاء السابقة</strong></td>
        <td class=""center""><span class=""badge-paid"">وارد تحصيل</span></td>
        <td class=""left"" style=""color:#15803d;"">+{clientDebtCollected:0.00}</td>
        <td>سدادات فواتير قديمة وذمم عملاء</td>
      </tr>
      <tr>
        <td><strong>مستردات مرتجعات الموردين</strong></td>
        <td class=""center""><span class=""badge-paid"">وارد استرداد</span></td>
        <td class=""left"" style=""color:#15803d;"">+{supplierRefunds:0.00}</td>
        <td>مبالغ مستردة نقدياً من مرتجعات بضاعة للموردين</td>
      </tr>
      <tr style=""background:#f0fdf4; font-weight:800;"">
        <td>إجمالي التدفقات الواردة (Total Cash Inflows)</td>
        <td class=""center"">إجمالي الوارد</td>
        <td class=""left"" style=""color:#15803d; font-size:12px;"">{totalInflows:0.00}</td>
        <td>كافة الأموال الداخلة لحسابات وخزائن الصالون</td>
      </tr>
      <tr>
        <td><strong>مشتريات المنتجات والمستلزمات</strong></td>
        <td class=""center""><span class=""badge-unpaid"">منصرف مشتريات</span></td>
        <td class=""left"" style=""color:#b91c1c;"">-{paidPurchases:0.00}</td>
        <td>فواتير الشراء المسددة للموردين خلال الشهر</td>
      </tr>
      <tr>
        <td><strong>المصروفات العامة والتشغيلية والفواتير</strong></td>
        <td class=""center""><span class=""badge-unpaid"">منصرف تشغيل</span></td>
        <td class=""left"" style=""color:#b91c1c;"">-{operatingExpenses:0.00}</td>
        <td>إيجار الصالون، فواتير الكهرباء والمياه، الصيانة والنثريات</td>
      </tr>
      <tr>
        <td><strong>رواتب وأجور ومستحقات العاملين</strong></td>
        <td class=""center""><span class=""badge-unpaid"">منصرف رواتب</span></td>
        <td class=""left"" style=""color:#b91c1c;"">-{effectiveSalaries:0.00}</td>
        <td>الراتب الأساسي + العمولات المستحقة على أوامر الشغل</td>
      </tr>
      <tr>
        <td><strong>مرتجعات مبيعات مستردة للعملاء</strong></td>
        <td class=""center""><span class=""badge-unpaid"">منصرف مرتجع</span></td>
        <td class=""left"" style=""color:#b91c1c;"">-{clientRefunds:0.00}</td>
        <td>مبالغ مستردة نقدياً للعملاء عن فواتير ملغاة أو مرتجعة</td>
      </tr>
      <tr>
        <td><strong>خسائر التوالف وهلاك الصلاحية</strong></td>
        <td class=""center""><span class=""badge-unpaid"">خسارة تكلفة</span></td>
        <td class=""left"" style=""color:#b91c1c;"">-{damageLosses:0.00}</td>
        <td>قيمة التالف ومحاضر الشطب المعتمدة بالتكلفة</td>
      </tr>
      <tr style=""background:#fff1f2; font-weight:800;"">
        <td>إجمالي التدفقات المنصرفة (Total Cash Outflows)</td>
        <td class=""center"">إجمالي المنصرف</td>
        <td class=""left"" style=""color:#b91c1c; font-size:12px;"">-{totalOutflows:0.00}</td>
        <td>كافة الالتزامات والمصروفات والرواتب والمشتريات</td>
      </tr>
      <tr style=""background:#e0f2fe; font-weight:800;"">
        <td>صافي السيولة النقدية لحركة الشهر (Net Cash Flow)</td>
        <td class=""center"">سيولة الخزائن</td>
        <td class=""left"" style=""color:#0369a1; font-size:13px;"">{netCashFlow:0.00}</td>
        <td>الوارد الفعلي ({totalInflows:0.00}) - المنصرف الفعلي ({totalOutflows:0.00})</td>
      </tr>
      <tr style=""background:#fef3c7; font-weight:800;"">
        <td>صافي الأرباح التشغيلية الفعلية للشهر (Net Profit)</td>
        <td class=""center"">صافي الربح</td>
        <td class=""left"" style=""color:{(netProfit >= 0 ? "#15803d" : "#b91c1c")}; font-size:13px;"">{netProfit:0.00}</td>
        <td>بعد خصم تكلفة البضاعة ({partsCost:0.00}) والمصروفات والرواتب والتوالف</td>
      </tr>
    </tbody>
  </table>

  <div class=""section-title"">مؤشرات التقويم التشغيلي وسير العمل بالصالون</div>
  <div class=""ops-grid"">
    <div class=""ops-item"">
      <span>أيام العمل الفعلية</span>
      <strong>{workingDays} يوم تشغيل</strong>
    </div>
    <div class=""ops-item"">
      <span>أيام العطلات والإجازات</span>
      <strong>{vacationDays} يوم</strong>
    </div>
    <div class=""ops-item"">
      <span>أيام فتح درج النقدية</span>
      <strong>{drawerDays} يوم تم فتحه</strong>
    </div>
    <div class=""ops-item"">
      <span>إجمالي الحجوزات المسجلة</span>
      <strong>{bookings.Count} حجز بالصالون</strong>
    </div>
    <div class=""ops-item"">
      <span>أوامر الشغل المنجزة</span>
      <strong>{jobs.Count} أمر شغل</strong>
    </div>
    <div class=""ops-item"">
      <span>فواتير نقطة البيع</span>
      <strong>{posInvoices.Count} فاتورة POS</strong>
    </div>
    <div class=""ops-item"">
      <span>ديون العملاء المعلقة للشهر</span>
      <strong style=""color:#b91c1c;"">{totalUnpaid:0.00} {curr}</strong>
    </div>
    <div class=""ops-item"">
      <span>قيمة المخزون عند الإقفال</span>
      <strong style=""color:#4338ca;"">{stockVal:0.00} {curr}</strong>
    </div>
  </div>

  <div class=""signatures"">
    <div class=""sig-box""><div class=""sig-line"">مسؤول الخزينة والحسابات</div></div>
    <div class=""sig-box""><div class=""sig-line"">مدير الصالون</div></div>
    <div class=""sig-box""><div class=""sig-line"">اعتماد الإدارة العامة</div></div>
  </div>
  <div class=""page-footer-note"">تم إنشاء التقرير آلياً بواسطة نظام إدارة الصالون — صفحة 1 من 4</div>
</div>");

        // PAGE 2: كشف وتتبع الوارد والتحصيلات خطوة بخطوة
        sb.Append($@"<div class=""report-page"">
  <div class=""page-header"">
    <div class=""header-brand"">
      <div>
        <h1 class=""header-title"">{branchName}</h1>
        <div class=""header-sub"">كشف وتتبع التدفقات الواردة والتحصيلات خطوة بخطوة</div>
      </div>
    </div>
    <div style=""text-align:left;"">
      <div class=""header-badge"">تفاصيل الوارد والتحصيلات</div>
      <div class=""header-meta"">شهر: {month:D2}/{year}</div>
    </div>
  </div>

  <div class=""section-title"">
    <span>1. مقبوضات وتحصيلات أوامر الشغل والفواتير ({jobs.Count} أمر)</span>
    <span style=""font-size:11px; color:#15803d; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; font-weight:800;"">المحصل الفعلي: {jobsCollected:0.00} {curr}</span>
  </div>
  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>رقم الأمر</th>
        <th>التاريخ</th>
        <th>العميل والهاتف</th>
        <th>ملاحظات</th>
        <th class=""left"">الإجمالي</th>
        <th class=""left"">المدفوع</th>
        <th class=""left"">المتبقي</th>
        <th class=""center"">الحالة</th>
      </tr>
    </thead>
    <tbody>");
        if (jobs.Any())
        {
            int idx = 1;
            foreach (var j in jobs.Take(25))
            {
                string stClass = j.RemainingBalance <= 0 ? "badge-paid" : "badge-unpaid";
                string stText = j.RemainingBalance <= 0 ? "مسدد بالكامل" : $"متبقي {j.RemainingBalance:0.00}";
                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td><strong>{System.Net.WebUtility.HtmlEncode(j.JobNumber)}</strong></td>
  <td style=""font-size:9.5px;"">{j.InsertDate:yyyy/MM/dd}</td>
  <td>{System.Net.WebUtility.HtmlEncode(j.CustomerName)} <span style=""color:#64748b; font-size:9px;"">({System.Net.WebUtility.HtmlEncode(j.CustomerPhone ?? "—")})</span></td>
  <td>{System.Net.WebUtility.HtmlEncode(j.Notes ?? "—")}</td>
  <td class=""left"">{j.TotalAmount:0.00}</td>
  <td class=""left"" style=""color:#15803d; font-weight:700;"">{j.PaidAmount:0.00}</td>
  <td class=""left"" style=""color:{(j.RemainingBalance > 0 ? "#b91c1c" : "#64748b")};"">{j.RemainingBalance:0.00}</td>
  <td class=""center""><span class=""{stClass}"">{stText}</span></td>
</tr>");
            }
            if (jobs.Count > 25)
            {
                sb.Append($@"<tr><td colspan=""9"" class=""center"" style=""color:#64748b; font-style:italic;"">... وتم تسجيل عدد {jobs.Count - 25} أمر شغل إضافي مدرجة ضمن الإجمالي المحصل</td></tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""9"" class=""center"" style=""color:#94a3b8;"">لا توجد أوامر شغل مسجلة لهذا الشهر.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div class=""section-title"">
    <span>2. مبيعات نقطة البيع المباشرة POS ({posInvoices.Count} فاتورة)</span>
    <span style=""font-size:11px; color:#15803d; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; font-weight:800;"">المحصل الفعلي: {posCollected:0.00} {curr}</span>
  </div>
  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>رقم الفاتورة</th>
        <th>التاريخ</th>
        <th>العميل</th>
        <th class=""left"">إجمالي الفاتورة</th>
        <th class=""left"">المدفوع الفعلي</th>
        <th class=""left"">المتبقي</th>
        <th class=""center"">طريقة الدفع</th>
      </tr>
    </thead>
    <tbody>");
        if (posInvoices.Any())
        {
            int idx = 1;
            foreach (var p in posInvoices.Take(15))
            {
                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td><strong>{System.Net.WebUtility.HtmlEncode(p.InvoiceNumber)}</strong></td>
  <td style=""font-size:9.5px;"">{p.InsertDate:yyyy/MM/dd}</td>
  <td>{System.Net.WebUtility.HtmlEncode(p.Client?.Name ?? "عميل نقدي")}</td>
  <td class=""left"">{p.NetAmount:0.00}</td>
  <td class=""left"" style=""color:#15803d; font-weight:700;"">{p.PaidAmount:0.00}</td>
  <td class=""left"">{Math.Max(0, p.NetAmount - p.PaidAmount):0.00}</td>
  <td class=""center""><span class=""badge-paid"">{p.PaymentMethod}</span></td>
</tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""8"" class=""center"" style=""color:#94a3b8;"">لا توجد مبيعات نقطة بيع مباشرة مسجلة لهذا الشهر.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div class=""section-title"">3. تحصيلات ديون العملاء ومستردات مرتجعات الموردين</div>
  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>نوع الحركة</th>
        <th>الجهة / العميل أو المورد</th>
        <th>التاريخ</th>
        <th>البيان والملاحظات</th>
        <th class=""left"">المبلغ المحصل ({curr})</th>
      </tr>
    </thead>
    <tbody>");
        var otherInflows = new List<(string Type, string Party, DateTime Date, string Notes, decimal Amount)>();
        foreach (var cp in clientPayments)
            otherInflows.Add(("تحصيل ديون عملاء", cp.Client?.Name ?? "عميل", cp.PaymentDate, cp.Notes ?? "سداد ذمة عميل", cp.Amount));
        foreach (var sr in returns.Where(r => r.ReturnType == ProductReturnType.SupplierReturn))
            otherInflows.Add(("مسترد مرتجع مورد", sr.Supplier?.CompanyName ?? "مورد", sr.ReturnDate, sr.Reason ?? "استرداد نقدي", sr.TotalAmount));

        if (otherInflows.Any())
        {
            int idx = 1;
            foreach (var item in otherInflows)
            {
                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td><strong>{item.Type}</strong></td>
  <td>{System.Net.WebUtility.HtmlEncode(item.Party)}</td>
  <td>{item.Date:yyyy/MM/dd}</td>
  <td>{System.Net.WebUtility.HtmlEncode(item.Notes)}</td>
  <td class=""left"" style=""color:#15803d; font-weight:700;"">+{item.Amount:0.00}</td>
</tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""6"" class=""center"" style=""color:#94a3b8;"">لا توجد حركات سدادات ديون أو مستردات موردين لهذا الشهر.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div style=""background:#f0fdf4; border:1px solid #bbf7d0; border-radius:8px; padding:10px 14px; margin-top:12px; display:flex; justify-content:space-between; align-items:center;"">
    <strong style=""color:#166534; font-size:12px;"">إجمالي التدفقات الواردة المحصلة (الصفحة 2):</strong>
    <span style=""font-variant-numeric: tabular-nums; unicode-bidi: plaintext; font-size:16px; font-weight:800; color:#15803d;"">{totalInflows:0.00} {curr}</span>
  </div>
  <div class=""page-footer-note"">تم إنشاء التقرير آلياً بواسطة نظام إدارة الصالون — صفحة 2 من 4</div>
</div>");

        // PAGE 3: كشف وتتبع المنصرف والمشتريات والمصروفات والتوالف
        sb.Append($@"<div class=""report-page"">
  <div class=""page-header"">
    <div class=""header-brand"">
      <div>
        <h1 class=""header-title"">{branchName}</h1>
        <div class=""header-sub"">كشف وتتبع التدفقات المنصرفة والالتزامات والمصروفات والتوالف بالتفصيل</div>
      </div>
    </div>
    <div style=""text-align:left;"">
      <div class=""header-badge"" style=""background:#b91c1c;"">تفاصيل المنصرف والالتزامات</div>
      <div class=""header-meta"">شهر: {month:D2}/{year}</div>
    </div>
  </div>

  <div class=""section-title"">
    <span>1. فواتير مشتريات وتوريد المنتجات والمستلزمات ({purchases.Count} فاتورة)</span>
    <span style=""font-size:11px; color:#b91c1c; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; font-weight:800;"">إجمالي المشتريات: {totalPurchases:0.00} {curr}</span>
  </div>
  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>رقم الفاتورة</th>
        <th>التاريخ</th>
        <th>اسم المورد</th>
        <th>طريقة السداد</th>
        <th class=""left"">قيمة الفاتورة ({curr})</th>
      </tr>
    </thead>
    <tbody>");
        if (purchases.Any())
        {
            int idx = 1;
            foreach (var p in purchases.Take(15))
            {
                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td><strong>{System.Net.WebUtility.HtmlEncode(p.InvoiceNumber)}</strong></td>
  <td>{p.PurchaseDate:yyyy/MM/dd}</td>
  <td>{System.Net.WebUtility.HtmlEncode(p.Supplier?.CompanyName ?? "مورد")}</td>
  <td>{(p.PaymentType == PurchasePaymentType.PaidNow ? "مسدد فوري" : p.PaymentType == PurchasePaymentType.OnCredit ? "آجل" : "سداد جزئي")}</td>
  <td class=""left"" style=""color:#b91c1c; font-weight:700;"">-{p.TotalAmount:0.00}</td>
</tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""6"" class=""center"" style=""color:#94a3b8;"">لا توجد فواتير مشتريات مسجلة لهذا الشهر.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div class=""section-title"">
    <span>2. المصروفات العامة والتشغيلية والفواتير الدورية ({expenses.Count(e => e.ExpenseType != ExpenseType.Salaries && e.ExpenseType != ExpenseType.SupplierPurchase)} بند)</span>
    <span style=""font-size:11px; color:#b91c1c; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; font-weight:800;"">إجمالي المصروفات: {operatingExpenses:0.00} {curr}</span>
  </div>
  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>التاريخ</th>
        <th>بند المصروف</th>
        <th>المستفيد / الجهة</th>
        <th>طريقة الدفع</th>
        <th>البيان والملاحظات</th>
        <th class=""left"">المبلغ ({curr})</th>
      </tr>
    </thead>
    <tbody>");
        var opsExpensesList = expenses.Where(e => e.ExpenseType != ExpenseType.Salaries && e.ExpenseType != ExpenseType.SupplierPurchase).ToList();
        if (opsExpensesList.Any())
        {
            int idx = 1;
            foreach (var exp in opsExpensesList.Take(15))
            {
                string typeName = exp.ExpenseType switch
                {
                    ExpenseType.Water => "فواتير المياه",
                    ExpenseType.Electricity => "فواتير الكهرباء",
                    ExpenseType.Rent => "إيجار الصالون",
                    ExpenseType.Internet => "الإنترنت والاتصالات",
                    ExpenseType.Maintenance => "صيانة الأجهزة والمعدات",
                    _ => "مصروفات عامة ونثريات"
                };
                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td>{exp.ExpenseDate:yyyy/MM/dd}</td>
  <td><strong>{typeName}</strong></td>
  <td>{System.Net.WebUtility.HtmlEncode(exp.SupplierName ?? "—")}</td>
  <td>{exp.PaymentMethod}</td>
  <td>{System.Net.WebUtility.HtmlEncode(exp.Notes ?? "—")}</td>
  <td class=""left"" style=""color:#b91c1c; font-weight:700;"">-{exp.Amount:0.00}</td>
</tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""7"" class=""center"" style=""color:#94a3b8;"">لا توجد مصروفات تشغيلية مسجلة لهذا الشهر.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div class=""section-title"">3. محاضر التوالف والهالك وتواريخ الصلاحية ومرتجعات العملاء</div>
  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>نوع المستند</th>
        <th>رقم السند</th>
        <th>التاريخ</th>
        <th>الصنف / العميل والسبب</th>
        <th class=""left"">قيمة الخسارة / المسترد ({curr})</th>
      </tr>
    </thead>
    <tbody>");
        var otherOutflows = new List<(string Type, string DocNum, DateTime Date, string Detail, decimal Amount)>();
        foreach (var d in damages)
            otherOutflows.Add(("إتلاف / تكهين مخزون", d.DocumentNumber, d.DamageDate, $"{d.Product?.Name} ({d.Reason})", d.TotalCostValue));
        foreach (var cr in returns.Where(r => r.ReturnType == ProductReturnType.ClientReturn))
            otherOutflows.Add(("مرتجع مبيعات عميل", cr.ReturnNumber, cr.ReturnDate, $"{cr.Client?.Name ?? "عميل"} ({cr.Reason})", cr.TotalAmount));

        if (otherOutflows.Any())
        {
            int idx = 1;
            foreach (var item in otherOutflows)
            {
                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td><strong>{item.Type}</strong></td>
  <td>{System.Net.WebUtility.HtmlEncode(item.DocNum)}</td>
  <td>{item.Date:yyyy/MM/dd}</td>
  <td>{System.Net.WebUtility.HtmlEncode(item.Detail)}</td>
  <td class=""left"" style=""color:#b91c1c; font-weight:700;"">-{item.Amount:0.00}</td>
</tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""6"" class=""center"" style=""color:#94a3b8;"">لا توجد محاضر توالف أو مرتجعات عملاء مسجلة لهذا الشهر.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div style=""background:#fff1f2; border:1px solid #fecdd3; border-radius:8px; padding:10px 14px; margin-top:12px; display:flex; justify-content:space-between; align-items:center;"">
    <strong style=""color:#9f1239; font-size:12px;"">إجمالي التدفقات المنصرفة والمشتريات (الصفحة 3):</strong>
    <span style=""font-variant-numeric: tabular-nums; unicode-bidi: plaintext; font-size:16px; font-weight:800; color:#b91c1c;"">-{totalOutflows:0.00} {curr}</span>
  </div>
  <div class=""page-footer-note"">تم إنشاء التقرير آلياً بواسطة نظام إدارة الصالون — صفحة 3 من 4</div>
</div>");

        // PAGE 4: كشف إنتاجية وتقييم أداء ورواتب العاملين والفنيين
        sb.Append($@"<div class=""report-page"">
  <div class=""page-header"">
    <div class=""header-brand"">
      <div>
        <h1 class=""header-title"">{branchName}</h1>
        <div class=""header-sub"">كشف إنتاجية وتقييم أداء ورواتب ومستحقات العاملين</div>
      </div>
    </div>
    <div style=""text-align:left;"">
      <div class=""header-badge"" style=""background:#4338ca;"">كشف الموظفين</div>
      <div class=""header-meta"">شهر: {month:D2}/{year}</div>
    </div>
  </div>

  <div class=""section-title"">
    <span>1. كشف رواتب وتقييم أداء فريق العمل لشهر {month:D2}/{year}</span>
    <span style=""font-size:11px; color:#4338ca; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; font-weight:800;"">إجمالي مسير الرواتب: {effectiveSalaries:0.00} {curr}</span>
  </div>
  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>اسم الموظف</th>
        <th>المسمى الوظيفي</th>
        <th class=""center"">الحضور</th>
        <th class=""center"">أوامر منجزة</th>
        <th class=""left"">إيراد الخدمات</th>
        <th class=""left"">الراتب الأساسي</th>
        <th class=""left"">العمولات المستحقة</th>
        <th class=""left"">إجمالي المستحق</th>
        <th class=""center"">حالة الصرف</th>
      </tr>
    </thead>
    <tbody>");
        if (employees.Any())
        {
            int idx = 1;
            foreach (var emp in employees)
            {
                int attCount = attendances.Count(a => a.EmployeeId == emp.Id && (a.Status == AttendanceStatus.Present || a.Status == AttendanceStatus.Late));
                int empJobsCount = jobServices.Where(s => s.TechnicianId == emp.Id).Select(s => s.JobCardId).Distinct().Count();
                decimal empLabor = jobServices.Where(s => s.TechnicianId == emp.Id).Sum(s => s.Price);
                decimal empComm = jobServices.Where(s => s.TechnicianId == emp.Id).Sum(s => s.CommissionAmount);
                var pr = payrolls.FirstOrDefault(p => p.EmployeeId == emp.Id);
                decimal empBase = emp.SalaryType == SalaryType.Daily ? (attCount * emp.BaseSalary) : emp.BaseSalary;
                if (pr != null && pr.BaseSalary > 0) empBase = pr.BaseSalary;
                decimal empTotal = (pr != null && pr.NetSalary > 0) ? pr.NetSalary : (empBase + empComm);
                bool isPaid = pr != null && pr.IsPaid;
                string stClass = isPaid ? "badge-paid" : "badge-due";
                string stText = isPaid ? "تم الصرف ✓" : "مستحق للصرف";

                string salaryTypeBadge = emp.SalaryType == SalaryType.Daily ? $"<span style='font-size:8px; color:#d97706;'>({attCount} يوم × {emp.BaseSalary:0.##})</span>" : "";

                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td><strong>{System.Net.WebUtility.HtmlEncode(emp.Name)}</strong></td>
  <td>{System.Net.WebUtility.HtmlEncode(emp.JobTitle)}</td>
  <td class=""center"">{attCount} يوم</td>
  <td class=""center""><strong style=""color:#4338ca;"">{empJobsCount}</strong></td>
  <td class=""left"">{empLabor:0.00}</td>
  <td class=""left"">{empBase:0.00} {salaryTypeBadge}</td>
  <td class=""left"" style=""color:#15803d; font-weight:700;"">+{empComm:0.00}</td>
  <td class=""left"" style=""color:#4338ca; font-weight:800;"">{empTotal:0.00}</td>
  <td class=""center""><span class=""{stClass}"">{stText}</span></td>
</tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""10"" class=""center"" style=""color:#94a3b8;"">لا يوجد موظفون مسجلون.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div class=""section-title"">2. بيان تفصيلي بالخدمات المنجزة بواسطة الحلاقين خلال الشهر</div>
  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>الحلاق / المختص</th>
        <th>رقم أمر الشغل</th>
        <th>التاريخ</th>
        <th>الزبون</th>
        <th>الخدمة المنفذة</th>
        <th class=""left"">قيمة الخدمة</th>
        <th class=""left"">العمولة</th>
      </tr>
    </thead>
    <tbody>");
        if (jobServices.Any())
        {
            int idx = 1;
            foreach (var s in jobServices.Take(25))
            {
                var tech = employees.FirstOrDefault(e => e.Id == s.TechnicianId);
                var jc = s.JobCard;
                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td><strong>{System.Net.WebUtility.HtmlEncode(tech?.Name ?? "غير محدد")}</strong></td>
  <td><strong>{System.Net.WebUtility.HtmlEncode(jc?.JobNumber ?? "—")}</strong></td>
  <td>{jc?.InsertDate:yyyy/MM/dd}</td>
  <td>{System.Net.WebUtility.HtmlEncode(jc?.CustomerName ?? "—")}</td>
  <td>{System.Net.WebUtility.HtmlEncode(s.ServiceName)}</td>
  <td class=""left"">{s.Price:0.00}</td>
  <td class=""left"" style=""color:#15803d; font-weight:700;"">+{s.CommissionAmount:0.00}</td>
</tr>");
            }
            if (jobServices.Count > 25)
            {
                sb.Append($@"<tr><td colspan=""8"" class=""center"" style=""color:#64748b; font-style:italic;"">... وتم تسجيل عدد {jobServices.Count - 25} خدمة إضافية مدرجة ضمن إجمالي العمولات</td></tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""8"" class=""center"" style=""color:#94a3b8;"">لا توجد خدمات منجزة مسجلة باسم موظفين لهذا الشهر.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div style=""background:#f8fafc; border:1px solid #cbd5e1; border-radius:8px; padding:10px 14px; margin-top:12px; display:flex; justify-content:space-between; align-items:center;"">
    <div>
      <strong style=""color:#1e293b; font-size:11.5px;"">حالة صرف الرواتب لشهر {month:D2}/{year}:</strong>
      <span style=""font-size:10.5px; color:#64748b; margin-right:8px;"">المنصرف فعلياً: {paidSalaries:0.00} {curr} | المتبقي للصرف: {Math.Max(0, dueSalaries - paidSalaries):0.00} {curr}</span>
    </div>
    <span style=""font-variant-numeric: tabular-nums; unicode-bidi: plaintext; font-size:14px; font-weight:800; color:#4338ca;"">إجمالي الاستحقاق: {dueSalaries:0.00} {curr}</span>
  </div>

  <div class=""signatures"">
    <div class=""sig-box""><div class=""sig-line"">مسؤول الموارد البشرية</div></div>
    <div class=""sig-box""><div class=""sig-line"">المحاسب المالي</div></div>
    <div class=""sig-box""><div class=""sig-line"">اعتماد المدير العام</div></div>
  </div>
  <div class=""page-footer-note"">تم إنشاء التقرير آلياً بواسطة نظام إدارة الصالون — صفحة 4 من 4 (نهاية التقرير)</div>
</div>");

        sb.Append("</body></html>");
        return sb.ToString();
    }

    private string BuildEmployeeCardReportHtml(
        Branch branch, Employee emp, List<IGrouping<int, JobCardService>> groupedServices,
        int? month, int? year, string curr, string localPrintDate)
    {
        string color = string.IsNullOrWhiteSpace(branch.PrimaryColor) ? "#6366F1" : branch.PrimaryColor;
        string branchName = System.Net.WebUtility.HtmlEncode(branch.Name);
        string printDate = localPrintDate;

        int totalJobs = groupedServices.Count;
        decimal totalLabor = groupedServices.SelectMany(g => g).Sum(s => s.Price);
        decimal totalComm = groupedServices.SelectMany(g => g).Sum(s => s.CommissionAmount);

        var sb = new System.Text.StringBuilder();
        sb.Append($@"<!DOCTYPE html>
<html lang=""ar"" dir=""rtl"">
<head>
<meta charset=""utf-8"" />
<style>
  @page {{ size: A4 portrait; margin: 10mm; }}
  * {{ box-sizing: border-box; }}
  body {{
    font-family: 'Cairo', 'Segoe UI', Tahoma, 'Noto Sans Arabic', 'Noto Naskh Arabic', 'DejaVu Sans', Arial, sans-serif;
    color: #0f172a;
    margin: 0;
    padding: 0;
    font-size: 11px;
    line-height: 1.5;
  }}
  .header {{
    display: flex;
    justify-content: space-between;
    align-items: center;
    border-bottom: 2.5px solid {color};
    padding-bottom: 8px;
    margin-bottom: 14px;
  }}
  .title {{ font-size: 16px; font-weight: 800; color: {color}; margin: 0; }}
  .badge {{ background: {color}; color: #fff; padding: 4px 12px; border-radius: 6px; font-weight: 800; font-size: 12px; }}
  
  .emp-box {{
    display: grid;
    grid-template-columns: repeat(4, 1fr);
    gap: 8px;
    background: #f8fafc;
    border: 1px solid #e2e8f0;
    border-radius: 8px;
    padding: 10px 14px;
    margin-bottom: 14px;
  }}
  .emp-box div span {{ font-size: 9.5px; color: #64748b; display: block; }}
  .emp-box div strong {{ font-size: 12.5px; font-weight: 800; color: #1e293b; display: block; margin-top: 2px; }}

  .kpi-row {{
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 10px;
    margin-bottom: 14px;
  }}
  .kpi-card {{
    border: 1px solid #e2e8f0;
    border-radius: 8px;
    padding: 10px;
    text-align: center;
    background: #faf5ff;
    border-color: #e9d5ff;
  }}
  .kpi-card span {{ font-size: 10px; color: #64748b; display: block; }}
  .kpi-card strong {{ font-size: 16px; font-weight: 800; color: #4338ca; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; display: block; margin-top: 3px; }}

  table {{ width: 100%; border-collapse: collapse; margin-bottom: 14px; font-size: 10px; }}
  th {{ background: {color}; color: #fff; padding: 6px 8px; text-align: right; border: 1px solid {color}; }}
  th.center {{ text-align: center; }}
  th.left {{ text-align: left; }}
  td {{ border: 1px solid #e2e8f0; padding: 5px 8px; vertical-align: middle; }}
  td.center {{ text-align: center; }}
  td.left {{ text-align: left; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; }}
  tr:nth-child(even) td {{ background: #f8fafc; }}

  .sigs {{ display: flex; justify-content: space-around; margin-top: 30px; border-top: 1px dashed #cbd5e1; padding-top: 10px; }}
  .sig-col {{ border-top: 1px solid #94a3b8; margin-top: 35px; padding-top: 4px; font-size: 10.5px; font-weight: 700; text-align: center; min-width: 140px; }}
</style>
</head>
<body>
  <div class=""header"">
    <div>
      <h1 class=""title"">{branchName}</h1>
      <div style=""font-size:10px; color:#64748b;"">ملف أعمال وإنجازات الموظف</div>
    </div>
    <div style=""text-align:left;"">
      <div class=""badge"">كشف أوامر الشغل المنجزة</div>
      <div style=""font-size:10px; color:#64748b; margin-top:4px;"">{(month.HasValue ? $"الفترة: {month.Value:D2}/{year}" : "كافة الفترات")}</div>
    </div>
  </div>

  <div class=""emp-box"">
    <div><span>اسم الموظف:</span><strong>{System.Net.WebUtility.HtmlEncode(emp.Name)}</strong></div>
    <div><span>المسمى الوظيفي:</span><strong>{System.Net.WebUtility.HtmlEncode(emp.JobTitle)}</strong></div>
    <div><span>الهاتف:</span><strong>{System.Net.WebUtility.HtmlEncode(emp.Phone ?? "—")}</strong></div>
    <div><span>الراتب الأساسي:</span><strong style=""font-variant-numeric: tabular-nums; unicode-bidi: plaintext;"">{emp.BaseSalary:0.00} {curr}</strong></div>
  </div>

  <div class=""kpi-row"">
    <div class=""kpi-card"">
      <span>إجمالي أوامر الشغل المنجزة</span>
      <strong>{totalJobs} أمر شغل</strong>
    </div>
    <div class=""kpi-card"">
      <span>إجمالي قيمة الخدمات المنفذة</span>
      <strong>{totalLabor:0.00} {curr}</strong>
    </div>
    <div class=""kpi-card"" style=""background:#f0fdf4; border-color:#bbf7d0;"">
      <span>إجمالي العمولات المستحقة</span>
      <strong style=""color:#15803d;"">+{totalComm:0.00} {curr}</strong>
    </div>
  </div>

  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th>رقم الأمر</th>
        <th>التاريخ</th>
        <th>الزبون</th>
        <th>الخدمات المنفذة</th>
        <th class=""left"">قيمة الخدمة</th>
        <th class=""left"">العمولة</th>
      </tr>
    </thead>
    <tbody>");
        if (groupedServices.Any())
        {
            int idx = 1;
            foreach (var g in groupedServices)
            {
                var jc = g.First().JobCard;
                string servicesStr = string.Join("، ", g.Select(s => s.ServiceName));
                decimal laborSum = g.Sum(s => s.Price);
                decimal commSum = g.Sum(s => s.CommissionAmount);

                sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td><strong>{System.Net.WebUtility.HtmlEncode(jc?.JobNumber ?? "—")}</strong></td>
  <td>{jc?.InsertDate:yyyy/MM/dd}</td>
  <td>{System.Net.WebUtility.HtmlEncode(jc?.CustomerName ?? "—")}</td>
  <td>{System.Net.WebUtility.HtmlEncode(servicesStr)}</td>
  <td class=""left"">{laborSum:0.00}</td>
  <td class=""left"" style=""color:#15803d; font-weight:700;"">+{commSum:0.00}</td>
</tr>");
            }
        }
        else
        {
            sb.Append(@"<tr><td colspan=""7"" class=""center"" style=""color:#94a3b8;"">لا توجد أوامر شغل منجزة مسجلة لهذا الموظف في هذه الفترة.</td></tr>");
        }
        sb.Append($@"</tbody>
  </table>

  <div class=""sigs"">
    <div class=""sig-col"">توقيع الموظف</div>
    <div class=""sig-col"">مدير الصالون</div>
    <div class=""sig-col"">اعتماد الإدارة</div>
  </div>
</body></html>");
        return sb.ToString();
    }

    [HttpGet("damage/{id:int}")]
    public async Task<IActionResult> DamagePdf(int id)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var doc = await _context.DamageDocuments
            .Include(d => d.Product)
            .Include(d => d.Batch)
            .FirstOrDefaultAsync(d => d.Id == id && d.BranchId == branchId && !d.IsDeleted);
        if (doc == null) return NotFound("سند التالف غير موجود");

        string curr = branch.Currency ?? "EGP";
        var model = new PdfDocumentModel
        {
            DocTitle = "سند إتلاف / تكهين مخزون",
            DocNumber = doc.DocumentNumber,
            DocDate = (await _clock.ToLocalAsync(branch.Id, doc.DamageDate)).ToString("yyyy-MM-dd HH:mm"),
            MetaPairs = new()
            {
                new("السبب", doc.Reason.ToString()),
                new("الصنف", doc.Product?.Name ?? "—"),
                new("كود الصنف", doc.Product?.SKU ?? "—"),
                new("الكمية التالفة", $"{doc.Quantity:0.##} {doc.Product?.Unit ?? "قطعة"}"),
                new("المسؤول", doc.CreatedByUserName ?? "—")
            },
            Totals = new()
            {
                new("إجمالي قيمة الخسارة (بالتكلفة)", $"{doc.TotalCostValue:0.00} {curr}")
            },
            Notes = doc.Notes
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"Damage_{doc.DocumentNumber}.pdf");
    }

    [HttpGet("report/{reportType}")]
    public async Task<IActionResult> ReportPdf(string reportType, [FromQuery] string? paperSize = "A4Landscape")
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var t = reportType.ToLowerInvariant();
        string curr = branch.Currency ?? "EGP";

        var model = new PdfDocumentModel { DocDate = _clock.UtcNow.ToString("yyyy-MM-dd"), PaperSize = paperSize, DocNumber = t.ToUpperInvariant() };

        if (t == "stock-valuation")
        {
            var prods = await _context.Products.Include(p => p.Category).Where(p => p.BranchId == branchId && !p.IsDeleted).ToListAsync();
            model.DocTitle = "تقرير جرد وتقييم المخزون";
            model.Columns = new() { new() { Header = "الكود" }, new() { Header = "الصنف" }, new() { Header = "التصنيف" }, new() { Header = "الكمية", Align = "center" }, new() { Header = "تكلفة الوحدة", Align = "center" }, new() { Header = "الإجمالي", Align = "left" } };
            model.Rows = prods.Select(p => new List<string> { p.SKU, p.Name, p.Category?.Name ?? "—", p.CurrentQuantity.ToString("0.##"), p.CostPrice.ToString("0.00"), (p.CurrentQuantity * p.CostPrice).ToString("0.00") }).ToList();
            model.Totals = new() { new("إجمالي قيمة المخزون بالتكلفة", $"{prods.Sum(p => p.CurrentQuantity * p.CostPrice):0.00} {curr}") };
        }
        else if (t == "damage")
        {
            var docs = await _context.DamageDocuments.Include(d => d.Product).Where(d => d.BranchId == branchId && !d.IsDeleted).OrderByDescending(d => d.DamageDate).Take(100).ToListAsync();
            model.DocTitle = "تقرير التالف والهالك ومنتهي الصلاحية";
            model.Columns = new() { new() { Header = "رقم السند" }, new() { Header = "الصنف" }, new() { Header = "التاريخ" }, new() { Header = "السبب" }, new() { Header = "القيمة", Align = "left" } };
            model.Rows = docs.Select(d => new List<string> { d.DocumentNumber, d.Product?.Name ?? "—", d.DamageDate.ToString("yyyy-MM-dd"), d.Reason.ToString(), d.TotalCostValue.ToString("0.00") }).ToList();
            model.Totals = new() { new("إجمالي الخسارة", $"{docs.Sum(d => d.TotalCostValue):0.00} {curr}") };
        }
        else
        {
            var clients = await _context.Clients.Where(c => c.BranchId == branchId && !c.IsDeleted).OrderByDescending(c => c.CurrentBalance).Take(150).ToListAsync();
            model.DocTitle = "تقرير أرصدة وذمم العملاء";
            model.Columns = new() { new() { Header = "العميل" }, new() { Header = "الهاتف" }, new() { Header = "الرصيد المستحق", Align = "left" } };
            model.Rows = clients.Select(c => new List<string> { c.Name, c.Phone, c.CurrentBalance.ToString("0.00") }).ToList();
            model.Totals = new() { new("إجمالي مستحقات العملاء", $"{clients.Where(c => c.CurrentBalance > 0).Sum(c => c.CurrentBalance):0.00} {curr}") };
        }

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"Report_{t}.pdf");
    }

    [HttpGet("stocktaking-sheet")]
    public async Task<IActionResult> StocktakingSheetPdf([FromQuery] int? categoryId = null, [FromQuery] string? paperSize = "A4Landscape")
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        string branchName = branch.Name ?? "الصالون";
        string curr = branch.Currency ?? "EGP";

        var query = _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Where(p => p.BranchId == branchId && !p.IsDeleted);

        if (categoryId.HasValue && categoryId.Value > 0)
            query = query.Where(p => p.CategoryId == categoryId.Value);

        var products = await query
            .OrderBy(p => p.Category != null ? p.Category.Name : "")
            .ThenBy(p => p.Name)
            .ToListAsync();

        bool isLandscape = (paperSize ?? "").Contains("Landscape", StringComparison.OrdinalIgnoreCase);
        var html = BuildStocktakingSheetHtml(branchName, products, curr, isLandscape);
        var bytes = await _pdf.RenderHtmlAsync(html, isLandscape ? "A4Landscape" : "A4", isLandscape);
        return PdfFile(bytes, $"استمارة_جرد_المخزون_{_clock.UtcNow:yyyyMMdd_HHmm}.pdf");
    }

    private string BuildStocktakingSheetHtml(string branchName, List<Product> products, string curr, bool isLandscape)
    {
        string sizeRule = isLandscape ? "A4 landscape" : "A4 portrait";
        string color = "#4338ca";
        var now = _clock.UtcNow;

        var sb = new System.Text.StringBuilder();
        sb.Append($@"<!DOCTYPE html>
<html lang=""ar"" dir=""rtl"">
<head>
<meta charset=""utf-8"" />
<style>
  @page {{ size: {sizeRule}; margin: 8mm; }}
  * {{ box-sizing: border-box; }}
  body {{
    font-family: 'Cairo', 'Segoe UI', Tahoma, 'Noto Sans Arabic', 'Noto Naskh Arabic', 'DejaVu Sans', Arial, sans-serif;
    color: #0f172a;
    margin: 0;
    padding: 0;
    font-size: 10px;
    line-height: 1.4;
  }}
  .header {{
    display: flex;
    justify-content: space-between;
    align-items: center;
    border-bottom: 2px solid {color};
    padding-bottom: 6px;
    margin-bottom: 10px;
  }}
  .title {{ font-size: 15px; font-weight: 800; color: {color}; margin: 0; }}
  .badge {{ background: {color}; color: #fff; padding: 3px 10px; border-radius: 6px; font-weight: 800; font-size: 11px; }}
  
  .meta-box {{
    display: grid;
    grid-template-columns: repeat(4, 1fr);
    gap: 8px;
    background: #f8fafc;
    border: 1px solid #e2e8f0;
    border-radius: 6px;
    padding: 8px 12px;
    margin-bottom: 10px;
    font-size: 9.5px;
  }}
  .meta-box div span {{ color: #64748b; display: block; }}
  .meta-box div strong {{ font-weight: 800; color: #1e293b; display: block; margin-top: 2px; font-size: 11px; }}

  table {{ width: 100%; border-collapse: collapse; margin-bottom: 12px; font-size: 9.5px; }}
  th {{ background: {color}; color: #fff; padding: 6px 6px; text-align: right; border: 1px solid {color}; font-weight: 700; }}
  th.center {{ text-align: center; }}
  th.left {{ text-align: left; }}
  td {{ border: 1px solid #cbd5e1; padding: 5px 6px; vertical-align: middle; }}
  td.center {{ text-align: center; }}
  td.left {{ text-align: left; font-variant-numeric: tabular-nums; unicode-bidi: plaintext; }}
  tr:nth-child(even) td {{ background: #f8fafc; }}

  .blank-box {{
    min-height: 22px;
    border: 1px dashed #94a3b8;
    background: #fff;
    border-radius: 3px;
    text-align: center;
    font-variant-numeric: tabular-nums; unicode-bidi: plaintext;
    font-size: 11px;
    font-weight: bold;
    padding: 2px;
  }}

  .sigs {{ display: flex; justify-content: space-around; margin-top: 25px; border-top: 1px dashed #cbd5e1; padding-top: 10px; page-break-inside: avoid; }}
  .sig-col {{ border-top: 1px solid #94a3b8; margin-top: 30px; padding-top: 4px; font-size: 10px; font-weight: 700; text-align: center; min-width: 150px; }}
</style>
</head>
<body>
  <div class=""header"">
    <div>
      <h1 class=""title"">{System.Net.WebUtility.HtmlEncode(branchName)}</h1>
      <div style=""font-size:9.5px; color:#64748b;"">إدارة المستودع والمخازن — استمارة الجرد الدوري والفعلي للأصناف</div>
    </div>
    <div style=""text-align:left;"">
      <div class=""badge"">استمارة جرد المخزون الفعلي (Stocktaking Sheet)</div>
      <div style=""font-size:9px; color:#64748b; margin-top:3px;"">تاريخ الطباعة: {now:yyyy/MM/dd HH:mm}</div>
    </div>
  </div>

  <div class=""meta-box"">
    <div><span>مرجع الجرد:</span><strong>AUDIT-{now:yyyyMMdd-HHmm}</strong></div>
    <div><span>عدد الأصناف المدرجة:</span><strong>{products.Count} صنف</strong></div>
    <div><span>أمين المخزن المسؤول:</span><strong>........................................</strong></div>
    <div><span>رئيس لجنة الجرد:</span><strong>........................................</strong></div>
  </div>

  <table>
    <thead>
      <tr>
        <th style=""width:25px;"" class=""center"">#</th>
        <th style=""width:80px;"">كود الصنف (SKU)</th>
        <th>اسم الصنف ومواصفاته</th>
        <th style=""width:90px;"">التصنيف</th>
        <th style=""width:70px;"">مكان الرف</th>
        <th style=""width:50px;"" class=""center"">الوحدة</th>
        <th style=""width:75px;"" class=""center"">رصيد السيستم</th>
        <th style=""width:85px;"" class=""center"">العد الفعلي (مكتوب)</th>
        <th style=""width:75px;"" class=""center"">الفارق (+ / -)</th>
        <th style=""width:120px;"">ملاحظات الفحص / التلف</th>
      </tr>
    </thead>
    <tbody>");

        int idx = 1;
        foreach (var p in products)
        {
            sb.Append($@"<tr>
  <td class=""center"">{idx++}</td>
  <td class=""left font-mono""><strong>{System.Net.WebUtility.HtmlEncode(p.SKU)}</strong></td>
  <td>
    <strong>{System.Net.WebUtility.HtmlEncode(p.Name)}</strong>
    {(string.IsNullOrWhiteSpace(p.Barcode) ? "" : $"<div style=\"font-size:8px; color:#64748b; font-variant-numeric: tabular-nums; unicode-bidi: plaintext;\">باركوود: {System.Net.WebUtility.HtmlEncode(p.Barcode)}</div>")}
  </td>
  <td>{System.Net.WebUtility.HtmlEncode(p.Category?.Name ?? "عام")}</td>
  <td>{System.Net.WebUtility.HtmlEncode(p.DefaultShelfLocation ?? "—")}</td>
  <td class=""center"">{System.Net.WebUtility.HtmlEncode(p.Unit ?? "قطعة")}</td>
  <td class=""center"" style=""font-weight:bold; font-size:11px;"">{p.CurrentQuantity:0.##}</td>
  <td class=""center""><div class=""blank-box""></div></td>
  <td class=""center""><div class=""blank-box""></div></td>
  <td><div style=""min-height:18px; border-bottom:1px dotted #cbd5e1;""></div></td>
</tr>");
        }

        sb.Append($@"</tbody>
  </table>

  <div class=""sigs"">
    <div class=""sig-col"">توقيع وإقرار أمين المخزن<br/><span style=""font-size:8.5px; color:#64748b; font-weight:normal;"">أقر بصحة الأرصدة الفعلية أعلاه</span></div>
    <div class=""sig-col"">توقيع مدقق / لجنة الجرد<br/><span style=""font-size:8.5px; color:#64748b; font-weight:normal;"">تم العد الفعلي والمطابقة بالصالون</span></div>
    <div class=""sig-col"">اعتماد الإدارة / مدير المركز<br/><span style=""font-size:8.5px; color:#64748b; font-weight:normal;"">الموافقة على نتائج الجرد والتسوية</span></div>
  </div>
</body></html>");
        return sb.ToString();
    }
}
