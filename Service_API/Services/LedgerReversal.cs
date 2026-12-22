using Entities.Models.Databases;
using Entities.Models.Enums;
using Entities.Models.Tables;

namespace Service_API.Services;

/// <summary>
/// Undo a posted money movement by adding an opposite ledger row dated on the business day of the
/// undo, instead of deleting the original. Deleting would silently change days that were already
/// counted and closed; a reversal keeps every closed day intact and shows the undo in the day it
/// happened (category "إلغاء عمليات ومبالغ مستردة" in the daily closing).
/// </summary>
public static class LedgerReversal
{
    public const string ReferencePrefix = "عكس قيد:";

    public static async Task<FinancialTransaction> ReverseAsync(
        RepositoryContext context, FinancialTransaction original, DateTime when, string reason, string? userName, DateTime insertDate)
    {
        var account = original.Account ?? await context.FinancialAccounts.FindAsync(original.AccountId)
            ?? throw new InvalidOperationException("الحساب المالي لهذه الحركة غير موجود، لا يمكن عكسها.");

        var wasOutflow = original.TransactionType == FinancialTransactionType.Expense
            || (original.TransactionType != FinancialTransactionType.Income && original.BalanceAfter < original.BalanceBefore);

        var before = account.CurrentBalance;
        account.CurrentBalance += wasOutflow ? original.Amount : -original.Amount;

        var reversal = new FinancialTransaction
        {
            BranchId = original.BranchId,
            AccountId = account.Id,
            TransactionType = wasOutflow ? FinancialTransactionType.Income : FinancialTransactionType.Expense,
            Amount = original.Amount,
            BalanceBefore = before,
            BalanceAfter = account.CurrentBalance,
            TransactionDate = when,
            Reference = $"{ReferencePrefix} {original.Reference}".Length > 100
                ? $"{ReferencePrefix} {original.Reference}"[..100]
                : $"{ReferencePrefix} {original.Reference}",
            Notes = $"{reason} (عكس الحركة رقم {original.Id})",
            ExpenseId = original.ExpenseId,
            PurchaseId = original.PurchaseId,
            JobCardId = original.JobCardId,
            ProductReturnId = original.ProductReturnId,
            UserName = userName,
            InsertDate = insertDate
        };
        await context.FinancialTransactions.AddAsync(reversal);
        return reversal;
    }
}
