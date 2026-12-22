using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;
using Microsoft.EntityFrameworkCore;

namespace Service_API.Services;

/// <summary>
/// Picks the financial account a payment must be posted to, from its payment method.
/// Rule: money is never posted to an account of another type. Before this, a payment by
/// InstaPay (or bank) in a branch without such an account was silently taken from the cash
/// drawer, which made the cash drawer differ from the daily closing figures. A missing
/// account now stops the operation with a clear message instead.
/// </summary>
public static class PaymentAccountResolver
{
    public static FinancialAccountType AccountTypeFor(PaymentMethod method) => method switch
    {
        PaymentMethod.Card or PaymentMethod.BankTransfer => FinancialAccountType.BankAccount,
        PaymentMethod.InstaPay => FinancialAccountType.InstaPay,
        _ => FinancialAccountType.CashBox
    };

    private static string AccountLabel(FinancialAccountType type) => type switch
    {
        FinancialAccountType.BankAccount => "حساب بنكي / فيزا",
        FinancialAccountType.InstaPay or FinancialAccountType.DigitalWallet => "محفظة إنستاباي",
        _ => "درج الكاش"
    };

    public static async Task<FinancialAccount> ResolveAsync(RepositoryContext context, int branchId, PaymentMethod method)
    {
        var type = AccountTypeFor(method);
        var account = await context.FinancialAccounts
            .Where(a => a.BranchId == branchId && a.IsActive && !a.IsDeleted
                && (a.AccountType == type
                    || (type == FinancialAccountType.InstaPay && a.AccountType == FinancialAccountType.DigitalWallet)))
            .OrderBy(a => a.AccountType == type ? 0 : 1)
            .ThenBy(a => a.Id)
            .FirstOrDefaultAsync();

        return account ?? throw new InvalidOperationException(
            $"لا يوجد {AccountLabel(type)} نشط لهذا الفرع، لذلك لم يتم تسجيل العملية. " +
            "أضف الحساب من شاشة الخزائن والحسابات أو اختر طريقة دفع أخرى (حتى لا تُسجل الأموال في حساب خاطئ).");
    }
}
