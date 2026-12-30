using System.ComponentModel.DataAnnotations;
using BudgetPlan.Web.Data;
using BudgetPlan.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BudgetPlan.Web.Pages.Account;

public class SettingsModel(AppDbContext db, UserManager<AppUser> users, SignInManager<AppUser> signIn) : AppPageModel(db)
{
    public string BaseCurrency { get; private set; } = "";
    public List<ExchangeRate> Rates { get; private set; } = [];

    public async Task OnGetAsync()
    {
        BaseCurrency = (await Queries.Rates()).Base;
        Rates = await Db.ExchangeRates.OrderBy(r => r.Code).ToListAsync();
    }

    public async Task<IActionResult> OnPostRateAsync(string? code, decimal rate)
    {
        code = code?.Trim().ToUpperInvariant();
        var baseCurrency = (await Queries.Rates()).Base;
        if (code is not { Length: 3 } || !code.All(char.IsAsciiLetterUpper) || code == baseCurrency
            || rate is <= 0 or > 1_000_000_000)
        {
            ErrorMessage = L["Enter a three-letter currency code other than your main currency, and a rate greater than zero."];
            return RedirectToPage();
        }

        var existing = await Db.ExchangeRates.SingleOrDefaultAsync(r => r.Code == code);
        if (existing is null) Db.ExchangeRates.Add(new ExchangeRate { Code = code, Rate = rate });
        else existing.Rate = rate;
        await Db.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var rate = await Db.ExchangeRates.SingleOrDefaultAsync(r => r.Id == id);
        if (rate is null) return NotFound();

        var code = rate.Code;
        var inUse = await Db.BankAccounts.AnyAsync(x => x.Currency == code)
            || await Db.CreditCards.AnyAsync(x => x.Currency == code)
            || await Db.Expenses.AnyAsync(x => x.Currency == code)
            || await Db.Incomes.AnyAsync(x => x.Currency == code)
            || await Db.PlannedExpenses.AnyAsync(x => x.Currency == code)
            || await Db.Institutions.AnyAsync(x => x.Currency == code)
            || await Db.StockHoldings.AnyAsync(x => x.Currency == code)
            || await Db.InvestmentSnapshots.AnyAsync(x => x.Currency == code);
        if (inUse)
        {
            ErrorMessage = L["This currency is in use and cannot be removed."];
        }
        else
        {
            Db.ExchangeRates.Remove(rate);
            await Db.SaveChangesAsync();
        }
        return RedirectToPage();
    }

    /// <summary>Makes a currency that has a rate the main one and re-expresses all rates in it.</summary>
    public async Task<IActionResult> OnPostBaseAsync(string code)
    {
        var rates = await Db.ExchangeRates.ToListAsync();
        var target = rates.SingleOrDefault(r => r.Code == code);
        if (target is null) return NotFound();

        var user = (await users.GetUserAsync(User))!;
        var oldBase = user.BaseCurrency;
        var factor = target.Rate;
        foreach (var rate in rates.Where(r => r != target))
            rate.Rate = Math.Round(rate.Rate / factor, 10);
        foreach (var snapshot in await Db.InvestmentSnapshots.Where(s => s.Currency == oldBase).ToListAsync())
        {
            snapshot.Value = Math.Round(snapshot.Value / factor, 2);
            snapshot.Currency = code;
        }
        Db.ExchangeRates.Remove(target);
        Db.ExchangeRates.Add(new ExchangeRate { Code = oldBase, Rate = Math.Round(1 / factor, 10) });
        user.BaseCurrency = code;
        await Db.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPasswordAsync(
        [Required] string currentPassword, [Required] string newPassword)
    {
        var user = (await users.GetUserAsync(User))!;
        var result = ModelState.IsValid
            ? await users.ChangePasswordAsync(user, currentPassword, newPassword)
            : IdentityResult.Failed();
        if (result.Succeeded)
        {
            await signIn.RefreshSignInAsync(user);
            Message = L["Password changed."];
        }
        else
        {
            ErrorMessage = L["The password could not be changed. Check the current password and the rules for the new one."];
        }
        return RedirectToPage();
    }
}
