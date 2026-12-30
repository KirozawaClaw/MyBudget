using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Lending;

public class DetailsModel(AppDbContext db) : AppPageModel(db)
{
    public Expense Expense { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var expense = await Db.Expenses
            .Include(e => e.Shares).ThenInclude(s => s.Repayments).ThenInclude(r => r.BankAccount)
            .SingleOrDefaultAsync(e => e.Id == id);
        if (expense is null) return NotFound();
        Expense = expense;
        return Page();
    }

    public async Task<IActionResult> OnPostRepayAsync(int id, int shareId, DateOnly? date, decimal amount, int? bankAccountId)
    {
        var share = await Db.LoanShares.Include(s => s.Repayments).Include(s => s.Expense)
            .SingleOrDefaultAsync(s => s.Id == shareId && s.ExpenseId == id);
        if (share is null) return NotFound();

        await ValidateAccount(bankAccountId, share.Expense!.Currency);
        if (date is null || amount <= 0 || amount > share.Outstanding)
            Error("Enter a date and an amount no larger than what is owed.");
        if (!ModelState.IsValid)
        {
            ErrorMessage = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToPage(new { id });
        }

        var repayment = new Repayment { LoanShareId = shareId, Date = date!.Value, Amount = amount, BankAccountId = bankAccountId };
        Db.Repayments.Add(repayment);
        await Ledger.Post(repayment, 1);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var repayment = await Db.Repayments.Include(r => r.LoanShare).SingleOrDefaultAsync(r => r.Id == id);
        if (repayment is null) return NotFound();
        await Ledger.Post(repayment, -1);
        Db.Repayments.Remove(repayment);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { id = repayment.LoanShare!.ExpenseId });
    }
}
