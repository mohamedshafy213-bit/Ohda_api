using System.Globalization;
using System.Text.RegularExpressions;

namespace Service_API.Services;

public enum HistoricalLineType
{
    Invoice,
    CashSale,
    Ignored
}

public enum ParseConfidence
{
    High,
    NeedsReview
}

public class HistoricalStagingItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FileName { get; set; } = string.Empty;
    public int RowIndex { get; set; }
    public string RawLine { get; set; } = string.Empty;

    public HistoricalLineType LineType { get; set; } = HistoricalLineType.Invoice;
    public ParseConfidence Confidence { get; set; } = ParseConfidence.High;
    public string? ReviewReason { get; set; }

    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime? Date { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string? ClientPhone { get; set; }
    public string CarPlate { get; set; } = string.Empty;
    public string NormalizedPlate { get; set; } = string.Empty;
    public string CarModel { get; set; } = string.Empty;
    public int? Odometer { get; set; }
    public decimal Amount { get; set; }
    public decimal TaxAmount { get; set; }
    public bool IsCompany { get; set; }

    public bool IsDuplicate { get; set; }
    public string? DuplicateReason { get; set; }
    public int? ExistingClientId { get; set; }
    public int? ExistingVehicleId { get; set; }
    public string? SuggestedClientMatch { get; set; }

    public string? Description { get; set; }
    public string? DetailsJson { get; set; }
}

public static class HistoricalCashbookParser
{
    // Dictionary of Arabic car model aliases to standardized names
    private static readonly Dictionary<string, string> CarModelAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        // Toyota
        { "كورولا", "تويوتا كورولا" },
        { "مورولا", "تويوتا كورولا" }, // Common Egyptian phonetic typo
        { "كرولا", "تويوتا كورولا" },
        { "ياريس", "تويوتا ياريس" },
        { "يارس", "تويوتا ياريس" },
        { "فورتشنر", "تويوتا فورتشنر" },
        { "لاندكروزر", "تويوتا لاندكروزر" },
        { "افانزا", "تويوتا افانزا" },
        { "تويوتا", "تويوتا" },

        // Hyundai
        { "النترا", "هيونداي النترا" },
        { "النترا جمل", "هيونداي النترا جمل" },
        { "النترا md", "هيونداي النترا MD" },
        { "النترا hd", "هيونداي النترا HD" },
        { "النترا cn7", "هيونداي النترا CN7" },
        { "النترا ad", "هيونداي النترا AD" },
        { "اكسنت", "هيونداي اكسنت" },
        { "اكسنت rb", "هيونداي اكسنت RB" },
        { "فيرنا", "هيونداي فيرنا" },
        { "توسان", "هيونداي توسان" },
        { "ماتركس", "هيونداي ماتريكس" },
        { "ماتريكس", "هيونداي ماتريكس" },
        { "كريتا", "هيونداي كريتا" },
        { "افانتي", "هيونداي افانتي" },
        { "i10", "هيونداي i10" },
        { "i20", "هيونداي i20" },
        { "هيونداي", "هيونداي" },

        // Kia
        { "سيراتو", "كيا سيراتو" },
        { "سبورتاج", "كيا سبورتاج" },
        { "ريو", "كيا ريو" },
        { "ري", "كيا ريو" },
        { "بيكانتو", "كيا بيكانتو" },
        { "كارنز", "كيا كارينز" },
        { "كارينز", "كيا كارينز" },
        { "سول", "كيا سول" },
        { "كيا", "كيا" },

        // Mitsubishi
        { "لانسر", "ميتسوبيشي لانسر" },
        { "لانسر بومه", "ميتسوبيشي لانسر بومة" },
        { "لانسر شارك", "ميتسوبيشي لانسر شارك" },
        { "باجيرو", "ميتسوبيشي باجيرو" },
        { "اكليبس", "ميتسوبيشي اكليبس" },
        { "اتراج", "ميتسوبيشي اتراج" },

