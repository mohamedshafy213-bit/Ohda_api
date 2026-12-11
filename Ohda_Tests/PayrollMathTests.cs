using Service_API.Services;

namespace Ohda_Tests;

public class PayrollMathTests
{
    [Fact]
    public void NegativeNetIsRejectedWhenNoWorkWasEarned()
    {
        Assert.False(PayrollMath.TryCalculateNet(0, 0, 0, 0, 200, out var net));
        Assert.Equal(0, net);
    }

    [Fact]
    public void LoanInstallmentCannotExceedRemainingBalanceOrGrossPay()
    {
        Assert.Equal(300, PayrollMath.ProposeLoanInstallment(500, 300, 1_000));
        Assert.Equal(250, PayrollMath.ProposeLoanInstallment(500, 900, 250));
    }

    [Fact]
    public void SalaryNetIncludesAllDeductionsAndAllowsZeroButNotNegative()
    {
        Assert.True(PayrollMath.TryCalculateNet(1_000, 100, 50, 250, 500, out var net));
        Assert.Equal(400, net);
        Assert.False(PayrollMath.TryCalculateNet(1_000, 0, 0, 250, 800, out _));
    }

    [Fact]
    public void ThreeThousandLoanAtFiveHundredPerMonthIsClearedInSixPayrolls()
    {
        var balance = 3_000m;
        for (var month = 0; month < 6; month++)
        {
            var installment = PayrollMath.ProposeLoanInstallment(500m, balance, 2_000m);
            balance -= installment;
        }
        Assert.Equal(0m, balance);
    }
}
