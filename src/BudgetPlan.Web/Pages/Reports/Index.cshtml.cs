using BudgetPlan.Web.Data;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace BudgetPlan.Web.Pages.Reports;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public string? Month { get; set; }

    [BindProperty(SupportsGet = true)]
    public int Months { get; set; } = 12;

    [BindProperty(SupportsGet = true)]
    public int? CategoryId { get; set; }

    public DateOnly LastMonth { get; private set; }
    public DateOnly[] Columns { get; private set; } = [];
    public List<MonthlySeries> Series { get; private set; } = [];
    public string Currency { get; private set; } = "";

    public async Task OnGetAsync()
    {
        var filter = await SavedFilters("reports");
        if (!Request.Query.ContainsKey(nameof(Month))) Month = filter.Month.ToString("yyyy-MM");
        if (!Request.Query.ContainsKey(nameof(Months))) Months = filter.Months;
        if (!Request.Query.ContainsKey(nameof(CategoryId))) CategoryId = filter.CategoryId;
        CategoryId = await ValidFilterCategory(CategoryId);
        LastMonth = Fmt.ParseMonth(Month);
        Months = Math.Clamp(Months, 1, 36);
        Month = LastMonth.ToString("yyyy-MM");
        filter.Month = LastMonth;
        filter.Months = Months;
        filter.CategoryId = CategoryId;
        await Db.SaveChangesAsync();
        Columns = Enumerable.Range(0, Months).Select(i => LastMonth.AddMonths(i + 1 - Months)).ToArray();
        Series = await Queries.Monthly(LastMonth, Months, CategoryId);
        Currency = (await Queries.Rates()).Base;
    }
}
