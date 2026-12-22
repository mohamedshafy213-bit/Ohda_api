using Entities.Models.BaseTables;

namespace Entities.Models.Tables;

public class Branch : BaseTable
{
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public string? ContactName { get; set; }
    public string? ContactEmail { get; set; }
    public string? ContactPhone { get; set; }
    public string? LogoUrl { get; set; }
    public string DefaultLanguage { get; set; } = "ar";
    public string Currency { get; set; } = "SAR";
    public string TimeZone { get; set; } = "Africa/Cairo";
    public bool AllowOvernightShifts { get; set; }
    public string IndustryTemplate { get; set; } = "General";
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public DateTime? SuspendedDate { get; set; }
    public int MaxUsers { get; set; } = 10;
    public int MaxProducts { get; set; } = 1000;
    public int MaxStorageMB { get; set; } = 1024;

    // Operational Rules & Alerts
    public int ExpiryAlertDays { get; set; } = 30;
    public bool AutoPostExpiredDamage { get; set; } = true;
    public decimal DamageApprovalThreshold { get; set; } = 500m;
    public decimal MarginMinPercent { get; set; } = 5m;
    public decimal MarginMaxPercent { get; set; } = 80m;
    public decimal CostDiffWarnPercent { get; set; } = 30m;
    public int ReturnWindowDays { get; set; } = 14;
    public decimal ReturnApprovalThreshold { get; set; } = 1000m;

    // Document & Branding Settings
    public string? Address { get; set; }
    public string? TaxNumber { get; set; }
    public string? CommercialRegister { get; set; }
    public string InvoiceTitle { get; set; } = "فاتورة";
    public string DefaultPaperSize { get; set; } = "A4";
    public bool ShowLogo { get; set; } = true;
    public bool ShowQR { get; set; } = true;
    public bool ShowCarDetails { get; set; } = true;
    public bool ShowMechanic { get; set; } = true;
    public bool ShowNotes { get; set; } = true;
    public string? FooterText { get; set; }
    public string? WarrantyTermsText { get; set; }
    public string? ThankYouMessage { get; set; } = "شكراً لزيارتكم، نتشرف بخدمتكم دائماً!";
    public string PrimaryColor { get; set; } = "#7C3AED";
    public string NumberingPrefix { get; set; } = "INV";
    public string InvoiceLanguage { get; set; } = "ar";
    public string? SignatureLines { get; set; }

    // Per-invoice-type print profiles (client / company), stored as JSON.
    public string? InvoiceProfilesJson { get; set; }
}
