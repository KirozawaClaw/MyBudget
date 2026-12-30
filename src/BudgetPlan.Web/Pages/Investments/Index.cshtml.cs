using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Investments;

public class IndexModel(AppDbContext db, IStockPriceProvider prices) : AppPageModel(db)
{
    public List<Institution> Institutions { get; private set; } = [];
    public List<InvestmentSnapshot> History { get; private set; } = [];
    public RateTable Rates { get; private set; } = null!;
    public decimal Total { get; private set; }
    public bool OnlinePricesAvailable => prices.IsConfigured;

    public async Task OnGetAsync()
    {
        await Queries.Snapshot(Today);
        (Institutions, Rates, Total) = await Queries.Portfolio(Today);
        History = await Db.InvestmentSnapshots.OrderBy(s => s.Date).ToListAsync();
    }

    public async Task<IActionResult> OnPostRefreshAsync(CancellationToken ct)
    {
        if (!prices.IsConfigured)
        {
            ErrorMessage = L["Online prices are not configured on this server."];
            return RedirectToPage();
        }

        var holdings = await Db.StockHoldings.Where(s => s.PriceSource == PriceSource.Online).ToListAsync(ct);
        var failed = new List<string>();
        foreach (var group in holdings.GroupBy(h => h.Symbol))
        {
            if (await prices.GetPrice(group.Key, ct) is not decimal price)
            {
                failed.Add(group.Key);
                continue;
            }
            foreach (var holding in group)
            {
                holding.CurrentPrice = price;
                holding.PriceUpdatedAt = DateTime.UtcNow;
            }
        }
        await Db.SaveChangesAsync(ct);

        if (failed.Count > 0) ErrorMessage = L["No price could be obtained for: {0}", string.Join(", ", failed)];
        else Message = L["Prices updated."];
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteInstitutionAsync(int id)
    {
        var institution = await Db.Institutions.SingleOrDefaultAsync(i => i.Id == id);
        if (institution is null) return NotFound();
        if (await Db.InvestmentPlans.AnyAsync(p => p.InstitutionId == id) || await Db.StockHoldings.AnyAsync(s => s.InstitutionId == id))
        {
            ErrorMessage = L["This institution has plans or stocks. Delete them first."];
        }
        else
        {
            Db.Institutions.Remove(institution);
            await Db.SaveChangesAsync();
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeletePlanAsync(int id)
    {
        var plan = await Db.InvestmentPlans.SingleOrDefaultAsync(p => p.Id == id);
        if (plan is null) return NotFound();
        Db.InvestmentPlans.Remove(plan);
        await Db.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteStockAsync(int id)
    {
        var stock = await Db.StockHoldings.SingleOrDefaultAsync(s => s.Id == id);
        if (stock is null) return NotFound();
        Db.StockHoldings.Remove(stock);
        await Db.SaveChangesAsync();
        return RedirectToPage();
    }
}
