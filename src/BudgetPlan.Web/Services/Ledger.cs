using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Services;

/// <summary>
/// Keeps bank account balances in step with money movements. Call with +1 when a record is
/// created and -1 when it is removed (an edit is -1 with the old values, then +1 with the new).
/// Nothing is persisted until the caller saves.
/// </summary>
public class Ledger(AppDbContext db)
{
    public Task Post(Expense e, int sign) => Move(e.BankAccountId, -sign * e.Amount);

    public Task Post(Income i, int sign) => Move(i.Received ? i.BankAccountId : null, sign * i.Amount);

    public Task Post(CardPayment p, int sign) => Move(p.BankAccountId, -sign * p.Amount);

    public Task Post(Repayment r, int sign) => Move(r.BankAccountId, sign * r.Amount);

    public async Task Post(SavingsActivity activity, int sign)
    {
        var delta = sign * (activity.Type == SavingsActivityType.Withdrawal ? -activity.Amount : activity.Amount);
        var savings = await db.BankAccounts.SingleAsync(a => a.Id == activity.SavingsAccountId);
        savings.Balance += delta;
        if (activity.TransferAccountId is int accountId)
        {
            var transfer = await db.BankAccounts.SingleAsync(a => a.Id == accountId);
            transfer.Balance -= delta;
        }
    }

    private async Task Move(int? accountId, decimal delta)
    {
        if (accountId is null) return;
        var account = await db.BankAccounts.SingleOrDefaultAsync(a => a.Id == accountId);
        if (account is not null) account.Balance += delta;
    }
}
