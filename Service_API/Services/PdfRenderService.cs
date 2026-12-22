using Entities.Models.Tables;
using PuppeteerSharp;
using PuppeteerSharp.Media;
using QRCoder;
using System.Net;
using System.Text;

namespace Service_API.Services;

public class PdfTableColumn
{
    public string Header { get; set; } = string.Empty;
    public string Align { get; set; } = "right";
}

public class PdfDocumentModel
{
    public string DocTitle { get; set; } = string.Empty;
    public string DocNumber { get; set; } = string.Empty;
    public string DocDate { get; set; } = string.Empty;
    public string? PaperSize { get; set; } // null -> branch default, A4, A4Landscape, Thermal80mm
    public string? QrToken { get; set; }
    public bool ShowCarBlock { get; set; } = true;
    public bool ShowMechanicBlock { get; set; } = true;
    public List<KeyValuePair<string, string>> MetaPairs { get; set; } = new();
    public List<PdfTableColumn> Columns { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();
    public List<KeyValuePair<string, string>> Totals { get; set; } = new();
    public string? Notes { get; set; }
    // Invoice-type print profile (client / company). Null = branch general settings.
    public InvoiceProfile? Profile { get; set; }
}

public class PdfRenderService
{
    private static readonly SemaphoreSlim _browserLock = new(1, 1);
    private static IBrowser? _browser;

    public static string GenerateQrSvg(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return string.Empty;
        using var qrGen = new QRCodeGenerator();
        using var qrData = qrGen.CreateQrCode(content, QRCodeGenerator.ECCLevel.Q);
        using var svgQr = new SvgQRCode(qrData);
        return svgQr.GetGraphic(4);
    }

    public string BuildDocumentHtml(Branch branch, PdfDocumentModel doc)
    {
        string paper = (doc.PaperSize ?? branch.DefaultPaperSize ?? "A4").Trim();
        bool isThermal = paper.Contains("80", StringComparison.OrdinalIgnoreCase) || paper.Contains("58", StringComparison.OrdinalIgnoreCase) || paper.Equals("Thermal", StringComparison.OrdinalIgnoreCase);
        bool isLandscape = paper.Contains("Landscape", StringComparison.OrdinalIgnoreCase);
        string color = string.IsNullOrWhiteSpace(branch.PrimaryColor) ? "#7C3AED" : branch.PrimaryColor;
        var profile = doc.Profile ?? InvoiceProfile.FromBranch(branch);
        string branchName = WebUtility.HtmlEncode(branch.Name);
        string title = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(doc.DocTitle) ? (branch.InvoiceTitle ?? "فاتورة رسمية") : doc.DocTitle);
        string dir = branch.InvoiceLanguage == "en" ? "ltr" : "rtl";

        string qrSvg = profile.ShowQR && !string.IsNullOrWhiteSpace(doc.QrToken)
            ? GenerateQrSvg(doc.QrToken)
            : string.Empty;

