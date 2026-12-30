using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using BudgetPlan.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace BudgetPlan.Web.Pages;

public abstract class AppPageModel(AppDbContext db) : PageModel
{
    protected AppDbContext Db { get; } = db;

    private IStringLocalizer? _localizer;
    protected IStringLocalizer L =>
        _localizer ??= HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();

    protected BudgetQueries Queries => HttpContext.RequestServices.GetRequiredService<BudgetQueries>();
    protected Ledger Ledger => HttpContext.RequestServices.GetRequiredService<Ledger>();

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    protected void Error(string key, params object[] args) => ModelState.AddModelError("", L[key, args]);

    protected async Task<SavedFilter> SavedFilters(string page)
    {
        var filter = await Db.SavedFilters.SingleOrDefaultAsync(f => f.Page == page);
        if (filter is not null) return filter;
        filter = new SavedFilter { Page = page, Month = Billing.FirstOfMonth(Today) };
        Db.SavedFilters.Add(filter);
        return filter;
    }

    protected async Task<int?> ValidFilterCategory(int? categoryId)
    {
        if (categoryId is null || await Db.Categories.AnyAsync(c => c.Id == categoryId)) return categoryId;
        Error("The selected category is no longer available. Showing all categories.");
        ModelState.Remove("CategoryId");
        return null;
    }

    public async Task<List<SelectListItem>> CurrencyOptions() =>
        (await Queries.Rates()).Currencies.Select(c => new SelectListItem(c, c)).ToList();

    public List<SelectListItem> EnumOptions<T>() where T : struct, Enum =>
        Enum.GetNames<T>().Select(n => new SelectListItem(L[n], n)).ToList();

    public Task<List<SelectListItem>> BankOptions() =>
        Db.Banks.OrderBy(b => b.Name).Select(b => new SelectListItem(b.Name, b.Id.ToString())).ToListAsync();

    public async Task<List<SelectListItem>> CategoryOptions() =>
        (await Db.Categories.AsNoTracking().ToListAsync())
        .Select(c => new SelectListItem(CategoryNames.Display(c.Name, L), c.Id.ToString()))
        .OrderBy(c => c.Text).ToList();

    public Task<List<SelectListItem>> InstitutionOptions() =>
        Db.Institutions.OrderBy(i => i.Name).Select(i => new SelectListItem(i.Name, i.Id.ToString())).ToListAsync();

    public async Task<List<CurrencyOption>> InstitutionCurrencyOptions() =>
        (await Db.Institutions.AsNoTracking().OrderBy(i => i.Name).ToListAsync())
        .Select(i => new CurrencyOption(i.Id, i.Name, i.Currency)).ToList();

    /// <summary>Accounts carry their currency so the form can select it automatically.</summary>
    public async Task<List<CurrencyOption>> AccountOptions(AccountType? type = null) =>
        (await Db.BankAccounts.Include(a => a.Bank).Where(a => type == null || a.Type == type)
            .OrderBy(a => a.Name).ToListAsync())
        .Select(a => new CurrencyOption(a.Id, $"{a.Name} ({a.Bank!.Name}, {a.Currency})", a.Currency)).ToList();

    public async Task<List<CurrencyOption>> CardOptions() =>
        (await Db.CreditCards.Include(c => c.Bank).OrderBy(c => c.Name).ToListAsync())
        .Select(c => new CurrencyOption(c.Id, $"{c.Name} ({c.Bank!.Name}, {c.Currency})", c.Currency)).ToList();

    protected async Task ValidateCurrency(string? currency)
    {
        if (currency is null || !(await Queries.Rates()).Currencies.Contains(currency))
            Error("Select a valid currency.");
    }

    /// <summary>An optional account must belong to the user and use the given currency.</summary>
    protected async Task ValidateAccount(int? accountId, string currency)
    {
        if (accountId is null) return;
        var account = await Db.BankAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId);
        if (account is null) Error("Select a valid bank account.");
        else if (account.Currency != currency) Error("The bank account uses {0}; the currency must match.", account.Currency);
    }
}

public record CurrencyOption(int Id, string Text, string Currency);
