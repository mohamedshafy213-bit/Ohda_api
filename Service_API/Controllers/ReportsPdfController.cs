using Entities.Models.Databases;
using Entities.Models.Enums;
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

    public ReportsPdfController(RepositoryContext context, PdfRenderService pdf)
    {
        _context = context;
        _pdf = pdf;
    }

    private int GetBranchId()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        var claim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return int.TryParse(claim, out var bId) && bId > 0 ? bId : 1;
    }

    private async Task<Entities.Models.Tables.Branch> GetBranchAsync(int branchId)
    {
        return await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId)
            ?? new Entities.Models.Tables.Branch { Id = branchId, Name = "مركز الصيانة", Currency = "EGP" };
    }

    private FileContentResult PdfFile(byte[] bytes, string fileName) =>
        File(bytes, "application/pdf", fileName);

    [HttpGet("jobcard/{id:int}")]
    public async Task<IActionResult> JobCardPdf(int id, [FromQuery] string? paperSize = null)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var jc = await _context.JobCards
            .Include(j => j.Client)
            .Include(j => j.Vehicle)
            .Include(j => j.Booking!).ThenInclude(b => b.Technician)
            .Include(j => j.Services.Where(s => !s.IsDeleted))
            .Include(j => j.Products.Where(p => !p.IsDeleted))
            .FirstOrDefaultAsync(j => j.Id == id && j.BranchId == branchId && !j.IsDeleted);
        if (jc == null) return NotFound();

        string curr = branch.Currency ?? "EGP";
        var model = new PdfDocumentModel
        {
            DocTitle = branch.InvoiceTitle ?? "فاتورة صيانة وأمر شغل",
            DocNumber = jc.JobNumber,
            DocDate = (jc.InsertDate ?? DateTime.UtcNow).ToString("yyyy-MM-dd HH:mm"),
            PaperSize = paperSize,
            QrToken = jc.DocumentToken,
            ShowCarBlock = branch.ShowCarDetails,
            ShowMechanicBlock = branch.ShowMechanic,
            MetaPairs = new()
            {
                new("العميل", jc.Client?.Name ?? jc.CustomerName),
                new("الهاتف", jc.Client?.Phone ?? jc.CustomerPhone),
                new("السيارة", jc.CarModel),
                new("اللوحة", jc.CarPlate),
                new("الفني المسؤول", jc.Booking?.Technician?.Name ?? "—"),
                new("العدّاد (كم)", (jc.Odometer ?? 0).ToString())
            },
            Columns = new()
            {
                new() { Header = "النوع", Align = "right" },
                new() { Header = "البند / البيان", Align = "right" },
                new() { Header = "الكمية", Align = "center" },
                new() { Header = "السعر", Align = "center" },
                new() { Header = "الإجمالي", Align = "left" }
            },
            Rows = jc.Services.Select(s => new List<string>
                { "خدمة", s.ServiceName, "1", s.Price.ToString("0.00"), s.Price.ToString("0.00") })
                .Concat(jc.Products.Select(p => new List<string>
                { "قطعة غيار", p.ProductName, p.Quantity.ToString("0.##"), p.UnitPrice.ToString("0.00"), (p.Quantity * p.UnitPrice).ToString("0.00") }))
                .ToList(),
            Totals = new()
            {
                new("المجموع الفرعي", $"{jc.SubTotal:0.00} {curr}"),
                new("الخصم", $"{jc.Discount:0.00} {curr}"),
                new("الإجمالي المستحق", $"{jc.TotalAmount:0.00} {curr}"),
                new("المدفوع", $"{jc.PaidAmount:0.00} {curr}"),
                new("المتبقي", $"{jc.RemainingBalance:0.00} {curr}")
            },
            Notes = jc.Notes
        };

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"JobCard_{jc.JobNumber}.pdf");
    }

    [HttpGet("pos/{id:int}")]
    public async Task<IActionResult> PosReceiptPdf(int id, [FromQuery] string? paperSize = "Thermal80mm")
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var inv = await _context.PosInvoices
            .Include(i => i.Client)
            .Include(i => i.Items).ThenInclude(it => it.Product)
            .FirstOrDefaultAsync(i => i.Id == id && i.BranchId == branchId && !i.IsDeleted);
        if (inv == null) return NotFound();

        string curr = branch.Currency ?? "EGP";
        var model = new PdfDocumentModel
        {
            DocTitle = "إيصال مبيعات نقطة البيع (POS)",
            DocNumber = inv.InvoiceNumber,
            DocDate = inv.InvoiceDate.ToString("yyyy-MM-dd HH:mm"),
            PaperSize = paperSize ?? "Thermal80mm",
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
            DocDate = ret.ReturnDate.ToString("yyyy-MM-dd HH:mm"),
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
            DocDate = est.InsertDate?.ToString("yyyy-MM-dd") ?? DateTime.UtcNow.ToString("yyyy-MM-dd"),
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
    public async Task<IActionResult> CashClosingPdf(int id, [FromQuery] string? paperSize = "Thermal80mm")
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var dc = await _context.DailyClosings.Include(c => c.Account).FirstOrDefaultAsync(c => c.Id == id && c.BranchId == branchId && !c.IsDeleted);
        if (dc == null) return NotFound();

        string curr = branch.Currency ?? "EGP";
        var model = new PdfDocumentModel
        {
            DocTitle = "تقرير تقفيل وردية درج النقدية",
            DocNumber = $"SHIFT-{dc.Id}",
            DocDate = (dc.ClosedAt ?? dc.ClosingDate).ToString("yyyy-MM-dd HH:mm"),
            PaperSize = paperSize ?? "Thermal80mm",
            MetaPairs = new()
            {
                new("الخزينة", dc.Account?.Name ?? "درج الكاش"),
                new("فتحها", dc.OpenedByUserName ?? "—"),
                new("قفلها", dc.ClosedByUserName ?? "—")
            },
            Totals = new()
            {
                new("رصيد البداية", $"{dc.OpeningBalance:0.00} {curr}"),
                new("إجمالي الداخل", $"{dc.TotalCashIn:0.00} {curr}"),
                new("إجمالي الخارج", $"{dc.TotalCashOut:0.00} {curr}"),
                new("الرصيد المتوقع", $"{dc.ExpectedCash:0.00} {curr}"),
                new("الجرد الفعلي", $"{dc.ActualCash:0.00} {curr}"),
                new("العجز / الزيادة", $"{dc.Difference:0.00} {curr}")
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
            DocDate = item.PaymentDate?.ToString("yyyy-MM-dd") ?? DateTime.UtcNow.ToString("yyyy-MM-dd"),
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
    public async Task<IActionResult> MonthClosingPdf(int year, int month)
    {
        int branchId = GetBranchId();
        var branch = await GetBranchAsync(branchId);
        var mc = await _context.MonthClosings.FirstOrDefaultAsync(m => m.BranchId == branchId && m.Year == year && m.Month == month && !m.IsDeleted);

        string curr = branch.Currency ?? "EGP";
        PdfDocumentModel model;

        if (mc != null)
        {
            model = new PdfDocumentModel
            {
                DocTitle = $"التقرير المالي الشهري — {month:D2}/{year} (معتمد ومغلق)",
                DocNumber = $"MC-{year}{month:D2}",
                DocDate = mc.ClosedAt.ToString("yyyy-MM-dd"),
                MetaPairs = new()
                {
                    new("الشهر", $"{month}/{year}"),
                    new("حالة الإغلاق", "معتمد ومغلق"),
                    new("تم التقفيل بواسطة", mc.ClosedByUserName ?? "—"),
                    new("التحصيل الفعلي", $"{mc.TotalCollected:0.00} {curr}")
                },
                Columns = new()
                {
                    new() { Header = "البند المالي", Align = "right" },
                    new() { Header = "القيمة", Align = "left" }
                },
                Rows = new()
                {
                    new() { "إجمالي الفواتير والمبيعات", $"{mc.TotalInvoiced:0.00} {curr}" },
                    new() { "تكلفة قطع الغيار المستهلكة", $"-{mc.EstimatedPartsCost:0.00} {curr}" },
                    new() { "مرتجعات العملاء", $"-{mc.TotalClientReturns:0.00} {curr}" },
                    new() { "المصروفات العامة والتشغيلية", $"-{mc.TotalExpenses:0.00} {curr}" },
                    new() { "صافي الربح الفعلي", $"{mc.NetProfit:0.00} {curr}" },
                    new() { "قيمة المخزون عند الإغلاق", $"{mc.StockValueAtClosing:0.00} {curr}" }
                },
                Totals = new()
                {
                    new("إجمالي الإيرادات", $"{mc.TotalInvoiced:0.00} {curr}"),
                    new("إجمالي التحصيل", $"{mc.TotalCollected:0.00} {curr}"),
                    new("صافي الربح الفعلي", $"{mc.NetProfit:0.00} {curr}")
                },
                Notes = mc.Notes
            };
        }
        else
        {
            // Dynamic Live Preview for the month (never returns 404)
            var jobs = await _context.JobCards
                .Include(j => j.Products)
                .Where(j => j.BranchId == branchId && !j.IsDeleted && j.Status != JobCardStatus.Cancelled &&
                            j.InsertDate.HasValue && j.InsertDate.Value.Month == month && j.InsertDate.Value.Year == year)
                .ToListAsync();

            var posInvoices = await _context.PosInvoices
                .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                            p.InsertDate.HasValue && p.InsertDate.Value.Month == month && p.InsertDate.Value.Year == year)
                .ToListAsync();

            decimal totalInvoiced = jobs.Sum(j => j.TotalAmount) + posInvoices.Sum(p => p.TotalAmount);
            decimal totalCollected = jobs.Sum(j => j.PaidAmount) + posInvoices.Sum(p => p.PaidAmount);
            decimal totalUnpaid = jobs.Sum(j => j.RemainingBalance) + posInvoices.Sum(p => Math.Max(0, p.NetAmount - p.PaidAmount));
            decimal partsCost = jobs.SelectMany(j => j.Products).Sum(p => p.Quantity * p.CostPrice);

            var expenses = await _context.Expenses
                .Where(e => e.BranchId == branchId && !e.IsDeleted && e.ExpenseDate.Month == month && e.ExpenseDate.Year == year)
                .ToListAsync();
            decimal totalExpenses = expenses.Sum(e => e.Amount);

            var returns = await _context.ProductReturns
                .Where(r => r.BranchId == branchId && !r.IsDeleted && r.ReturnType == ProductReturnType.ClientReturn &&
                            r.ReturnDate.Month == month && r.ReturnDate.Year == year)
                .ToListAsync();
            decimal totalReturns = returns.Sum(r => r.TotalAmount);

            decimal netProfit = totalInvoiced - partsCost - totalExpenses - totalReturns;

            decimal stockVal = await _context.Products
                .Where(p => p.BranchId == branchId && !p.IsDeleted)
                .SumAsync(p => p.CurrentQuantity * p.CostPrice);

            model = new PdfDocumentModel
            {
                DocTitle = $"التقرير المالي الشهري — {month:D2}/{year} (معاينة حية)",
                DocNumber = $"MC-PREVIEW-{year}{month:D2}",
                DocDate = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm"),
                MetaPairs = new()
                {
                    new("الشهر", $"{month}/{year}"),
                    new("حالة الإغلاق", "جاري العمل (معاينة حية قبل الإقفال)"),
                    new("التحصيل النقدي الحالي", $"{totalCollected:0.00} {curr}"),
                    new("المبالغ الآجلة غير المحصلة", $"{totalUnpaid:0.00} {curr}")
                },
                Columns = new()
                {
                    new() { Header = "البند المالي", Align = "right" },
                    new() { Header = "القيمة الحالية", Align = "left" }
                },
                Rows = new()
                {
                    new() { "إجمالي الفواتير والمبيعات (صيانة + POS)", $"{totalInvoiced:0.00} {curr}" },
                    new() { "تكلفة قطع الغيار المستهلكة", $"-{partsCost:0.00} {curr}" },
                    new() { "مرتجعات العملاء", $"-{totalReturns:0.00} {curr}" },
                    new() { "المصروفات العامة والتشغيلية", $"-{totalExpenses:0.00} {curr}" },
                    new() { "صافي الربح التقديري", $"{netProfit:0.00} {curr}" },
                    new() { "قيمة المخزون الإجمالية الحالية", $"{stockVal:0.00} {curr}" }
                },
                Totals = new()
                {
                    new("إجمالي الفواتير", $"{totalInvoiced:0.00} {curr}"),
                    new("إجمالي المحصل", $"{totalCollected:0.00} {curr}"),
                    new("صافي الربح التقديري", $"{netProfit:0.00} {curr}")
                },
                Notes = "هذا التقرير يمثل معاينة حية للأرقام المالية الخاصة بالشهر المحدد ويمكن اعتماده وإغلاقه من شاشة تقفيل الشهر."
            };
        }

        var bytes = await _pdf.RenderPdfAsync(branch, model);
        return PdfFile(bytes, $"MonthClosing_{year}_{month:D2}.pdf");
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
            DocDate = doc.DamageDate.ToString("yyyy-MM-dd HH:mm"),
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

        var model = new PdfDocumentModel { DocDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), PaperSize = paperSize, DocNumber = t.ToUpperInvariant() };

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
}
