using System;
using Service_API.Services;
using Xunit;

namespace Ohda_Tests;

public class HistoricalImportTests
{
    [Fact]
    public void Test_SampleLine1_ToyotaCorolla()
    {
        // "فاتوره / 185 مورولا محمد الحلواني ص ج هـ 189"
        string line = "فاتوره / 185 مورولا محمد الحلواني ص ج هـ 189";
        var item = HistoricalCashbookParser.ParseDailyCashbookRow(line, 550, 0, new DateTime(2020, 3, 2), "2-3-2020.xlsx", 5);

        Assert.Equal(HistoricalLineType.Invoice, item.LineType);
        Assert.Equal("185", item.InvoiceNumber);
        Assert.Equal("تويوتا كورولا", item.CarModel);
        Assert.Contains("189", item.CarPlate);
        Assert.Contains("محمد الحلواني", item.ClientName);
        Assert.Equal("صجه189", item.NormalizedPlate);
    }

    [Fact]
    public void Test_SampleLine2_HyundaiElantra()
    {
        // "فاتوره/ 152 اسلام - النترا ل ب ج 7828"
        string line = "فاتوره/ 152 اسلام - النترا ل ب ج 7828";
        var item = HistoricalCashbookParser.ParseDailyCashbookRow(line, 1200, 0, new DateTime(2020, 3, 2), "2-3-2020.xlsx", 6);

        Assert.Equal(HistoricalLineType.Invoice, item.LineType);
        Assert.Equal("152", item.InvoiceNumber);
        Assert.Equal("هيونداي النترا", item.CarModel);
        Assert.Contains("7828", item.CarPlate);
        Assert.Contains("اسلام", item.ClientName);
        Assert.Equal("لبج7828", item.NormalizedPlate);
    }

    [Fact]
    public void Test_SampleLine3_SunriseRio()
    {
        // "فاتوره / سمرايز 59 سياره ري 8142"
        string line = "فاتوره / سمرايز 59 سياره ري 8142";
        var item = HistoricalCashbookParser.ParseDailyCashbookRow(line, 800, 0, new DateTime(2020, 3, 2), "2-3-2020.xlsx", 7);

        Assert.Equal(HistoricalLineType.Invoice, item.LineType);
        Assert.Equal("59", item.InvoiceNumber);
        Assert.Contains("8142", item.CarPlate);
    }

    [Fact]
    public void Test_CashSale_Recognition()
    {
        // "مبيعات نقديه فاتوره / 189"
        string line = "مبيعات نقديه فاتوره / 189";
        var item = HistoricalCashbookParser.ParseDailyCashbookRow(line, 350, 0, new DateTime(2020, 3, 2), "2-3-2020.xlsx", 8);

        Assert.Equal(HistoricalLineType.CashSale, item.LineType);
        Assert.Equal("189", item.InvoiceNumber);
        Assert.Equal("مبيعات نقدية", item.ClientName);
    }

    [Fact]
    public void Test_ExpensesAndAdvances_Ignored()
    {
        var advance = HistoricalCashbookParser.ParseDailyCashbookRow("سلفة محمد كاش", 0, 300, new DateTime(2020, 3, 2), "2-3-2020.xlsx", 9);
        Assert.Equal(HistoricalLineType.Ignored, advance.LineType);
        Assert.Contains("سلفة", advance.ReviewReason);

        var expense = HistoricalCashbookParser.ParseDailyCashbookRow("م / رامز مشتريات بوفيه", 0, 150, new DateTime(2020, 3, 2), "2-3-2020.xlsx", 10);
        Assert.Equal(HistoricalLineType.Ignored, expense.LineType);

        var balance = HistoricalCashbookParser.ParseDailyCashbookRow("ما قبله رصيد درج الخزينة", 0, 0, new DateTime(2020, 3, 2), "2-3-2020.xlsx", 1);
        Assert.Equal(HistoricalLineType.Ignored, balance.LineType);

        var custody = HistoricalCashbookParser.ParseDailyCashbookRow("تسوية عهدة الورشة", 0, 450, new DateTime(2020, 3, 2), "2-3-2020.xlsx", 11);
        Assert.Equal(HistoricalLineType.Ignored, custody.LineType);
    }

    [Fact]
    public void Test_PlateNormalization_IdempotentAndUnifiesArabicCharacters()
    {
        // Letters normalization: ا/أ/إ, ه/هـ/ة, ي/ى, spaces
        string p1 = HistoricalCashbookParser.NormalizePlate("ص ج هـ 189");
        string p2 = HistoricalCashbookParser.NormalizePlate("ص ج ه 189");
        string p3 = HistoricalCashbookParser.NormalizePlate("صجه189");
        string p4 = HistoricalCashbookParser.NormalizePlate("ص ج ة 189");

        Assert.Equal("صجه189", p1);
        Assert.Equal(p1, p2);
        Assert.Equal(p2, p3);
        Assert.Equal(p3, p4);

        string a1 = HistoricalCashbookParser.NormalizePlate("أ ب ج 7828");
        string a2 = HistoricalCashbookParser.NormalizePlate("ا ب ج 7828");
        string a3 = HistoricalCashbookParser.NormalizePlate("إ ب ج 7828");
        Assert.Equal("ابج7828", a1);
        Assert.Equal(a1, a2);
        Assert.Equal(a2, a3);
    }
}
