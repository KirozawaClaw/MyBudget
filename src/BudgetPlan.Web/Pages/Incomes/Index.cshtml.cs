using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Incomes;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public string? Month { get; set; }

    public DateOnly SelectedMonth { get; private set; }
    public List<Income> Items { get; private set; } = [];
    public RateTable Rates { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var filter = await SavedFilters("incomes");
        if (!Request.Query.ContainsKey(nameof(Month))) Month = filter.Month.ToString("yyyy-MM");
        SelectedMonth = Fmt.ParseMonth(Month);
        Month = SelectedMonth.ToString("yyyy-MM");
        filter.Month = SelectedMonth;
        await Db.SaveChangesAsync();
        var from = SelectedMonth;
        var to = from.AddMonths(1);
        Items = await Db.Incomes.Include(i => i.BankAccount).Where(i => i.Date >= from && i.Date < to)
            .OrderByDescending(i => i.Date).ToListAsync();
        Rates = await Queries.Rates();
    }

    public async Task<IActionResult> OnPostReceivedAsync(int id)
    {
        var income = await Db.Incomes.SingleOrDefaultAsync(i => i.Id == id);
        if (income is null) return NotFound();
        if (!income.Received)
        {
            income.Received = true;
            await Ledger.Post(income, 1);
            await Db.SaveChangesAsync();
        }
        return RedirectToPage(new { Month });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var income = await Db.Incomes.SingleOrDefaultAsync(i => i.Id == id);
        if (income is null) return NotFound();
        await Ledger.Post(income, -1);
        Db.Incomes.Remove(income);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { Month });
    }
}