        // Skoda
        { "اوكتافيا", "سكودا اوكتافيا" },
        { "أوكتافيا", "سكودا اوكتافيا" },
        { "فابيا", "سكودا فابيا" },
        { "كودياك", "سكودا كودياك" },
        { "كاروك", "سكودا كاروك" },
        { "سوبرب", "سكودا سوبرب" },

        // Nissan
        { "صني", "نيسان صني" },
        { "سنترا", "نيسان سنترا" },
        { "قشقاي", "نيسان قشقاي" },
        { "جوك", "نيسان جوك" },
        { "تيدا", "نيسان تيدا" },

        // Chevrolet
        { "اوبترا", "شيفروليه اوبترا" },
        { "أوبترا", "شيفروليه اوبترا" },
        { "افيو", "شيفروليه افيو" },
        { "أفيو", "شيفروليه افيو" },
        { "كروز", "شيفروليه كروز" },
        { "لانوس", "شيفروليه لانوس" },
        { "دبابه", "شيفروليه دبابة" },

        // Chery / Geely / MG
        { "تيجو", "شيري تيجو" },
        { "تيجو 3", "شيري تيجو 3" },
        { "تيجو 7", "شيري تيجو 7" },
        { "تيجو 8", "شيري تيجو 8" },
        { "اريزو", "شيري اريزو" },
        { "انفي", "شيري انفي" },
        { "امجراند", "جيلي امجراند" },
        { "ام جي", "MG" },
        { "mg5", "MG 5" },
        { "mg6", "MG 6" },
        { "mg zs", "MG ZS" },

        // Renault
        { "ميجان", "رينو ميجان" },
        { "لوجان", "رينو لوجان" },
        { "داستر", "رينو داستر" },
        { "ستيبواي", "رينو سانديرو ستيبواي" },
        { "كادجار", "رينو كادجار" },
        { "فلوانس", "رينو فلوانس" },

        // Volkswagen
        { "باسات", "فولكس فاجن باسات" },
        { "جيتا", "فولكس فاجن جيتا" },
        { "جولف", "فولكس فاجن جولف" },
        { "تيجوان", "فولكس فاجن تيجوان" },

