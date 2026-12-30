using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Expenses;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public string? Month { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? CategoryId { get; set; }

    public DateOnly SelectedMonth { get; private set; }
    public List<Expense> Items { get; private set; } = [];
    public RateTable Rates { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var filter = await SavedFilters("expenses");
        if (!Request.Query.ContainsKey(nameof(Month))) Month = filter.Month.ToString("yyyy-MM");
        if (!Request.Query.ContainsKey(nameof(CategoryId))) CategoryId = filter.CategoryId;
        CategoryId = await ValidFilterCategory(CategoryId);
        SelectedMonth = Fmt.ParseMonth(Month);
        Month = SelectedMonth.ToString("yyyy-MM");
        filter.Month = SelectedMonth;
        filter.CategoryId = CategoryId;
        await Db.SaveChangesAsync();
        var from = SelectedMonth;
        var to = from.AddMonths(1);
        Items = await Db.Expenses
            .Include(e => e.Category).Include(e => e.BankAccount).Include(e => e.CreditCard).Include(e => e.Shares)
            .Where(e => e.Date >= from && e.Date < to && (CategoryId == null || e.CategoryId == CategoryId))
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
            .ToListAsync();
        Rates = await Queries.Rates();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var expense = await Db.Expenses.Include(e => e.Shares).ThenInclude(s => s.Repayments)
            .SingleOrDefaultAsync(e => e.Id == id);
        if (expense is null) return NotFound();

        await Ledger.Post(expense, -1);
        foreach (var repayment in expense.Shares.SelectMany(s => s.Repayments))
            await Ledger.Post(repayment, -1);
        Db.Expenses.Remove(expense);
        await Db.SaveChangesAsync();
        return RedirectToPage(new { Month, CategoryId });
    }
}
