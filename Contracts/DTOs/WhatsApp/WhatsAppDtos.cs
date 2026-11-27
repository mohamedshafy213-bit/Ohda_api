namespace Contracts.DTOs.WhatsApp;

public class WhatsAppSendResult
{
    public bool Success { get; set; } = true;
    public string ReturnMessage { get; set; } = string.Empty;
    public string RecipientPhone { get; set; } = string.Empty;
    public string RecipientName { get; set; } = string.Empty;
    public string MessageText { get; set; } = string.Empty;
    public string WhatsAppUrl { get; set; } = string.Empty;
    public string? PublicInvoicePdfUrl { get; set; }
    public string MessageType { get; set; } = string.Empty; // BookingReminder, CarReady, Invoice
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
}

public class WhatsAppPreviewDto
{
    public int ReferenceId { get; set; }
    public string ReferenceType { get; set; } = string.Empty; // Booking, JobCard
    public string ClientName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string MessageText { get; set; } = string.Empty;
    public string WhatsAppUrl { get; set; } = string.Empty;
    public string? PublicInvoicePdfUrl { get; set; }
}

public class SendCustomWhatsAppDto
{
    public string Phone { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