        var sb = new StringBuilder();
        sb.Append($@"<!DOCTYPE html>
<html lang=""ar"" dir=""{dir}"">
<head>
<meta charset=""utf-8"" />
<style>
  @page {{
    size: {(isThermal ? "80mm auto" : isLandscape ? "A4 landscape" : "A4 portrait")};
    margin: {(isThermal ? "3mm" : "12mm 12mm 16mm 12mm")};
  }}
  * {{ box-sizing: border-box; }}
  body {{
    font-family: 'Cairo', 'Segoe UI', 'Tahoma', 'Noto Sans Arabic', 'Noto Naskh Arabic', 'DejaVu Sans', 'Arial', sans-serif;
    color: #0f172a;
    margin: 0;
    padding: 0;
    font-size: {(isThermal ? "10px" : "12px")};
    line-height: 1.5;
  }}
  .header {{
    display: flex;
    justify-content: space-between;
    align-items: flex-start;
    border-bottom: 2px solid {color};
    padding-bottom: 10px;
    margin-bottom: 12px;
    gap: 12px;
    {(isThermal ? "flex-direction: column; align-items: center; text-align: center;" : "")}
  }}
  .brand {{ display: flex; align-items: center; gap: 10px; {(isThermal ? "flex-direction: column;" : "")} }}
  .logo {{ max-height: {(isThermal ? "42px" : "58px")}; max-width: 120px; object-fit: contain; border-radius: 6px; }}
  .title {{ color: {color}; font-size: {(isThermal ? "14px" : "18px")}; font-weight: 800; margin: 0; }}
  .muted {{ color: #475569; font-size: {(isThermal ? "9px" : "10.5px")}; }}
  .doc-box {{ text-align: {(isThermal ? "center" : "left")}; }}
  .doc-badge {{ background: {color}; color: #fff; padding: 3px 10px; border-radius: 6px; font-weight: 800; display: inline-block; font-size: {(isThermal ? "11px" : "13px")}; }}
  .meta-grid {{
    display: grid;
    grid-template-columns: {(isThermal ? "1fr" : "repeat(3, minmax(0, 1fr))")};
    gap: 6px 12px;
    background: #f8fafc;
    border: 1px solid #e2e8f0;
    border-radius: 8px;
    padding: 8px 12px;
    margin-bottom: 12px;
  }}
  .meta-item span {{ color: #64748b; font-size: {(isThermal ? "9px" : "10px")}; display: block; }}
  .meta-item strong, td, .tot-line span {{ unicode-bidi: plaintext; }}
  .meta-item strong {{ font-size: {(isThermal ? "10px" : "11.5px")}; }}
  table {{ width: 100%; border-collapse: collapse; margin-bottom: 12px; }}
  thead {{ display: table-header-group; }}
  tr {{ break-inside: avoid; page-break-inside: avoid; }}
  th {{
    background: {color};
    color: #fff;
    font-weight: 700;
    padding: {(isThermal ? "4px 3px" : "7px 8px")};
    text-align: right;
    font-size: {(isThermal ? "9.5px" : "11px")};
  }}
  td {{
    border-bottom: 1px solid #e2e8f0;
    padding: {(isThermal ? "4px 3px" : "6px 8px")};
    vertical-align: top;
    font-size: {(isThermal ? "9.5px" : "11px")};
  }}
  .bottom-row {{
    display: flex;
    justify-content: space-between;
    align-items: flex-start;
    gap: 12px;
    break-inside: avoid;
    {(isThermal ? "flex-direction: column; align-items: stretch;" : "")}
  }}
  .totals {{
    min-width: {(isThermal ? "100%" : "240px")};
    border: 1px solid #cbd5e1;
    border-radius: 8px;
    padding: 8px 12px;
    background: #f8fafc;
  }}
  .tot-line {{ display: flex; justify-content: space-between; padding: 3px 0; border-bottom: 1px dashed #e2e8f0; }}
  .tot-line:last-child {{ border-bottom: 0; font-weight: 800; font-size: {(isThermal ? "11.5px" : "14px")}; color: {color}; padding-top: 5px; }}
  .qr-box {{ width: {(isThermal ? "90px" : "105px")}; text-align: center; margin: {(isThermal ? "8px auto" : "0")}; }}
  .qr-box svg {{ width: 100%; height: auto; }}
  .footer {{
    margin-top: 14px;
    border-top: 1px solid #cbd5e1;
    padding-top: 8px;
    font-size: {(isThermal ? "9px" : "10px")};
    color: #475569;
    break-inside: avoid;
  }}
  .sigs {{
    display: flex;
    justify-content: space-around;
    margin-top: 22px;
    font-weight: 700;
    font-size: 10.5px;
    color: #334155;
  }}
  .sig-col {{ border-top: 1px dashed #94a3b8; padding-top: 4px; min-width: 120px; text-align: center; }}
</style>
</head>
<body>
  <div class=""header"">
    <div class=""brand"">");

        if (profile.ShowLogo && !string.IsNullOrWhiteSpace(branch.LogoUrl))
        {
            sb.Append($@"<img class=""logo"" src=""{WebUtility.HtmlEncode(branch.LogoUrl)}"" alt=""Logo"" />");
        }

        sb.Append("<div>");
        if (profile.ShowBranchName)
        {
            sb.Append($@"<h1 class=""title"">{branchName}</h1>");
        }
        if (profile.ShowBranchContact && (!string.IsNullOrWhiteSpace(branch.Address) || !string.IsNullOrWhiteSpace(branch.ContactPhone)))
        {
            sb.Append($@"<div class=""muted"">{WebUtility.HtmlEncode(branch.Address ?? "")} {(string.IsNullOrWhiteSpace(branch.ContactPhone) ? "" : " | " + WebUtility.HtmlEncode(branch.ContactPhone))}</div>");
        }

        if (profile.ShowTaxInfo && (!string.IsNullOrWhiteSpace(branch.TaxNumber) || !string.IsNullOrWhiteSpace(branch.CommercialRegister)))
        {
            sb.Append($@"<div class=""muted"">الرقم الضريبي: {WebUtility.HtmlEncode(branch.TaxNumber ?? "—")} | السجل التجاري: {WebUtility.HtmlEncode(branch.CommercialRegister ?? "—")}</div>");
        }

        sb.Append($@"</div>
    </div>
    <div class=""doc-box"">
      <div class=""doc-badge"">{title}</div>
      {(profile.ShowDocNumber ? $@"<div style=""font-family: monospace; font-weight: 800; margin-top: 4px;"">{WebUtility.HtmlEncode(doc.DocNumber)}</div>" : "")}
      {(profile.ShowDocDate ? $@"<div class=""muted"" dir=""ltr"">{WebUtility.HtmlEncode(doc.DocDate)}</div>" : "")}
    </div>
  </div>");

        if (doc.MetaPairs.Any())
        {
            sb.Append(@"<div class=""meta-grid"">");
            foreach (var kv in doc.MetaPairs)
            {
                if ((!doc.ShowCarBlock || !profile.ShowCarDetails) && (kv.Key.Contains("السيارة") || kv.Key.Contains("اللوحة") || kv.Key.Contains("اللون") || kv.Key.Contains("العداد"))) continue;
                if ((!doc.ShowMechanicBlock || !profile.ShowMechanic) && kv.Key.Contains("الفني")) continue;
                if (!profile.ShowCustomerPhone && kv.Key.Contains("الهاتف")) continue;
                sb.Append($@"<div class=""meta-item""><span>{WebUtility.HtmlEncode(kv.Key)}</span><strong>{WebUtility.HtmlEncode(kv.Value)}</strong></div>");
            }
            sb.Append("</div>");
        }

        if (doc.Columns.Any())
        {
            sb.Append("<table><thead><tr>");
            foreach (var col in doc.Columns)
                sb.Append($@"<th style=""text-align:{col.Align}"">{WebUtility.HtmlEncode(col.Header)}</th>");
            sb.Append("</tr></thead><tbody>");

            foreach (var row in doc.Rows)
            {
                sb.Append("<tr>");
                for (int i = 0; i < doc.Columns.Count; i++)
                {
                    var val = i < row.Count ? row[i] : "";
                    sb.Append($@"<td style=""text-align:{doc.Columns[i].Align}"">{WebUtility.HtmlEncode(val)}</td>");
                }
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table>");
        }

        sb.Append(@"<div class=""bottom-row"">");
        if (!string.IsNullOrWhiteSpace(qrSvg))
        {
            sb.Append($@"<div class=""qr-box"">{qrSvg}<div class=""muted"" style=""font-size:8px"">امسح للتحقق أو المرتجع</div></div>");
        }
        else
        {
            sb.Append("<div></div>");
        }

        var totals = profile.ShowPayments
            ? doc.Totals
            : doc.Totals.Where(t => t.Key != "المدفوع" && t.Key != "المتبقي").ToList();
        if (totals.Any())
        {
            sb.Append(@"<div class=""totals"">");
            foreach (var t in totals)
            {
                sb.Append($@"<div class=""tot-line""><span>{WebUtility.HtmlEncode(t.Key)}</span><span style=""font-variant-numeric: tabular-nums"">{WebUtility.HtmlEncode(t.Value)}</span></div>");
            }
            sb.Append("</div>");
        }
        sb.Append("</div>");

        if (profile.ShowNotes && !string.IsNullOrWhiteSpace(doc.Notes))
        {
            sb.Append($@"<div class=""footer""><strong>ملاحظات:</strong> {WebUtility.HtmlEncode(doc.Notes)}</div>");
        }

        if (!string.IsNullOrWhiteSpace(profile.WarrantyTermsText) || !string.IsNullOrWhiteSpace(profile.FooterText) || !string.IsNullOrWhiteSpace(profile.ThankYouMessage))
        {
            sb.Append(@"<div class=""footer"">");
            if (!string.IsNullOrWhiteSpace(profile.WarrantyTermsText))
                sb.Append($@"<div><strong>الشروط والضمان:</strong> {WebUtility.HtmlEncode(profile.WarrantyTermsText)}</div>");
            if (!string.IsNullOrWhiteSpace(profile.FooterText))
                sb.Append($@"<div>{WebUtility.HtmlEncode(profile.FooterText)}</div>");
            if (!string.IsNullOrWhiteSpace(profile.ThankYouMessage))
                sb.Append($@"<div style=""text-align:center; font-weight:800; margin-top:4px; color:{color}"">{WebUtility.HtmlEncode(profile.ThankYouMessage)}</div>");
            sb.Append("</div>");
        }

        if (!isThermal && !string.IsNullOrWhiteSpace(profile.SignatureLines))
        {
            var sigs = profile.SignatureLines.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (sigs.Any())
            {
                sb.Append(@"<div class=""sigs"">");
                foreach (var s in sigs)
                    sb.Append($@"<div class=""sig-col"">{WebUtility.HtmlEncode(s)}</div>");
                sb.Append("</div>");
            }
        }

        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string? FindLocalBrowserExecutable()
    {
        var candidates = new[]
        {
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            "/usr/bin/google-chrome",
            "/usr/bin/chromium",
            "/usr/bin/chromium-browser"
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<IBrowser> GetBrowserAsync()
    {
        if (_browser != null && _browser.IsConnected) return _browser;
        await _browserLock.WaitAsync();
        try
        {
            if (_browser != null && _browser.IsConnected) return _browser;

            var exe = FindLocalBrowserExecutable();
            if (string.IsNullOrEmpty(exe))
            {
                var fetcher = new BrowserFetcher();
                await fetcher.DownloadAsync();
            }

            _browser = await Puppeteer.LaunchAsync(new LaunchOptions
            {
                Headless = true,
                ExecutablePath = exe,
                Args = new[] { "--no-sandbox", "--disable-setuid-sandbox", "--disable-dev-shm-usage" }
            });
            return _browser;
        }
        finally
        {
            _browserLock.Release();
        }
    }

    public async Task<byte[]> RenderPdfAsync(Branch branch, PdfDocumentModel doc)
    {
        string html = BuildDocumentHtml(branch, doc);
        var browser = await GetBrowserAsync();
        await using var page = await browser.NewPageAsync();
        await page.SetContentAsync(html, new NavigationOptions { WaitUntil = new[] { WaitUntilNavigation.Load } });

        string paper = (doc.PaperSize ?? branch.DefaultPaperSize ?? "A4").Trim();
        bool isThermal = paper.Contains("80", StringComparison.OrdinalIgnoreCase) || paper.Contains("58", StringComparison.OrdinalIgnoreCase) || paper.Equals("Thermal", StringComparison.OrdinalIgnoreCase);
        bool isLandscape = paper.Contains("Landscape", StringComparison.OrdinalIgnoreCase);

        if (isThermal)
        {
            var heightPx = await page.EvaluateExpressionAsync<int>("Math.max(300, document.body.scrollHeight + 40)");
            return await page.PdfDataAsync(new PdfOptions
            {
                Width = "80mm",
                Height = $"{Math.Ceiling(heightPx * 0.2646)}mm",
                PrintBackground = true,
                MarginOptions = new MarginOptions { Top = "2mm", Bottom = "2mm", Left = "2mm", Right = "2mm" }
            });
        }

        var showPageNumbers = (doc.Profile ?? InvoiceProfile.FromBranch(branch)).ShowPageNumbers;
        return await page.PdfDataAsync(new PdfOptions
        {
            Format = PaperFormat.A4,
            Landscape = isLandscape,
            PrintBackground = true,
            DisplayHeaderFooter = showPageNumbers,
            HeaderTemplate = "<div></div>",
            FooterTemplate = @"<div dir=""rtl"" style=""font-family:Tahoma,'Noto Sans Arabic',Arial,sans-serif; font-size:8px; width:100%; text-align:center; color:#64748b;"">صفحة <span class=""pageNumber""></span> من <span class=""totalPages""></span></div>",
            MarginOptions = new MarginOptions { Top = "12mm", Bottom = "16mm", Left = "10mm", Right = "10mm" }
        });
    }

    public async Task<byte[]> RenderHtmlAsync(string html, string paperSize = "A4", bool isLandscape = false)
    {
        var browser = await GetBrowserAsync();
        await using var page = await browser.NewPageAsync();
        await page.SetContentAsync(html, new NavigationOptions { WaitUntil = new[] { WaitUntilNavigation.Load } });

        return await page.PdfDataAsync(new PdfOptions
        {
            Format = PaperFormat.A4,
            Landscape = isLandscape,
            PrintBackground = true,
            DisplayHeaderFooter = true,
            HeaderTemplate = "<div></div>",
            FooterTemplate = @"<div dir=""rtl"" style=""font-family:Tahoma,'Noto Sans Arabic',Arial,sans-serif; font-size:8px; width:100%; text-align:center; color:#64748b;"">صفحة <span class=""pageNumber""></span> من <span class=""totalPages""></span></div>",
            MarginOptions = new MarginOptions { Top = "10mm", Bottom = "12mm", Left = "10mm", Right = "10mm" }
        });
    }
}
