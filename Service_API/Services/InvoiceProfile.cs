using Entities.Models.Tables;
using System.Text.Json;

namespace Service_API.Services;

/// <summary>
/// Print settings for one invoice type. A branch has two of them, "client" and
/// "company", stored as JSON in Branch.InvoiceProfilesJson ({"client":{...},"company":{...}}).
/// A type that has not been configured is built from the branch's general document settings.
/// </summary>
public class InvoiceProfile
{
    public const string Client = "client";
    public const string Company = "company";

    public string? Title { get; set; }

    // Workshop identity
    public bool ShowBranchName { get; set; } = true;
    public bool ShowLogo { get; set; } = true;
    public bool ShowBranchContact { get; set; } = true;
    public bool ShowTaxInfo { get; set; } = true;

    // Document identity
    public bool ShowDocNumber { get; set; } = true;
    public bool ShowDocDate { get; set; } = true;
    public bool ShowQR { get; set; } = true;

    // Body
    public bool ShowCustomerPhone { get; set; } = true;
    public bool ShowCarDetails { get; set; } = true;
    public bool ShowMechanic { get; set; } = true;
    public bool ShowPayments { get; set; } = true;
    public bool ShowNotes { get; set; } = true;
    public bool ShowPageNumbers { get; set; } = true;

    // Footer texts: null means "use the branch text", empty means "hide".
    public string? WarrantyTermsText { get; set; }
    public string? FooterText { get; set; }
    public string? ThankYouMessage { get; set; }
    public string? SignatureLines { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static string Normalize(string? type) =>
        string.Equals(type?.Trim(), Company, StringComparison.OrdinalIgnoreCase) ? Company : Client;

    /// <summary>Profile equivalent to the branch's general settings (the behaviour before profiles existed).</summary>
    public static InvoiceProfile FromBranch(Branch branch) => new()
    {
        Title = branch.InvoiceTitle,
        ShowLogo = branch.ShowLogo,
        ShowQR = branch.ShowQR,
        ShowCarDetails = branch.ShowCarDetails,
        ShowMechanic = branch.ShowMechanic,
        ShowNotes = branch.ShowNotes,
        WarrantyTermsText = branch.WarrantyTermsText,
        FooterText = branch.FooterText,
        ThankYouMessage = branch.ThankYouMessage,
        SignatureLines = branch.SignatureLines
    };

    public static InvoiceProfile Resolve(Branch branch, string? type)
    {
        var key = Normalize(type);
        InvoiceProfile? profile = null;
        if (!string.IsNullOrWhiteSpace(branch.InvoiceProfilesJson))
        {
            try
            {
                var all = JsonSerializer.Deserialize<Dictionary<string, InvoiceProfile>>(branch.InvoiceProfilesJson, JsonOptions);
                if (all != null)
                {
                    profile = all.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
                }
            }
            catch (JsonException)
            {
                profile = null;
            }
        }

        if (profile == null) return FromBranch(branch);

        profile.Title = string.IsNullOrWhiteSpace(profile.Title) ? branch.InvoiceTitle : profile.Title;
        profile.WarrantyTermsText ??= branch.WarrantyTermsText;
        profile.FooterText ??= branch.FooterText;
        profile.ThankYouMessage ??= branch.ThankYouMessage;
        profile.SignatureLines ??= branch.SignatureLines;
        return profile;
    }
}