        // Peugeot
        { "بيجو 301", "بيجو 301" },
        { "بيجو 508", "بيجو 508" },
        { "بيجو 3008", "بيجو 3008" },
        { "بيجو 2008", "بيجو 2008" },
        { "301", "بيجو 301" },
        { "508", "بيجو 508" },
        { "3008", "بيجو 3008" }
    };

    public static string NormalizePlate(string? plate)
    {
        if (string.IsNullOrWhiteSpace(plate)) return string.Empty;
        var clean = plate.Trim()
            .Replace(" ", "")
            .Replace("-", "")
            .Replace("/", "")
            .Replace("\\", "")
            .Replace("ـ", "")
            .Replace(".", "");

        clean = Regex.Replace(clean, "[أإآٱ]", "ا");
        clean = Regex.Replace(clean, "[ةه]", "ه");
        clean = Regex.Replace(clean, "[ىي]", "ي");
        return clean.ToLowerInvariant();
    }

    public static string NormalizeArabic(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var clean = text.Trim();
        clean = clean.Replace("ـ", ""); // Tatweel
        clean = Regex.Replace(clean, "[أإآٱ]", "ا");
        clean = Regex.Replace(clean, "[ةه]", "ه");
        clean = Regex.Replace(clean, "[ىي]", "ي");
        return clean.ToLowerInvariant();
    }

    public static DateTime? ExtractDateFromTextOrFileName(string? text, string fileName)
    {
        // 1. Try from text (e.g. "الاثنين 2/3/2020", "6-1-2025", "2020/03/02")
        if (!string.IsNullOrWhiteSpace(text))
        {
            var match = Regex.Match(text, @"(\d{1,2})[\/\-](\d{1,2})[\/\-](\d{4})");
            if (match.Success)
            {
                if (int.TryParse(match.Groups[1].Value, out int day) &&
                    int.TryParse(match.Groups[2].Value, out int month) &&
                    int.TryParse(match.Groups[3].Value, out int year))
                {
                    try { return new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc); } catch { }
                }
            }

            var isoMatch = Regex.Match(text, @"(\d{4})[\/\-](\d{1,2})[\/\-](\d{1,2})");
            if (isoMatch.Success)
            {
                if (int.TryParse(isoMatch.Groups[1].Value, out int year) &&
                    int.TryParse(isoMatch.Groups[2].Value, out int month) &&
                    int.TryParse(isoMatch.Groups[3].Value, out int day))
                {
                    try { return new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc); } catch { }
                }
            }
        }

        // 2. Try from file name (e.g. "2-3-2020.xlsx", "3-1-2020.xls", "16-2025.xls")
        var fnMatch = Regex.Match(fileName, @"(\d{1,2})[\-_](\d{1,2})[\-_](\d{4})");
        if (fnMatch.Success)
        {
            if (int.TryParse(fnMatch.Groups[1].Value, out int day) &&
                int.TryParse(fnMatch.Groups[2].Value, out int month) &&
                int.TryParse(fnMatch.Groups[3].Value, out int year))
            {
                try { return new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc); } catch { }
            }
        }

        // 3. Month-Year format (e.g. "3-2026.xls") -> Default to 1st of month
        var myMatch = Regex.Match(fileName, @"(\d{1,2})[\-_](\d{4})");
        if (myMatch.Success)
        {
            if (int.TryParse(myMatch.Groups[1].Value, out int month) &&
                int.TryParse(myMatch.Groups[2].Value, out int year) &&
                month >= 1 && month <= 12)
            {
                try { return new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc); } catch { }
            }
        }

        return null;
    }

    public static HistoricalStagingItem ParseDailyCashbookRow(
        string rawLine, 
        decimal debit, 
        decimal credit, 
        DateTime? defaultDate, 
        string fileName, 
        int rowIndex)
    {
        var item = new HistoricalStagingItem
        {
            FileName = fileName,
            RowIndex = rowIndex,
            RawLine = rawLine?.Trim() ?? string.Empty,
            Date = defaultDate ?? DateTime.UtcNow,
            Amount = debit
        };

        if (string.IsNullOrWhiteSpace(rawLine))
        {
            item.LineType = HistoricalLineType.Ignored;
            item.ReviewReason = "سطر فارغ";
            return item;
        }

        string text = rawLine.Trim();

        // 1. Check Cash Sale
        if (text.StartsWith("مبيعات نقديه", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("مبيعات نقدية", StringComparison.OrdinalIgnoreCase))
        {
            item.LineType = HistoricalLineType.CashSale;
            item.ClientName = "مبيعات نقدية";
            item.CarModel = "—";
            item.CarPlate = "—";
            item.Confidence = ParseConfidence.High;

            var numMatch = Regex.Match(text, @"فاتور[هة]\s*[\/\\:\-]?\s*(\d+)");
            if (numMatch.Success)
            {
                item.InvoiceNumber = numMatch.Groups[1].Value;
            }
            else
            {
                item.InvoiceNumber = $"CSH-{item.Date:yyMMdd}-{rowIndex}";
            }
            return item;
        }

        // 2. Check if Invoice Line
        bool isInvoice = text.StartsWith("فاتوره", StringComparison.OrdinalIgnoreCase) ||
                         text.StartsWith("فاتورة", StringComparison.OrdinalIgnoreCase) ||
                         text.StartsWith("فاتوره/", StringComparison.OrdinalIgnoreCase) ||
                         text.StartsWith("فاتورة/", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("فاتورة /") ||
                         text.Contains("فاتوره /");

        if (!isInvoice)
        {
            item.LineType = HistoricalLineType.Ignored;
            if (text.Contains("سلف") || text.Contains("سلفة") || text.Contains("سلفه"))
                item.ReviewReason = "سلفة موظف / صاحب عمل";
            else if (text.Contains("عهد") || text.Contains("عهدة") || text.Contains("عهده"))
                item.ReviewReason = "تسوية عهدة / مصروفات";
            else if (text.StartsWith("م /") || text.StartsWith("م/"))
                item.ReviewReason = "مصروف / مشتريات نقدية";
            else if (text.Contains("ما قبله") || text.Contains("رصيد افتتاح"))
                item.ReviewReason = "رصيد مرحل / ما قبله";
            else if (credit > 0 && debit == 0)
                item.ReviewReason = "حركة منصرفات (دائن)";
            else
                item.ReviewReason = "بند غير مصنف كفاتورة";

            return item;
        }

        // It is an Invoice line!
        item.LineType = HistoricalLineType.Invoice;
        string workingText = text;

        // 1. Extract Invoice Number
        // Standard: "فاتوره / 185 ..." or "فاتورة/152 ..."
        var invMatch = Regex.Match(workingText, @"فاتور[هة]\s*[\/\\:\-]\s*([0-9]+)");
        if (invMatch.Success)
        {
            item.InvoiceNumber = invMatch.Groups[1].Value;
            workingText = workingText.Replace(invMatch.Value, " ");
        }
        else
        {
            // Case where word appears before number: "فاتوره / سمرايز 59 سياره ..."
            var invWordMatch = Regex.Match(workingText, @"فاتور[هة]\s*[\/\\:\-]\s*([^\d\n\r]+?)\s+(\d{1,5})\b");
            if (invWordMatch.Success)
            {
                item.InvoiceNumber = invWordMatch.Groups[2].Value;
                workingText = Regex.Replace(workingText, @"فاتور[هة]\s*[\/\\:\-]", " ");
                workingText = Regex.Replace(workingText, @"\b" + invWordMatch.Groups[2].Value + @"\b", " ");
            }
            else
            {
                // Remove the word "فاتوره" or "فاتورة"
                workingText = Regex.Replace(workingText, @"^فاتور[هة]\s*[\/\\:\-]?", " ");
                item.InvoiceNumber = $"INV-{item.Date:yyMMdd}-{rowIndex}";
            }
        }

        // Normalize dashes and slashes to spaces early so words attached with hyphens (e.g. "اسلام - النترا") can be separated
        workingText = Regex.Replace(workingText, @"[\-\/\\:,]", " ");
        workingText = Regex.Replace(workingText, @"\s+", " ").Trim();

        // 2. Extract Car Plate using precise Egyptian regex
        // Case A: 3 letters spaced + digits: e.g. "ص ج هـ 189", "ل ب ج 7828"
        // Case B: 2 letters spaced + digits: e.g. "س ق 1234"
        // Case C: Letters together + digits: e.g. "ري 8142", "صجه 189"
        // Case D: Digits first + letters: e.g. "297 ر ج ا", "7828 لبج"
        Match? plateMatch = null;

        var pm3Spaced = Regex.Match(workingText, @"(\b[أ-يـ]{1,2}\s+[أ-يـ]{1,2}\s+[أ-يـ]{1,2}\s+\d{2,4}\b)");
        if (pm3Spaced.Success) plateMatch = pm3Spaced;

        if (plateMatch == null)
        {
            var pm2Spaced = Regex.Match(workingText, @"(\b[أ-يـ]{1,2}\s+[أ-يـ]{1,2}\s+\d{2,4}\b)");
            if (pm2Spaced.Success) plateMatch = pm2Spaced;
        }

        if (plateMatch == null)
        {
            var pmTogether = Regex.Match(workingText, @"(\b[أ-يـ]{2,4}\s+\d{2,4}\b)");
            if (pmTogether.Success) plateMatch = pmTogether;
        }

        if (plateMatch == null)
        {
            var pmDigitsFirst = Regex.Match(workingText, @"(\b\d{2,4}\s+[أ-يـ\s]{2,8}\b)");
            if (pmDigitsFirst.Success) plateMatch = pmDigitsFirst;
        }

        if (plateMatch != null && plateMatch.Success)
        {
            item.CarPlate = plateMatch.Value.Trim();
            item.NormalizedPlate = NormalizePlate(item.CarPlate);
            int matchIdx = workingText.IndexOf(plateMatch.Value, StringComparison.Ordinal);
            if (matchIdx >= 0)
            {
                workingText = workingText.Remove(matchIdx, plateMatch.Value.Length).Insert(matchIdx, " ");
            }
        }

        // 3. Match Car Model using Alias Dictionary
        string matchedModel = string.Empty;
        foreach (var alias in CarModelAliases.OrderByDescending(k => k.Key.Length))
        {
            var pattern = $@"(^|\s){Regex.Escape(alias.Key)}(\s|$)";
            if (Regex.IsMatch(workingText, pattern, RegexOptions.IgnoreCase))
            {
                matchedModel = alias.Value;
                workingText = Regex.Replace(workingText, pattern, " ", RegexOptions.IgnoreCase);
                break;
            }
        }
        item.CarModel = !string.IsNullOrWhiteSpace(matchedModel) ? matchedModel : "—";

        // 4. Clean remaining words to extract Client Name
        // Remove common noise words: "سياره", "سيارة", "عربيه", "عربية"
        workingText = Regex.Replace(workingText, @"\b(سياره|سيارة|عربيه|عربية)\b", " ");
        workingText = Regex.Replace(workingText, @"\s+", " ").Trim();

        if (!string.IsNullOrWhiteSpace(workingText))
        {
            item.ClientName = workingText;
        }
        else
        {
            item.ClientName = !string.IsNullOrWhiteSpace(item.CarPlate) && item.CarPlate != "—"
                ? $"عميل سيارة {item.CarPlate}"
                : "عميل نقدي";
            item.Confidence = ParseConfidence.NeedsReview;
            item.ReviewReason = "اسم العميل غير واضح في السطر الأصلي";
        }

        // Assess confidence
        if (string.IsNullOrWhiteSpace(item.CarPlate) || item.CarPlate == "—")
        {
            item.Confidence = ParseConfidence.NeedsReview;
            item.ReviewReason = "لم يتم التعرف على رقم اللوحة بدقة";
        }
        else if (item.CarModel == "—")
        {
            item.Confidence = ParseConfidence.NeedsReview;
            item.ReviewReason = "نوع السيارة غير محدد في القاموس، يرجى تحديده";
        }

        return item;
    }

    public static HistoricalStagingItem? ParseQuotationDocument(List<List<string>> rows, string fileName)
    {
        if (rows == null || rows.Count == 0) return null;

        bool isQuotation = false;
        foreach (var r in rows.Take(15))
        {
            var line = string.Join(" ", r);
            if (line.Contains("بيان اسعار") || line.Contains("بيان أسعار") || line.Contains("رقم البيان") || line.Contains("قطع الغيار") || line.Contains("الزيوت و الشحوم"))
            {
                isQuotation = true;
                break;
            }
        }
        if (!isQuotation) return null;

        var item = new HistoricalStagingItem
        {
            FileName = fileName,
            LineType = HistoricalLineType.Invoice,
            Confidence = ParseConfidence.High,
            Date = ExtractDateFromTextOrFileName(null, fileName) ?? DateTime.UtcNow
        };

        var spareParts = new List<string>();
        var oils = new List<string>();
        var services = new List<string>();
        var outwork = new List<string>();

        string currentSection = "";

        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            for (int c = 0; c < row.Count; c++)
            {
                string cell = row[c]?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(cell)) continue;
                string normCell = NormalizeArabic(cell);

                // 1. Header parsing (Normalized for Arabic Hamza and Taa Marbuta)
                if (normCell.Contains("رقم البيان") || normCell.Contains("رقم الفاتور") || normCell.Contains("كود الفاتور"))
                {
                    string val = GetNextValue(row, c);
                    if (string.IsNullOrWhiteSpace(val)) val = ExtractInlineHeaderValue(cell);
                    if (!string.IsNullOrWhiteSpace(val)) item.InvoiceNumber = val;
                }
                else if (normCell.Contains("اسم العميل") || normCell.Contains("اسم الشركه") || normCell.Contains("اسم الجهه") ||
                         normCell == "العميل" || normCell == "الشركه" || normCell.StartsWith("العميل:") || normCell.StartsWith("الشركه:"))
                {
                    string val = GetNextValue(row, c);
                    if (string.IsNullOrWhiteSpace(val)) val = ExtractInlineHeaderValue(cell);
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        val = Regex.Replace(val, @"^(أ\/|السيد\/|المهندس\/|د\/|م\/|أستاذ\/|الأستاذ\/)\s*", "", RegexOptions.IgnoreCase);
                        item.ClientName = val.Trim();
                        if (val.Contains("شرك") || val.Contains("مؤسس") || val.Contains("مصنع") || val.Contains("بنك") || val.Contains("توريد") || val.Contains("مقاول"))
                        {
                            item.IsCompany = true;
                        }
                    }
                }
                else if (normCell.Contains("رقم السيار") || normCell.Contains("رقم العربيه") || normCell.Contains("رقم اللوحه"))
                {
                    string val = GetNextValue(row, c);
                    if (string.IsNullOrWhiteSpace(val)) val = ExtractInlineHeaderValue(cell);
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        item.CarPlate = val.Trim();
                        item.NormalizedPlate = NormalizePlate(item.CarPlate);
                    }
                }
                else if (normCell.Contains("نوع السيار") || normCell.Contains("نوع العربيه") || normCell.Contains("موديل"))
                {
                    string val = GetNextValue(row, c);
                    if (string.IsNullOrWhiteSpace(val)) val = ExtractInlineHeaderValue(cell);
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        item.CarModel = val.Trim();
                        foreach (var alias in CarModelAliases)
                        {
                            if (val.Contains(alias.Key, StringComparison.OrdinalIgnoreCase))
                            {
                                item.CarModel = alias.Value;
                                break;
                            }
                        }
                    }
                }
                else if (normCell.Contains("قراءه العداد") || normCell.Contains("قراءة العداد") || normCell.Contains("العداد") || normCell.Contains("كيلومتر"))
                {
                    string val = GetNextValue(row, c);
                    if (string.IsNullOrWhiteSpace(val)) val = ExtractInlineHeaderValue(cell);
                    if (decimal.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal odo) ||
                        decimal.TryParse(val, NumberStyles.Any, new CultureInfo("ar-EG"), out odo))
                    {
                        item.Odometer = (int)odo;
                    }
                }
                else if (normCell.Contains("تاريخ الدخول") || normCell.Contains("تاريخ الفاتور") || normCell.Contains("تاريخ الاصدار") || normCell.Contains("تاريخ البيان"))
                {
                    string val = GetNextValue(row, c);
                    if (string.IsNullOrWhiteSpace(val)) val = ExtractInlineHeaderValue(cell);
                    var dt = ExtractDateFromTextOrFileName(val, fileName);
                    if (dt.HasValue) item.Date = dt.Value;
                }
                else if (normCell.Contains("تليفون") || normCell.Contains("الموبايل") || normCell.Contains("الهاتف"))
                {
                    string val = GetNextValue(row, c);
                    if (string.IsNullOrWhiteSpace(val)) val = ExtractInlineHeaderValue(cell);
                    if (!string.IsNullOrWhiteSpace(val) && val.Length >= 7) item.ClientPhone = val.Trim();
                }
            }

            string combinedRowText = string.Join(" ", row.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
            string normCombined = NormalizeArabic(combinedRowText);

            // Detect Sales Tax / VAT (14%)
            if (normCombined.Contains("ضرائب مبيعات") || normCombined.Contains("ضريبه مبيعات") ||
                normCombined.Contains("قيمه مضافه") || normCombined.Contains("14%") ||
                (normCombined.Contains("ضريبه") && !normCombined.Contains("بدون")))
            {
                decimal tax = ParseLastDecimalInRow(row);
                if (tax > 0)
                {
                    item.TaxAmount = tax;
                    item.IsCompany = true;
                }
                continue;
            }

            // Detect Net / Final Total (الصافي)
            if (normCombined.Contains("الصافي") || normCombined.Contains("صافي الفاتور"))
            {
                decimal net = ParseLastDecimalInRow(row);
                if (net > 0)
                {
                    item.Amount = net;
                }
                currentSection = "";
                continue;
            }

            // 2. Grand total and section detection
            if (normCombined.Contains("الاجمالي العام") || normCombined.Contains("الاجمالي الكلي") ||
                normCombined.Contains("اجمالي الفاتور") || normCombined.Contains("المجموع الكلي") ||
                normCombined == "الاجمالي" || normCombined.StartsWith("الاجمالي "))
            {
                decimal tot = ParseLastDecimalInRow(row);
                if (tot > 0 && item.Amount == 0) item.Amount = tot;

                // If this is the grand total row, close active section so following rows aren't treated as line items
                if (normCombined.Contains("عام") || normCombined.Contains("كلي") || normCombined.Contains("فاتور") ||
                    (!normCombined.Contains("قطع") && !normCombined.Contains("مصنع") && !normCombined.Contains("زيت") && !normCombined.Contains("خارج")))
                {
                    currentSection = "";
                    continue;
                }
            }

            if (normCombined.Contains("قطع الغيار") && !normCombined.Contains("اجمال"))
            {
                currentSection = "parts";
                continue;
            }
            else if ((normCombined.Contains("الزيوت") || normCombined.Contains("الشحوم")) && !normCombined.Contains("اجمال"))
            {
                currentSection = "oils";
                continue;
            }
            else if ((normCombined.Contains("الأعمال") || normCombined.Contains("الاعمال") || normCombined.Contains("المصنعيات")) && !normCombined.Contains("اجمال"))
            {
                currentSection = "services";
                continue;
            }
            else if (normCombined.Contains("خارج") && !normCombined.Contains("اجمال"))
            {
                currentSection = "outwork";
                continue;
            }

            // Skip summary rows (subtotals, totals, net amounts) from being parsed as line items
            bool isSummaryRow = normCombined.Contains("اجمال") ||
                                normCombined.Contains("مجموع") || normCombined.Contains("الصافي") ||
                                normCombined.Contains("صافي") || normCombined.Contains("المدفوع") ||
                                normCombined.Contains("مدفوع") || normCombined.Contains("الباقي") ||
                                normCombined.Contains("باقي") || normCombined.Contains("ضريب");
            if (isSummaryRow)
            {
                continue;
            }

            // 3. Line items parsing
            if (row.Count >= 2 && !string.IsNullOrWhiteSpace(currentSection))
            {
                string firstText = row.FirstOrDefault(x =>
                {
                    if (string.IsNullOrWhiteSpace(x)) return false;
                    string t = x.Trim();
                    if (decimal.TryParse(t, NumberStyles.Any, CultureInfo.InvariantCulture, out _) ||
                        decimal.TryParse(t, NumberStyles.Any, new CultureInfo("ar-EG"), out _))
                        return false;
                    if (t == ":" || t == "-" || t == "=" || t == "—" || t.Length < 2)
                        return false;
                    if (t.Contains("الصنف") || t.Contains("البيان") || t.Contains("السعر") ||
                        t.Contains("الكمية") || t.Contains("ملاحظات") || t.Contains("الوحدة") ||
                        t.Contains("قطع الغيار") || t.Contains("الزيوت") || t.Contains("المصنعيات") ||
                        t.Contains("الأعمال") || t.Contains("الاعمال"))
                        return false;
                    return true;
                })?.Trim() ?? "";

                if (!string.IsNullOrWhiteSpace(firstText))
                {
                    decimal price = ParseLastDecimalInRow(row);
                    if (price > 0)
                    {
                        string lineDesc = $"{firstText} ({price:0.##} ج.م)";
                        if (currentSection == "parts" && !spareParts.Contains(lineDesc)) spareParts.Add(lineDesc);
                        else if (currentSection == "oils" && !oils.Contains(lineDesc)) oils.Add(lineDesc);
                        else if (currentSection == "services" && !services.Contains(lineDesc)) services.Add(lineDesc);
                        else if (currentSection == "outwork" && !outwork.Contains(lineDesc)) outwork.Add(lineDesc);
                    }
                }
            }
        }

        if (string.IsNullOrWhiteSpace(item.InvoiceNumber))
        {
            item.InvoiceNumber = $"INV-{item.Date:yyMM}-{Random.Shared.Next(1000, 9999)}";
        }
        if (string.IsNullOrWhiteSpace(item.ClientName))
        {
            item.ClientName = !string.IsNullOrWhiteSpace(item.CarPlate) ? $"عميل سيارة {item.CarPlate}" : "عميل نقدي";
            item.Confidence = ParseConfidence.NeedsReview;
            item.ReviewReason = "اسم العميل غير واضح في الملف";
        }
        if (string.IsNullOrWhiteSpace(item.CarPlate))
        {
            item.Confidence = ParseConfidence.NeedsReview;
            item.ReviewReason = "رقم اللوحة غير مدون في الفاتورة";
        }

        var allItems = new List<string>();
        if (spareParts.Any()) allItems.Add("قطع غيار: " + string.Join("، ", spareParts));
        if (oils.Any()) allItems.Add("زيوت: " + string.Join("، ", oils));
        if (services.Any()) allItems.Add("مصنعيات: " + string.Join("، ", services));
        if (outwork.Any()) allItems.Add("أعمال خارجية: " + string.Join("، ", outwork));
        item.Description = string.Join(" | ", allItems);
        item.RawLine = $"بيان اسعار {item.InvoiceNumber} - {item.ClientName} - {item.CarPlate} - {item.CarModel}";

        // If Amount is still 0, calculate sum of parsed line items or find max total in summary rows
        if (item.Amount == 0)
        {
            decimal sumPrices = 0;
            foreach (var line in spareParts.Concat(oils).Concat(services).Concat(outwork))
            {
                var match = Regex.Match(line, @"\((\d+(?:\.\d+)?)\s*ج\.م\)");
                if (match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal p))
                {
                    sumPrices += p;
                }
            }
            if (sumPrices > 0)
            {
                item.Amount = sumPrices;
            }
            else
            {
                for (int r = rows.Count - 1; r >= 0; r--)
                {
                    string rText = string.Join(" ", rows[r]);
                    if (rText.Contains("اجمال") || rText.Contains("إجمال") || rText.Contains("أجمال") || rText.Contains("الصافي") || rText.Contains("مجموع"))
                    {
                        decimal tot = ParseLastDecimalInRow(rows[r]);
                        if (tot > 0)
                        {
                            item.Amount = tot;
                            break;
                        }
                    }
                }
            }
        }

        return item;
    }

    private static string ExtractInlineHeaderValue(string cell)
    {
        var m = Regex.Match(cell, @"[:\-\/=]\s*(.+)");
        return m.Success ? m.Groups[1].Value.Trim() : string.Empty;
    }

    private static string GetNextValue(List<string> row, int index)
    {
        for (int i = index + 1; i < Math.Min(row.Count, index + 5); i++)
        {
            string val = row[i]?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(val) || val == ":" || val == "=" || val == "—") continue;
            string norm = NormalizeArabic(val);
            if (norm.Contains("رقم السيار") || norm.Contains("نوع السيار") || norm.Contains("تاريخ") ||
                norm.Contains("قراءه العداد") || norm.Contains("رقم الفاتور") || norm.Contains("كود العميل") ||
                norm.Contains("اسم العميل") || norm.Contains("اسم الشركه"))
            {
                break;
            }
            return val;
        }
        return string.Empty;
    }

    private static string GetRowLastDecimal(List<string> row)
    {
        for (int i = row.Count - 1; i >= 0; i--)
        {
            string val = row[i]?.Trim() ?? "";
            if (decimal.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out _) ||
                decimal.TryParse(val, NumberStyles.Any, new CultureInfo("ar-EG"), out _))
            {
                return val;
            }
        }
        return "0";
    }

    private static decimal ParseLastDecimalInRow(List<string> row)
    {
        for (int i = row.Count - 1; i >= 0; i--)
        {
            string val = row[i]?.Trim() ?? "";
            if (decimal.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal res))
            {
                return res;
            }
        }
        return 0;
    }
}
