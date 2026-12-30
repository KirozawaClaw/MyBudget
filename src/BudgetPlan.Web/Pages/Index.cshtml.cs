using BudgetPlan.Web.Data;
using BudgetPlan.Web.Services;

namespace BudgetPlan.Web.Pages;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    public Summary Summary { get; private set; } = null!;
    public List<CategoryComparison> Comparison { get; private set; } = [];
    public DateOnly[] Months { get; private set; } = [];
    public List<MonthlySeries> Monthly { get; private set; } = [];
    public SavingsReport Savings { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var month = Billing.FirstOfMonth(Today);
        Summary = await Queries.Summarize(Today);
        Comparison = await Queries.Compare(month);
        Months = Enumerable.Range(0, 6).Select(i => month.AddMonths(i - 5)).ToArray();
        Monthly = await Queries.Monthly(month, 6, null);
        Savings = await Queries.Savings(month, 6);
    }
}
