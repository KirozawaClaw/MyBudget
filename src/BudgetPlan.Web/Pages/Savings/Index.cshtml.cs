using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Savings;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public string? Month { get; set; }

    public DateOnly SelectedMonth { get; private set; }
    public List<SavingsActivity> Items { get; private set; } = [];
    public SavingsReport Report { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var filter = await SavedFilters("savings");
        if (!Request.Query.ContainsKey(nameof(Month))) Month = filter.Month.ToString("yyyy-MM");
        SelectedMonth = Fmt.ParseMonth(Month);
        Month = SelectedMonth.ToString("yyyy-MM");
        filter.Month = SelectedMonth;
        await Db.SaveChangesAsync();
        var to = SelectedMonth.AddMonths(1);
        Items = await Db.SavingsActivities.AsNoTracking().Include(a => a.SavingsAccount).Include(a => a.TransferAccount)
            .Where(a => a.Date >= SelectedMonth && a.Date < to).OrderByDescending(a => a.Date).ThenByDescending(a => a.Id)
            .ToListAsync();
        Report = await Queries.Savings(SelectedMonth, 6);
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var activity = await Db.SavingsActivities.SingleOrDefaultAsync(a => a.Id == id);
        if (activity is null) return NotFound();
        await Ledger.Post(activity, -1);
        Db.SavingsActivities.Remove(activity);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { Month });
    }
}
