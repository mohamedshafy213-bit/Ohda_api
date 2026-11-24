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
        var term = q.Trim().ToLower();
        var results = new List<QuickSearchResultItem>();

        // 1. Clients & Cars
        var clients = await _context.Clients
            .Where(c => c.BranchId == branchId && !c.IsDeleted &&
                (c.Name.ToLower().Contains(term) ||
                 c.Phone.Contains(term) ||
                 (c.CarPlate != null && c.CarPlate.ToLower().Contains(term))))
            .Take(5)
            .Select(c => new QuickSearchResultItem
            {
                Category = "العملاء والمركبات",
                Title = c.Name,
                Subtitle = $"{c.Phone} • لوحة: {c.CarPlate ?? "بدون"}",
                Type = "client",
                Route = "/ohda/clients",
                ReferenceId = c.Id.ToString()
            })
            .ToListAsync();
        results.AddRange(clients);

        // 2. Job Cards
        var jobs = await _context.JobCards
            .Where(j => j.BranchId == branchId && !j.IsDeleted &&
                (j.JobNumber.ToLower().Contains(term) ||
                 j.CustomerName.ToLower().Contains(term) ||
                 j.CarPlate.ToLower().Contains(term)))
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

        // 3. Products
        var products = await _context.Products
            .Include(p => p.Category)
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                (p.Name.ToLower().Contains(term) ||
                 p.SKU.ToLower().Contains(term) ||
                 (p.Barcode != null && p.Barcode.ToLower().Contains(term))))
            .Take(5)
            .Select(p => new QuickSearchResultItem
            {
                Category = "الأصناف والمخزون",
                Title = p.Name,
                Subtitle = $"كود: {p.SKU} • رصيد: {p.CurrentQuantity} {p.Unit} • سعر: {p.UnitPrice} ج.م",
                Type = "product",
                Route = "/ohda/products",
                ReferenceId = p.Id.ToString()
            })
            .ToListAsync();
        results.AddRange(products);

        // 4. POS Invoices
        var posInvoices = await _context.PosInvoices
            .Include(p => p.Client)
            .Where(p => p.BranchId == branchId && !p.IsDeleted &&
                (p.InvoiceNumber.ToLower().Contains(term) ||
                 (p.Client != null && p.Client.Name.ToLower().Contains(term))))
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
                (b.BookingNumber.ToLower().Contains(term) ||
                 (b.Client != null && b.Client.Name.ToLower().Contains(term))))
            .Take(4)
            .Select(b => new QuickSearchResultItem
            {
                Category = "الحجوزات",
                Title = b.BookingNumber,
                Subtitle = $"{b.Client!.Name} • {b.BookingDate:yyyy-MM-dd} {b.StartTime}",
                Type = "booking",
                Route = "/ohda/todays-board",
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
