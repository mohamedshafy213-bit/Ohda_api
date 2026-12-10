namespace Service_API.Services;

/// <summary>Shared month close salary cost rule used by preview and committed close.</summary>
public static class MonthProfitCalculator
{
    public static decimal EffectiveSalaryExpense(
        decimal paidPayroll,
        decimal totalPayroll,
        decimal recordedSalaryExpenses)
    {
        if (paidPayroll > 0m)
            return paidPayroll;
        if (totalPayroll > 0m)
            return totalPayroll;
        return recordedSalaryExpenses;
    }
}
