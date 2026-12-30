using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Accounts;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    public List<BankAccount> Items { get; private set; } = [];
    public RateTable Rates { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Items = await Db.BankAccounts.Include(a => a.Bank).OrderBy(a => a.Name).ToListAsync();
        Rates = await Queries.Rates();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var account = await Db.BankAccounts.SingleOrDefaultAsync(a => a.Id == id);
        if (account is null) return NotFound();
        if (await Db.SavingsActivities.AnyAsync(a => a.SavingsAccountId == id || a.TransferAccountId == id))
        {
            ErrorMessage = L["Delete the related savings activity before deleting this account."];
            return RedirectToPage();
        }
        Db.BankAccounts.Remove(account);
        await Db.SaveChangesAsync();
        return RedirectToPage();
    }
}
