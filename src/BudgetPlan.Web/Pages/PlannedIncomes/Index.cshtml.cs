using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.PlannedIncomes;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public string? Month { get; set; }
    public DateOnly SelectedMonth { get; private set; }
    public List<PlannedIncome> Items { get; private set; } = [];
    public List<IncomeComparison> Comparison { get; private set; } = [];
    public string Currency { get; private set; } = "";

    public async Task OnGetAsync()
    {
        var filter = await SavedFilters("planned-incomes");
        if (!Request.Query.ContainsKey(nameof(Month))) Month = filter.Month.ToString("yyyy-MM");
        SelectedMonth = Fmt.ParseMonth(Month);
        Month = SelectedMonth.ToString("yyyy-MM");
        filter.Month = SelectedMonth;
        await Db.SaveChangesAsync();
        Items = await Db.PlannedIncomes.Where(p => p.Month == SelectedMonth).OrderBy(p => p.Name).ToListAsync();
        Comparison = await Queries.CompareIncome(SelectedMonth);
        Currency = (await Queries.Rates()).Base;
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var plan = await Db.PlannedIncomes.SingleOrDefaultAsync(p => p.Id == id);
        if (plan is null) return NotFound();
        Db.PlannedIncomes.Remove(plan);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { Month });
    }
}
