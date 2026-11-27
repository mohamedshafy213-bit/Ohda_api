using Contracts.DTOs.WhatsApp;

namespace Service_API.Services;

public interface IWhatsAppService
{
    Task<WhatsAppSendResult> SendBookingReminderAsync(int bookingId, int branchId);
    Task<WhatsAppSendResult> SendCarReadyNotificationAsync(int jobCardId, int branchId);
    Task<WhatsAppSendResult> SendInvoiceNotificationAsync(int jobCardId, int branchId, string? publicBaseUrl = null);

    Task<WhatsAppPreviewDto> GetBookingReminderPreviewAsync(int bookingId, int branchId);
    Task<WhatsAppPreviewDto> GetCarReadyPreviewAsync(int jobCardId, int branchId);
    Task<WhatsAppPreviewDto> GetInvoicePreviewAsync(int jobCardId, int branchId, string? publicBaseUrl = null);

    string NormalizePhone(string rawPhone);
    string BuildWhatsAppUrl(string normalizedPhone, string message);
}
