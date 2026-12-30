using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Incomes;

public class BulkModel(AppDbContext db) : AppPageModel(db)
{
    [BindProperty(SupportsGet = true)]
    public int[] Ids { get; set; } = [];
    [BindProperty]
    public DateOnly? Date { get; set; }
    [BindProperty]
    public IncomeType? Type { get; set; }
    [BindProperty]
    public bool? Received { get; set; }

    public List<Income> Items { get; private set; } = [];

    private async Task<IActionResult?> Load()
    {
        Ids = Ids.Distinct().ToArray();
        if (Ids.Length is < 1 or > 1000)
        {
            ErrorMessage = L["Select between 1 and 1,000 transactions."];
            return RedirectToPage("Index");
        }
        Items = await Db.Incomes.Where(i => Ids.Contains(i.Id)).ToListAsync();
        return Items.Count == Ids.Length ? null : NotFound();
    }

    public async Task<IActionResult> OnGetAsync() => await Load() ?? Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await Load() is { } result) return result;
        if (Date is null && Type is null && Received is null) Error("Choose at least one change.");
        if (Date is { Year: < 1900 or > 2199 }) Error("Enter a date between 1900 and 2199.");
        if (!ModelState.IsValid) return Page();
        foreach (var income in Items)
        {
            if (Received is not null) await Ledger.Post(income, -1);
            if (Date is DateOnly date) income.Date = date;
            if (Type is IncomeType type) income.Type = type;
            if (Received is bool received)
            {
                income.Received = received;
                await Ledger.Post(income, 1);
            }
        }
        await Db.SaveChangesAsync();
        Message = L["Updated {0} transactions.", Items.Count];
        return RedirectToPage("Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (await Load() is { } result) return result;
        if (!ModelState.IsValid) return Page();
        foreach (var income in Items) await Ledger.Post(income, -1);
        Db.Incomes.RemoveRange(Items);
        await Db.SaveChangesAsync();
        Message = L["Deleted {0} transactions.", Items.Count];
        return RedirectToPage("Index");
    }
}
