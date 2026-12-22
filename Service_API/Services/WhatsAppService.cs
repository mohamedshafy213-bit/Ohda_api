using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Contracts.DTOs.WhatsApp;
using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Service_API.Services;

public class WhatsAppService : IWhatsAppService
{
    private readonly RepositoryContext _context;
    private readonly IOutboxService _outbox;
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<WhatsAppService> _logger;

    public WhatsAppService(
        RepositoryContext context,
        IOutboxService outbox,
        IConfiguration config,
        IHttpClientFactory httpClientFactory,
        ILogger<WhatsAppService> logger)
    {
        _context = context;
        _outbox = outbox;
        _config = config;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public string NormalizePhone(string rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone)) return string.Empty;

        // Keep only digits
        var digits = Regex.Replace(rawPhone, @"[^\d]", "");

        // If Egyptian number like 010..., 011..., 012..., 015...
        if (digits.StartsWith("01") && digits.Length == 11)
        {
            digits = "2" + digits; // 2010...
        }
        else if (digits.StartsWith("00"))
        {
            digits = digits.Substring(2);
        }
        else if (digits.StartsWith("05") && digits.Length == 10)
        {
            digits = "966" + digits.Substring(1); // Saudi Arabia
        }

        return digits;
    }

    public string BuildWhatsAppUrl(string normalizedPhone, string message)
    {
        if (string.IsNullOrWhiteSpace(normalizedPhone)) return string.Empty;
        var encoded = Uri.EscapeDataString(message);
        return $"https://wa.me/{normalizedPhone}?text={encoded}";
    }

    private string GetPublicBaseUrl(string? publicBaseUrl)
    {
        if (!string.IsNullOrWhiteSpace(publicBaseUrl))
            return publicBaseUrl.TrimEnd('/');

        var cfg = _config["App:PublicBaseUrl"] ?? _config["ApplicationUrl"] ?? "http://localhost:5146";
        return cfg.TrimEnd('/');
    }

    // ==========================================
    // 1. Booking Reminder (تذكير الحجز)
    // ==========================================

    public async Task<WhatsAppPreviewDto> GetBookingReminderPreviewAsync(int bookingId, int branchId)
    {
        var booking = await _context.Bookings
            .AsNoTracking()
            .Include(b => b.Client)
            .Include(b => b.Vehicle)
            .Include(b => b.Bay)
            .Include(b => b.Services).ThenInclude(s => s.WorkshopService)
            .FirstOrDefaultAsync(b => b.Id == bookingId && b.BranchId == branchId && !b.IsDeleted);

        if (booking == null)
            throw new Exception("الحجز غير موجود.");

        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId)
            ?? new Branch { Name = "مركز الصيانة", Currency = "ج.م" };

        var clientName = booking.Client?.Name ?? "عميلنا العزيز";
        var phone = NormalizePhone(booking.Client?.Phone ?? "");
        var carPlate = booking.Vehicle?.PlateNumber ?? "غير مسجل";
        var carModel = $"{booking.Vehicle?.Brand} {booking.Vehicle?.Model}".Trim();
        if (string.IsNullOrWhiteSpace(carModel)) carModel = "سيارتكم";

        var servicesList = booking.Services.Any()
            ? string.Join("، ", booking.Services.Select(s => s.WorkshopService?.Name ?? "خدمة صيانة"))
            : "فحص وصيانة عامة";

        var dateStr = booking.BookingDate.ToString("yyyy/MM/dd");
        var timeStr = booking.StartTime.ToString(@"hh\:mm");
        var workshopName = branch.Name;
        var branchPhone = branch.ContactPhone ?? branch.Name;
        var branchAddress = branch.Address ?? "";

        var msg = $"مرحباً بك أستاذ/ة {clientName}\n" +
                  $"نود تذكيرك بموعد حجز صيانة سيارتكم ({carPlate} - {carModel}) في {workshopName}.\n" +
                  $"- التاريخ: {dateStr}\n" +
                  $"- الموعد: {timeStr} (منطقة العمل: {booking.Bay?.Name ?? "ورشة الصيانة"})\n" +
                  $"- الخدمات المطلوبة: {servicesList}\n";

        if (!string.IsNullOrWhiteSpace(branchAddress))
        {
            msg += $"- العنوان: {branchAddress}\n";
        }

        msg += $"\nنسعد بلقائكم وفي حال الرغبة في التعديل يرجى الاتصال بنا على: {branchPhone}.";

        var waUrl = BuildWhatsAppUrl(phone, msg);

        return new WhatsAppPreviewDto
        {
            ReferenceId = booking.Id,
            ReferenceType = "Booking",
            ClientName = clientName,
            Phone = phone,
            MessageText = msg,
            WhatsAppUrl = waUrl
        };
    }

    public async Task<WhatsAppSendResult> SendBookingReminderAsync(int bookingId, int branchId)
    {
        var preview = await GetBookingReminderPreviewAsync(bookingId, branchId);

        // Update booking reminder stamp
        var booking = await _context.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId && b.BranchId == branchId);
        if (booking != null)
        {
            booking.ReminderSentAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        // Queue event in Outbox
        await _outbox.QueueEventAsync("WhatsAppBookingReminder", new
        {
            BookingId = bookingId,
            Phone = preview.Phone,
            ClientName = preview.ClientName,
            Message = preview.MessageText,
            Url = preview.WhatsAppUrl
        }, branchId);

        // Optional dispatch to external gateway
        var dispatchResult = await TryDispatchToGatewayAsync(preview.Phone, preview.MessageText, null, branchId);

        return new WhatsAppSendResult
        {
            Success = true,
            ReturnMessage = dispatchResult.DispatchedViaApi
                ? "تم إرسال تذكير الحجز للعميل عبر واتساب تلقائياً بنجاح."
                : "تم تجهيز رسالة التذكير ورابط الواتساب المباشر بنجاح.",
            RecipientPhone = preview.Phone,
            RecipientName = preview.ClientName,
            MessageText = preview.MessageText,
            WhatsAppUrl = preview.WhatsAppUrl,
            MessageType = "BookingReminder",
            SentAt = DateTime.UtcNow
        };
    }

    // ==========================================
    // 2. Car Ready Notification (اكتمال الصيانة)
    // ==========================================

    public async Task<WhatsAppPreviewDto> GetCarReadyPreviewAsync(int jobCardId, int branchId)
    {
        var jc = await _context.JobCards
            .AsNoTracking()
            .Include(j => j.Client)
            .Include(j => j.Vehicle)
            .FirstOrDefaultAsync(j => j.Id == jobCardId && j.BranchId == branchId && !j.IsDeleted);

        if (jc == null)
            throw new Exception("أمر الشغل غير موجود.");

        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId)
            ?? new Branch { Name = "مركز الصيانة", Currency = "ج.م" };

        var clientName = !string.IsNullOrWhiteSpace(jc.CustomerName) ? jc.CustomerName : (jc.Client?.Name ?? "عميلنا العزيز");
        var phone = NormalizePhone(!string.IsNullOrWhiteSpace(jc.CustomerPhone) ? jc.CustomerPhone : (jc.Client?.Phone ?? ""));
        var carPlate = !string.IsNullOrWhiteSpace(jc.CarPlate) ? jc.CarPlate : (jc.Vehicle?.PlateNumber ?? "");
        var carModel = !string.IsNullOrWhiteSpace(jc.CarModel) ? jc.CarModel : $"{jc.Vehicle?.Brand} {jc.Vehicle?.Model}".Trim();
        if (string.IsNullOrWhiteSpace(carModel)) carModel = "سيارتكم";

        var workshopName = branch.Name;
        var currency = branch.Currency ?? "ج.م";
        var branchPhone = branch.ContactPhone ?? branch.Name;

        var msg = $"عزيزنا العميل {clientName}\n" +
                  $"يسعدنا إبلاغكم بأنه تم الانتهاء من صيانة وفحص سيارتكم ({carPlate} - {carModel}) بنجاح.\n" +
                  $"- أمر شغل رقم: #{jc.JobNumber}\n" +
                  $"- سيارتكم جاهزة للاستلام الآن بمركز {workshopName}.\n" +
                  $"- إجمالي الفاتورة: {jc.TotalAmount:0.00} {currency}\n" +
                  $"- المتبقي للدفع: {jc.RemainingBalance:0.00} {currency}\n\n" +
                  $"نشكركم على ثقتكم بنا، ويسعدنا دائماً خدمتكم!\n" +
                  $"للاستفسار: {branchPhone}";

        var waUrl = BuildWhatsAppUrl(phone, msg);

        return new WhatsAppPreviewDto
        {
            ReferenceId = jc.Id,
            ReferenceType = "JobCard",
            ClientName = clientName,
            Phone = phone,
            MessageText = msg,
            WhatsAppUrl = waUrl
        };
    }

    public async Task<WhatsAppSendResult> SendCarReadyNotificationAsync(int jobCardId, int branchId)
    {
        var preview = await GetCarReadyPreviewAsync(jobCardId, branchId);

        // Queue event in Outbox
        await _outbox.QueueEventAsync("WhatsAppCarReady", new
        {
            JobCardId = jobCardId,
            Phone = preview.Phone,
            ClientName = preview.ClientName,
            Message = preview.MessageText,
            Url = preview.WhatsAppUrl
        }, branchId);

        // Optional dispatch to external gateway
        var dispatchResult = await TryDispatchToGatewayAsync(preview.Phone, preview.MessageText, null, branchId);

        return new WhatsAppSendResult
        {
            Success = true,
            ReturnMessage = dispatchResult.DispatchedViaApi
                ? "تم إرسال إشعار جاهزية السيارة للعميل عبر واتساب تلقائياً."
                : "تم تجهيز رسالة جاهزية السيارة ورابط الواتساب بنجاح.",
            RecipientPhone = preview.Phone,
            RecipientName = preview.ClientName,
            MessageText = preview.MessageText,
            WhatsAppUrl = preview.WhatsAppUrl,
            MessageType = "CarReady",
            SentAt = DateTime.UtcNow
        };
    }

    // ==========================================
    // 3. Invoice & Payment Finished (الفاتورة وسداد الحساب)
    // ==========================================

    public async Task<WhatsAppPreviewDto> GetInvoicePreviewAsync(int jobCardId, int branchId, string? publicBaseUrl = null)
    {
        var jc = await _context.JobCards
            .AsNoTracking()
            .Include(j => j.Client)
            .Include(j => j.Vehicle)
            .FirstOrDefaultAsync(j => j.Id == jobCardId && j.BranchId == branchId && !j.IsDeleted);

        if (jc == null)
            throw new Exception("أمر الشغل غير موجود.");

        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId)
            ?? new Branch { Name = "مركز الصيانة", Currency = "ج.م" };

        var clientName = !string.IsNullOrWhiteSpace(jc.CustomerName) ? jc.CustomerName : (jc.Client?.Name ?? "عميلنا العزيز");
        var phone = NormalizePhone(!string.IsNullOrWhiteSpace(jc.CustomerPhone) ? jc.CustomerPhone : (jc.Client?.Phone ?? ""));
        var carPlate = !string.IsNullOrWhiteSpace(jc.CarPlate) ? jc.CarPlate : (jc.Vehicle?.PlateNumber ?? "");
        var carModel = !string.IsNullOrWhiteSpace(jc.CarModel) ? jc.CarModel : $"{jc.Vehicle?.Brand} {jc.Vehicle?.Model}".Trim();

        var baseUrl = GetPublicBaseUrl(publicBaseUrl);
        var pdfDownloadUrl = $"{baseUrl}/api/ReportsPdf/public/jobcard/{jc.DocumentToken}";

        var workshopName = branch.Name;
        var currency = branch.Currency ?? "ج.م";
        var thankYou = !string.IsNullOrWhiteSpace(branch.ThankYouMessage) ? branch.ThankYouMessage : "شكراً لزيارتكم، نتشرف بخدمتكم دائماً!";
        var branchPhone = branch.ContactPhone ?? branch.Name;
        var dateStr = (jc.ClosedDate ?? jc.InsertDate ?? DateTime.UtcNow).ToString("yyyy/MM/dd");

        var msg = $"عزيزنا العميل {clientName}\n" +
                  $"مرفق لكم الفاتورة الضريبية لصيانة سيارتكم ({carPlate} - {carModel}) بمركز {workshopName}.\n\n" +
                  $"بيانات الفاتورة:\n" +
                  $"- رقم الفاتورة: #{jc.JobNumber}\n" +
                  $"- التاريخ: {dateStr}\n" +
                  $"- الإجمالي: {jc.TotalAmount:0.00} {currency}\n" +
                  $"- المدفوع: {jc.PaidAmount:0.00} {currency}\n" +
                  $"- المتبقي: {jc.RemainingBalance:0.00} {currency}\n\n" +
                  $"{thankYou}\n" +
                  $"للاستفسار: {branchPhone}";

        var waUrl = BuildWhatsAppUrl(phone, msg);

        return new WhatsAppPreviewDto
        {
            ReferenceId = jc.Id,
            ReferenceType = "JobCard",
            ClientName = clientName,
            Phone = phone,
            MessageText = msg,
            WhatsAppUrl = waUrl,
            PublicInvoicePdfUrl = pdfDownloadUrl
        };
    }

    public async Task<WhatsAppSendResult> SendInvoiceNotificationAsync(int jobCardId, int branchId, string? publicBaseUrl = null)
    {
        var preview = await GetInvoicePreviewAsync(jobCardId, branchId, publicBaseUrl);

        // Queue event in Outbox
        await _outbox.QueueEventAsync("WhatsAppInvoiceSent", new
        {
            JobCardId = jobCardId,
            Phone = preview.Phone,
            ClientName = preview.ClientName,
            Message = preview.MessageText,
            InvoicePdfUrl = preview.PublicInvoicePdfUrl,
            Url = preview.WhatsAppUrl
        }, branchId);

        // Optional dispatch to external gateway
        var dispatchResult = await TryDispatchToGatewayAsync(preview.Phone, preview.MessageText, preview.PublicInvoicePdfUrl, branchId);

        return new WhatsAppSendResult
        {
            Success = true,
            ReturnMessage = dispatchResult.DispatchedViaApi
                ? "تم إرسال الفاتورة للعميل عبر واتساب تلقائياً بنجاح."
                : "تم إنشاء رابط ورسالة الفاتورة عبر واتساب بنجاح.",
            RecipientPhone = preview.Phone,
            RecipientName = preview.ClientName,
            MessageText = preview.MessageText,
            WhatsAppUrl = preview.WhatsAppUrl,
            PublicInvoicePdfUrl = preview.PublicInvoicePdfUrl,
            MessageType = "Invoice",
            SentAt = DateTime.UtcNow
        };
    }

    // ==========================================
    // HTTP Gateway Dispatcher (UltraMsg / Wasender / Webhook)
    // ==========================================

    private async Task<(bool DispatchedViaApi, string? Error)> TryDispatchToGatewayAsync(string phone, string message, string? mediaUrl, int branchId)
    {
        try
        {
            var gatewayUrl = _config[$"WhatsApp:GatewayUrl"] ?? _config["WhatsAppGatewayUrl"];
            if (string.IsNullOrWhiteSpace(gatewayUrl))
            {
                return (false, "No gateway configured");
            }

            var apiKey = _config["WhatsApp:ApiKey"] ?? "";
            var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(8);

            var payload = new
            {
                to = phone,
                body = message,
                message = message,
                mediaUrl = mediaUrl,
                branchId = branchId,
                apiKey = apiKey
            };

            var resp = await client.PostAsJsonAsync(gatewayUrl, payload);
            if (resp.IsSuccessStatusCode)
            {
                return (true, null);
            }

            var err = await resp.Content.ReadAsStringAsync();
            _logger.LogWarning("WhatsApp Gateway responded with status {StatusCode}: {Error}", resp.StatusCode, err);
            return (false, err);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send WhatsApp message via Gateway: {Message}", ex.Message);
            return (false, ex.Message);
        }
    }
}
