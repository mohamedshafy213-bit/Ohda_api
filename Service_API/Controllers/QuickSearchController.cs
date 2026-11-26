using System.Security.Claims;
using Contracts.Responses;
using Entities.Models.Databases;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class QuickSearchController : ControllerBase
{
    private readonly RepositoryContext _context;

    public QuickSearchController(RepositoryContext context)
    {
        _context = context;
    }

    private int GetUserBranchId()
    {
        if (Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal.FirstOrDefault(), out var hId) && hId > 0)
            return hId;
        var claim = User.FindFirst("BranchId")?.Value;
        if (int.TryParse(claim, out var cId) && cId > 0)
            return cId;
        return 1;
    }

    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string? q)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
        {
            return Ok(new ListOfObjectsResponseModel<QuickSearchResultItem>
            {
                IsDone = true,
                Objects = new List<QuickSearchResultItem>()
            });
        }

        var branchId = GetUserBranchId();
        var term = q.Trim();
        var termLower = term.ToLower();
        var normTerm = Service_API.Helpers.ArabicNormalizer.Normalize(term);
        var results = new List<QuickSearchResultItem>();

        // 0. Exact QR Token Lookup (Strict branch isolation - finds nothing if from another branch)
        var qrJob = await _context.JobCards.AsNoTracking()
            .FirstOrDefaultAsync(j => j.BranchId == branchId && !j.IsDeleted && j.DocumentToken == term);
        if (qrJob != null)
        {
            results.Add(new QuickSearchResultItem
            {
                Category = "مسح رمز QR فاتورة",
                Title = $"أمر شغل #{qrJob.JobNumber}",
                Subtitle = $"{qrJob.CustomerName} • إجمالي: {qrJob.TotalAmount:N2} ج.م (اضغط لفتح المرتجع أو الفاتورة)",
                Type = "job",
                Route = $"/ohda/returns?token={Uri.EscapeDataString(qrJob.DocumentToken)}",
                ReferenceId = qrJob.Id.ToString()
            });
        }

        var qrPos = await _context.PosInvoices.AsNoTracking().Include(p => p.Client)
            .FirstOrDefaultAsync(p => p.BranchId == branchId && !p.IsDeleted && p.DocumentToken == term);
        if (qrPos != null)
        {
            results.Add(new QuickSearchResultItem
            {
                Category = "مسح رمز QR إيصال POS",
                Title = $"إيصال #{qrPos.InvoiceNumber}",
                Subtitle = $"{qrPos.Client?.Name ?? "عميل نقدي"} • صافي: {qrPos.NetAmount:N2} ج.م",
                Type = "pos",
                Route = $"/ohda/returns?token={Uri.EscapeDataString(qrPos.DocumentToken)}",
                ReferenceId = qrPos.Id.ToString()
            });
        }

        // 0.b Exact / Partial Serial Number Search
        var serialMatches = await _context.ProductItems.AsNoTracking()
            .Include(pi => pi.Product)
            .Where(pi => pi.BranchId == branchId && !pi.IsDeleted && pi.SerialNumber.ToLower().Contains(termLower))
            .Take(5)
            .ToListAsync();

        foreach (var sn in serialMatches)
        {
            string route = sn.Status == Entities.Models.Enums.ProductItemStatus.Exited
                ? $"/ohda/returns?serial={Uri.EscapeDataString(sn.SerialNumber)}"
                : "/ohda/products";
            string statusText = sn.Status == Entities.Models.Enums.ProductItemStatus.Exited ? "مباع — اضغط لفتح فاتورة البيع/المرتجع" : "متاح بالمخزن";
            results.Add(new QuickSearchResultItem
            {
                Category = "أرقام تسلسلية (Serials)",
                Title = $"سيريال: {sn.SerialNumber} — {sn.Product?.Name ?? ""}",
                Subtitle = statusText,
                Type = "product",
                Route = route,
                ReferenceId = sn.ProductId.ToString()
            });
        }

        // 1. Clients & Cars (Arabic-normalized)
        var allClients = await _context.Clients.AsNoTracking()
            .Where(c => c.BranchId == branchId && !c.IsDeleted)
            .ToListAsync();
        var clients = allClients
            .Where(c => Service_API.Helpers.ArabicNormalizer.Normalize(c.Name).Contains(normTerm) ||
                        c.Phone.Contains(term) ||
                        (c.CarPlate != null && Service_API.Helpers.ArabicNormalizer.Normalize(c.CarPlate).Contains(normTerm)))
            .Take(5)
            .Select(c => new QuickSearchResultItem
            {
                Category = "العملاء والمركبات",
                Title = c.Name,
                Subtitle = $"{c.Phone} • لوحة: {c.CarPlate ?? "بدون"}",
                Type = "client",
                Route = "/ohda/clients",
                ReferenceId = c.Id.ToString()
            });
        results.AddRange(clients);

        // 2. Job Cards
        var jobs = await _context.JobCards
            .Where(j => j.BranchId == branchId && !j.IsDeleted &&
                (j.JobNumber.ToLower().Contains(termLower) ||
                 j.CustomerName.ToLower().Contains(termLower) ||
                 j.CarPlate.ToLower().Contains(termLower)))
            .Take(5)
            .Select(j => new QuickSearchResultItem
            {
                Category = "أوامر الشغل",
                Title = j.JobNumber,
                Subtitle = $"{j.CustomerName} • لوحة: {j.CarPlate} • {(j.Status == Entities.Models.Enums.JobCardStatus.Open ? "قيد العمل" : "منتهي")}",
                Type = "job",
                Route = "/ohda/jobs",
                ReferenceId = j.Id.ToString()
            })
            .ToListAsync();
        results.AddRange(jobs);

        // 3. Products (Arabic-normalized)
        var allProducts = await _context.Products.AsNoTracking()
            .Where(p => p.BranchId == branchId && !p.IsDeleted)
            .ToListAsync();
        var products = allProducts
            .Where(p => Service_API.Helpers.ArabicNormalizer.Normalize(p.Name).Contains(normTerm) ||
                        p.SKU.ToLower().Contains(termLower) ||
                        (p.Barcode != null && p.Barcode.ToLower().Contains(termLower)))
            .Take(5)
            .Select(p => new QuickSearchResultItem
            {
                Category = "الأصناف والمخزون",
                Title = p.Name,
                Subtitle = $"كود: {p.SKU} • رصيد: {p.CurrentQuantity} {p.Unit} • سعر: {p.UnitPrice} ج.م",
                Type = "product",
                Route = "/ohda/products",
                ReferenceId = p.Id.ToString()
            });
        results.AddRange(products);

        // 4. POS Invoices
        var posInvoices = await _context.PosInvoices
            .Include(p => p.Client)
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                (p.InvoiceNumber.ToLower().Contains(termLower) ||
                 (p.Client != null && p.Client.Name.ToLower().Contains(termLower))))
            .Take(4)
            .Select(p => new QuickSearchResultItem
            {
                Category = "فواتير نقطة البيع (POS)",
                Title = p.InvoiceNumber,
                Subtitle = $"{(p.Client != null ? p.Client.Name : "عميل نقدي")} • إجمالي: {p.TotalAmount} ج.م",
                Type = "pos",
                Route = "/ohda/pos",
                ReferenceId = p.Id.ToString()
            })
            .ToListAsync();
        results.AddRange(posInvoices);

        // 5. Bookings
        var bookings = await _context.Bookings
            .Include(b => b.Client)
            .Where(b => b.BranchId == branchId && !b.IsDeleted &&
                (b.BookingNumber.ToLower().Contains(termLower) ||
                 (b.Client != null && b.Client.Name.ToLower().Contains(termLower))))
            .Take(4)
            .Select(b => new QuickSearchResultItem
            {
                Category = "الحجوزات",
                Title = b.BookingNumber,
                Subtitle = $"{b.Client!.Name} • {b.BookingDate:yyyy-MM-dd} {b.StartTime}",
                Type = "booking",
                Route = "/ohda/bookings-calendar",
                ReferenceId = b.Id.ToString()
            })
            .ToListAsync();
        results.AddRange(bookings);

        return Ok(new ListOfObjectsResponseModel<QuickSearchResultItem>
        {
            IsDone = true,
            ReturnMessage = $"تم العثور على {results.Count} نتيجة",
            Objects = results
        });
    }
}

public class QuickSearchResultItem
{
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Route { get; set; } = string.Empty;
    public string ReferenceId { get; set; } = string.Empty;
}
