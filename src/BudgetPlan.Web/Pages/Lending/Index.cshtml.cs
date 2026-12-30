using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Lending;

public class IndexModel(AppDbContext db) : AppPageModel(db)
{
    public record Person(string Name, decimal Owed, decimal Repaid);

    public List<Expense> Items { get; private set; } = [];
    public List<Person> People { get; private set; } = [];
    public RateTable Rates { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Rates = await Queries.Rates();
        Items = await Db.Expenses.Include(e => e.Shares).ThenInclude(s => s.Repayments)
            .Where(e => e.Shares.Any()).OrderByDescending(e => e.Date).ToListAsync();
        People = Items.SelectMany(e => e.Shares.Select(s => (Share: s, e.Currency)))
            .GroupBy(x => x.Share.Person, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new Person(g.Key,
                g.Sum(x => Rates.ToBase(x.Share.Amount, x.Currency)),
                g.Sum(x => Rates.ToBase(x.Share.Repaid, x.Currency))))
            .OrderByDescending(p => p.Owed - p.Repaid).ToList();
    }
}
