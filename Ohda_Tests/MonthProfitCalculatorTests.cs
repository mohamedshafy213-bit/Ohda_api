using Service_API.Services;

namespace Ohda_Tests;

public class MonthProfitCalculatorTests
{
    [Fact]
    public void EffectiveSalaryExpense_UsesPaidPayrollWhenAvailable()
    {
        Assert.Equal(750m, MonthProfitCalculator.EffectiveSalaryExpense(750m, 900m, 850m));
    }

    [Fact]
    public void EffectiveSalaryExpense_IncludesUnpaidPayrollWhenNothingWasPaid()
    {
        Assert.Equal(900m, MonthProfitCalculator.EffectiveSalaryExpense(0m, 900m, 850m));
    }

    [Fact]
    public void EffectiveSalaryExpense_FallsBackToRecordedSalaryExpenseWithoutPayroll()
    {
        Assert.Equal(850m, MonthProfitCalculator.EffectiveSalaryExpense(0m, 0m, 850m));
    }
}
