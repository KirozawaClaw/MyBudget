using System.Security.Claims;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    public Summary Summary { get; private set; } = null!;
    public List<CategoryComparison> Comparison { get; private set; } = [];
    public DateOnly[] Months { get; private set; } = [];
    public List<MonthlySeries> Monthly { get; private set; } = [];
    public SavingsReport Savings { get; private set; } = null!;
    public MonthPlan Plan { get; private set; } = null!;
    public decimal[] MonthlyTotals { get; private set; } = [];

    public async Task<IActionResult> OnPostGoalAsync(int? percent)
    {
        if (!ModelState.IsValid || percent is not (>= 0 and <= 100))
        {
            ErrorMessage = L["Enter a savings goal between 0 and 100."];
            return RedirectToPage();
        }
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        (await Db.Users.SingleAsync(u => u.Id == userId)).SavingsGoalPercent = percent.Value;
        await Db.SaveChangesAsync();
        Message = L["Savings goal updated."];
        return RedirectToPage();
    }

    public async Task OnGetAsync()
    {
        var month = Billing.FirstOfMonth(Today);
        Summary = await Queries.Summarize(Today);
        Comparison = await Queries.Compare(month);
        Months = Enumerable.Range(0, 6).Select(i => month.AddMonths(i - 5)).ToArray();
        Monthly = await Queries.Monthly(month, 6, null);
        Savings = await Queries.Savings(month, 6);
        Plan = await Queries.PlanMonth(Today, Summary);
        MonthlyTotals = Enumerable.Range(0, Months.Length).Select(i => Monthly.Sum(m => m.Amounts[i])).ToArray();
    }
}
