using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Banks;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    public List<Bank> Items { get; private set; } = [];

    public async Task OnGetAsync() => Items = await Db.Banks.OrderBy(b => b.Name).ToListAsync();

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var bank = await Db.Banks.SingleOrDefaultAsync(b => b.Id == id);
        if (bank is null) return NotFound();
        if (await Db.BankAccounts.AnyAsync(a => a.BankId == id) || await Db.CreditCards.AnyAsync(c => c.BankId == id))
        {
            ErrorMessage = L["This bank has accounts or cards. Delete or move them first."];
        }
        else
        {
            Db.Banks.Remove(bank);
            await Db.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
