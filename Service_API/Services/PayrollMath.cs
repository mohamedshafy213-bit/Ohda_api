namespace Service_API.Services;

public static class PayrollMath
{
    public static bool TryCalculateNet(decimal basePay, decimal bonus, decimal commission, decimal deductions, decimal loanInstallment, out decimal net)
    {
        net = 0;
        if (basePay < 0 || bonus < 0 || commission < 0 || deductions < 0 || loanInstallment < 0) return false;
        var gross = basePay + bonus + commission;
        var totalDeductions = deductions + loanInstallment;
        if (totalDeductions > gross) return false;
        net = gross - totalDeductions;
        return true;
    }

    public static decimal ProposeLoanInstallment(decimal monthlyInstallment, decimal remainingBalance, decimal grossPay)
        => Math.Max(0, Math.Min(monthlyInstallment, Math.Min(remainingBalance, grossPay)));
}
