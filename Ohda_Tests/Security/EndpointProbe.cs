using System.Collections;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Ohda_Tests.Security;

/// <summary>Builds a request for any endpoint from its metadata, aimed at one branch's rows.</summary>
public static class EndpointProbe
{
    public static string Key(ApiDescription d) => $"{d.HttpMethod} /{d.RelativePath}";
    public static string Action(ApiDescription d) => d.ActionDescriptor is ControllerActionDescriptor c ? $"{c.ControllerName}Controller.{c.ActionName}" : "";

    public static string Url(ApiDescription d, Target t, int? queryBranch = null)
    {
        var url = "/" + d.RelativePath;
        var query = new List<string>();
        foreach (var p in d.ParameterDescriptions)
        {
            if (p.Source.Id == "Path")
                url = System.Text.RegularExpressions.Regex.Replace(url, @"\{" + p.Name + @"(:[^}]*)?\}", Uri.EscapeDataString(PathValue(d, p, t)), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            else if (p.Source.Id == "Query" && Id(p.Name) && !p.Name.Equals("branchId", StringComparison.OrdinalIgnoreCase))
                query.Add($"{p.Name}={t.Id}");
            else if (p.Source.Id == "Query" && p.Name.ToLower() is ("q" or "query" or "term" or "search" or "searchterm" or "keyword" or "text"))
                query.Add($"{p.Name}=LEAK");
            else if (p.Source.Id == "Query" && p.Name == "date") query.Add($"date={DateTime.UtcNow:yyyy-MM-dd}");
            else if (p.Source.Id == "Query" && p.Name == "overrideDays") query.Add("overrideDays=365");
            else if (p.Source.Id == "Query" && p.Name == "supplierInvoiceNumber") query.Add($"{p.Name}={t.Marker}_Purchase_SupplierInvoiceNumber");
        }
        if (queryBranch != null) query.Add("branchId=" + queryBranch);
        return query.Count == 0 ? url : url + "?" + string.Join("&", query);
    }

    private static string PathValue(ApiDescription d, ApiParameterDescription p, Target t)
    {
        var c = Action(d);
        if (c.StartsWith("Branches")) return t.BranchId.ToString();
        if (c.StartsWith("PageController")) return "1";
        return p.Name.ToLower() switch
        {
            "year" => DateTime.UtcNow.Year.ToString(),
            "month" => DateTime.UtcNow.Month.ToString(),
            "pageid" => "1",
            "token" => Cut($"{t.Marker}_JobCard_DocumentToken", 200),
            "barcode" => $"{t.Marker}_Product_Barcode",
            "serialnumber" => $"{t.Marker}_ProductItem_SerialNumber",
            "plate" => $"{t.Marker}_Vehicle_PlateNumber",
            "code" or "typecode" => $"{t.Marker}_LookupType_Code".ToLower(),
            "entitytype" => "products",
            "reporttype" => "inventory",
            _ => t.Id.ToString()
        };
    }

    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;
    private static bool Id(string n) => n.EndsWith("Id", StringComparison.OrdinalIgnoreCase);

    public static HttpContent? Body(ApiDescription d, Target t)
    {
        var body = d.ParameterDescriptions.FirstOrDefault(p => p.Source.Id == "Body");
        if (body != null)
        {
            var value = Fill(body.Type, t, 0);
            if (value is Dictionary<string, object?> top)
            {
                // A new account needs an unused id, and a scan needs a barcode that exists.
                if (Action(d) is "AuthController.Create" or "AuthController.Register") top.Remove("Id");
                if (Key(d).EndsWith("/scan"))
                    foreach (var k in top.Keys.Where(k => k.Contains("Barcode")).ToList()) top[k] = $"{t.Marker}_Product_Barcode";
            }
            return new StringContent(System.Text.Json.JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
        }
        if (d.ParameterDescriptions.Any(p => p.Source.Id is "FormFile" or "Form"))
        {
            var form = new MultipartFormDataContent();
            foreach (var p in d.ParameterDescriptions.Where(p => p.Source.Id is "FormFile" or "Form"))
                if (typeof(IFormFile).IsAssignableFrom(p.Type) || p.Type == typeof(IFormFileCollection) || typeof(IEnumerable<IFormFile>).IsAssignableFrom(p.Type))
                    form.Add(new ByteArrayContent([1, 2, 3]), p.Name, "probe.png");
                else form.Add(new StringContent("1"), p.Name);
            return form;
        }
        return d.HttpMethod is "POST" or "PUT" or "PATCH" ? new StringContent("{}", Encoding.UTF8, "application/json") : null;
    }

    private static object? Fill(Type type, Target t, int depth, string name = "")
    {
        var ty = Nullable.GetUnderlyingType(type) ?? type;
        if (ty == typeof(string)) return name.Contains("NationalId") ? "29001011234567" : name.Contains("Json") ? "{}" : name.EndsWith("Time") ? "14:00" : name == "EntityType" ? "supplier" : name.Contains("Phone") ? "01012345678" : name.Contains("Email") ? $"p{Guid.NewGuid():N}@probe.test"
            : name.Contains("Username") || name is "SKU" or "Barcode" or "Code" or "InvoiceNumber" or "SerialNumber" ? "PRB" + Guid.NewGuid().ToString("N")[..10] : "PROBE";
        if (ty.Name == "PaymentMethod") return Enum.Parse(ty, "Cash"); // the only method with a seeded account
        if (ty.IsEnum) { var v = Enum.GetValues(ty); return v.Length > 1 ? v.GetValue(1) : v.GetValue(0); }
        if (ty == typeof(bool)) return !(name.Contains("Draft") || name.Contains("Track") || name.Contains("Expiry") || name.Contains("Deleted"));
        if (ty == typeof(DateTime)) return DateTime.UtcNow;
        if (ty == typeof(DateOnly)) return DateOnly.FromDateTime(DateTime.UtcNow);
        if (ty == typeof(TimeSpan)) return name.Contains("End") ? TimeSpan.FromHours(16) : TimeSpan.FromHours(14);
        if (ty.IsPrimitive || ty == typeof(decimal))
        {
            object n = name.Equals("BranchId", StringComparison.OrdinalIgnoreCase) ? t.BranchId : name == "PageId" ? 1 : Id(name) && name != "Paid" ? t.Id
                : name == "Year" ? DateTime.UtcNow.Year : name == "Month" ? DateTime.UtcNow.Month : 1;
            return Convert.ChangeType(n, ty);
        }
        if (depth > 3) return null;
        if (typeof(IDictionary).IsAssignableFrom(ty)) return null;
        var item = ty.IsArray ? ty.GetElementType() : ty.IsGenericType && typeof(IEnumerable).IsAssignableFrom(ty) ? ty.GetGenericArguments()[0] : null;
        if (item != null)
        {
            var list = new List<object>();
            var v = Id(name.TrimEnd('s')) && item.IsPrimitive ? Convert.ChangeType(t.Id, item) : Fill(item, t, depth + 1, name);
            if (v != null) list.Add(v.GetType().IsEnum ? Convert.ToInt32(v) : v);
            return list;
        }
        if (!ty.IsClass || ty == typeof(object)) return null;
        var bag = new Dictionary<string, object?>();
        foreach (var p in ty.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && p.GetIndexParameters().Length == 0))
        {
            var v = Fill(p.PropertyType, t, depth + 1, p.Name);
            if (v != null) bag[p.Name] = v.GetType().IsEnum ? Convert.ToInt32(v) : v;
        }
        return bag;
    }

    /// <summary>Text we sent ourselves is not a leak, so it is removed before looking for the marker.</summary>
    public static bool Leaks(ApiDescription d, string text, Target t)
    {
        foreach (var p in d.ParameterDescriptions.Where(p => p.Source.Id == "Path"))
            text = text.Replace(PathValue(d, p, t), "", StringComparison.OrdinalIgnoreCase);
        if (Key(d).EndsWith("/scan")) text = text.Replace($"{t.Marker}_Product_Barcode", "", StringComparison.OrdinalIgnoreCase);
        return text.Contains(t.Marker, StringComparison.OrdinalIgnoreCase);
    }
}
