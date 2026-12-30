using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Planned;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public string? Month { get; set; }

    public DateOnly SelectedMonth { get; private set; }
    public List<PlannedExpense> Items { get; private set; } = [];
    public List<CategoryComparison> Comparison { get; private set; } = [];
    public string Currency { get; private set; } = "";

    public async Task OnGetAsync()
    {
        var filter = await SavedFilters("planned");
        if (!Request.Query.ContainsKey(nameof(Month))) Month = filter.Month.ToString("yyyy-MM");
        SelectedMonth = Fmt.ParseMonth(Month);
        Month = SelectedMonth.ToString("yyyy-MM");
        filter.Month = SelectedMonth;
        await Db.SaveChangesAsync();
        var month = SelectedMonth;
        Items = await Db.PlannedExpenses.Include(p => p.Category).Where(p => p.Month == month)
            .OrderBy(p => p.Name).ToListAsync();
        Comparison = await Queries.Compare(month);
        Currency = (await Queries.Rates()).Base;
    }

    public async Task<IActionResult> OnPostCopyAsync()
    {
        var month = Fmt.ParseMonth(Month);
        var previous = month.AddMonths(-1);
        if (await Db.PlannedExpenses.AnyAsync(p => p.Month == month))
        {
            ErrorMessage = L["This month already has planned expenses."];
        }
        else
        {
            foreach (var p in await Db.PlannedExpenses.AsNoTracking().Where(p => p.Month == previous).ToListAsync())
                Db.PlannedExpenses.Add(new PlannedExpense
                {
                    Month = month, Name = p.Name, CategoryId = p.CategoryId, Amount = p.Amount, Currency = p.Currency
                });
            await Db.SaveChangesAsync();
        }
        return RedirectToPage(new { Month });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var item = await Db.PlannedExpenses.SingleOrDefaultAsync(p => p.Id == id);
        if (item is null) return NotFound();
        Db.PlannedExpenses.Remove(item);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { Month });
    }
}
